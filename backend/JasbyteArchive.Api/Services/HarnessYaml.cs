using System.Text;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace JasbyteArchive.Api.Services;

// Keep marks and scalar style until the version-specific checks have run.
internal sealed record HarnessValue(Mark At)
{
    internal string? Text { get; init; }
    internal HarnessCaption? Caption { get; init; }
    internal bool Plain { get; init; }
    internal Dictionary<string, HarnessValue>? Fields { get; init; }
    internal List<HarnessValue>? Items { get; init; }
}

internal sealed class HarnessInputError(string code, Mark at, string? field = null) : Exception
{
    public HarnessDiagnostic Diagnostic { get; } = new(code, at.Line > 0 ? at.Line : null,
        at.Column > 0 ? at.Column : null, field, code switch
        {
            "syntax" => "YAML 문법과 인코딩을 확인하세요.",
            "limit" => "선언의 크기나 항목 수를 줄이세요.",
            "unsupported-version" => "지원하는 규격 버전을 확인하세요.",
            "duplicate" => "같은 종류의 ID나 참조가 중복되었습니다.",
            "invalid-path" => "루트 별칭과 상대 경로를 확인하세요.",
            "invalid-reference" => "연결할 종류에 해당 ID가 없습니다.",
            _ => "필드 이름과 값의 형식을 확인하세요."
        });
}

internal sealed class HarnessYaml
{
    private readonly Parser parser;
    private int scalarCount;
    private readonly string source;
    private HarnessYaml(string source)
    {
        this.source = source;
        parser = new Parser(new StringReader(source));
    }

    internal static HarnessValue Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > 65536) throw new HarnessInputError("limit", default);
        if (bytes.StartsWith(Encoding.UTF8.Preamble)) bytes = bytes[Encoding.UTF8.Preamble.Length..];
        var source = new UTF8Encoding(false, true).GetString(bytes);
        // The scanner can discard reserved directives. Reject them before scanning.
        if (source.StartsWith('\uFEFF') || source.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
            throw new HarnessInputError("syntax", default);
        int line = 0;
        foreach (var row in source.AsSpan().EnumerateLines())
        {
            line++;
            if (row.StartsWith("%")) throw new HarnessInputError("syntax", new Mark(0, line, 1));
        }

        var reader = new HarnessYaml(source);
        try
        {
            reader.parser.Consume<StreamStart>();
            var start = reader.parser.Consume<DocumentStart>();
            if (start.Version != null) throw new HarnessInputError("syntax", start.Start);
            var result = reader.Value(0);
            reader.parser.Consume<DocumentEnd>();
            reader.parser.Consume<StreamEnd>();
            return result;
        }
        // The scanner can also throw for unfinished flow collections and out-of-range escapes.
        catch (Exception error) when (error is InvalidOperationException or ArgumentOutOfRangeException)
        {
            throw new HarnessInputError("syntax", reader.parser.Current?.Start ?? default);
        }
    }

    private HarnessValue Value(int depth)
    {
        if (parser.Current is not NodeEvent node || !node.Anchor.IsEmpty || !node.Tag.IsEmpty)
            throw new HarnessInputError("syntax", parser.Current?.Start ?? default);
        var at = node.Start;
        if (node is Scalar scalar)
        {
            if (++scalarCount > 4096 || scalar.Value.Length > 512)
                throw new HarnessInputError("limit", at);
            var plain = scalar.Style == ScalarStyle.Plain;
            if ((!plain && scalar.Style is not (ScalarStyle.DoubleQuoted or ScalarStyle.SingleQuoted)) ||
                at.Line != scalar.End.Line || scalar.Value.Length == 0 ||
                scalar.Value.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029') ||
                (plain && (scalar.Value == "~" || scalar.Value.Equals("null", StringComparison.OrdinalIgnoreCase))))
                throw new HarnessInputError("syntax", at);
            parser.MoveNext();
            return new(at)
            {
                Text = scalar.Value, Plain = plain,
                Caption = HarnessCaption.Yaml(source.AsSpan((int)scalar.End.Index))
            };
        }
        if (depth >= 8) throw new HarnessInputError("limit", at);
        if (parser.TryConsume<MappingStart>(out _))
        {
            var fields = new Dictionary<string, HarnessValue>(StringComparer.Ordinal);
            while (!parser.TryConsume<MappingEnd>(out _))
            {
                if (parser.Current is not Scalar) throw new HarnessInputError("syntax", parser.Current?.Start ?? at);
                var key = Value(depth + 1);
                if (key.Text == "<<" || fields.ContainsKey(key.Text!))
                    throw new HarnessInputError("syntax", key.At);
                fields.Add(key.Text!, Value(depth + 1));
            }
            return new(at) { Fields = fields };
        }
        parser.Consume<SequenceStart>();
        var items = new List<HarnessValue>();
        while (!parser.TryConsume<SequenceEnd>(out _)) items.Add(Value(depth + 1));
        return new(at) { Items = items };
    }
}
