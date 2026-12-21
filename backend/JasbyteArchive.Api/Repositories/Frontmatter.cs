using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using JasbyteArchive.Api.Domain;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace JasbyteArchive.Api.Repositories;

internal static class Frontmatter
{
    private static readonly Regex Separator = new(@"^---\r?(?:\n|\z)", RegexOptions.Multiline);
    private static readonly Regex IdLine = new(@"^[ \t]*['""]?id['""]?[ \t]*:[ \t]*['""]?([a-fA-F0-9-]{36})\b", RegexOptions.Multiline);

    public static string Revision(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    // 손상된 파일도 식별 가능한 UUID는 중복 판정에 포함한다.
    public static Guid? FindId(byte[] bytes)
    {
        var text = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        var start = Separator.Match(text);
        if (!start.Success || start.Index != 0) return null;
        var end = start.NextMatch();
        var match = IdLine.Match(end.Success ? text[..end.Index] : text);
        return Guid.TryParseExact(match.Groups[1].Value, "D", out var id) ? id : null;
    }

    public static byte[] Write(Note note)
    {
        var f = note.Fields;
        var header = new StringBuilder("---\nschema_version: 1\n");
        void Add(string key, string value) => header.Append(key).Append(": ").Append(Quote(value)).Append('\n');
        void Array(string key, IEnumerable<string> items) =>
            header.Append(key).Append(": [").AppendJoin(", ", items.Select(Quote)).Append("]\n");

        Add("id", note.Id.ToString("D"));
        Add("title", f.Title);
        Add("category", f.Category);
        Array("tags", f.Tags);
        Add("type", f.Type);
        Add("status", f.Status);
        Add("ai_policy", f.AiPolicy);
        Add("created_at", note.CreatedAt.UtcDateTime.ToString("O"));
        Add("updated_at", note.UpdatedAt.UtcDateTime.ToString("O"));
        Array("related_ids", f.RelatedIds.Select(id => id.ToString("D")));
        return Fields.Utf8.GetBytes(header.Append("---\n").Append(f.Body).ToString());
    }

    private static string Quote(string value)
    {
        var result = new StringBuilder("\"");
        foreach (char c in value)
        {
            if (c is '"' or '\\') result.Append('\\').Append(c);
            else if (char.IsControl(c) || c is '\u2028' or '\u2029' or '\uFEFF')
                result.Append("\\u").Append(((int)c).ToString("X4"));
            else result.Append(c);
        }
        return result.Append('"').ToString();
    }

    public static Note Read(byte[] bytes)
    {
        try
        {
            var text = Fields.Utf8.GetString(bytes);
            if (text.StartsWith('\uFEFF')) text = text[1..];
            var start = Separator.Match(text);
            if (!start.Success || start.Index != 0) throw ArchiveError.Invalid();
            var end = start.NextMatch();
            if (!end.Success) throw ArchiveError.Invalid();
            return Parse(text[start.Length..end.Index], text[(end.Index + end.Length)..]);
        }
        catch (Exception e) when (e is YamlException or DecoderFallbackException or FormatException)
        {
            throw ArchiveError.Invalid();
        }
    }

    // 스키마 1은 단일 매핑과 문자열 목록 두 개만 허용한다.
    private static Note Parse(string yaml, string body)
    {
        var parser = new Parser(new StringReader(yaml));
        T Node<T>() where T : NodeEvent
        {
            var node = parser.Consume<T>();
            if (!node.Anchor.IsEmpty || !node.Tag.IsEmpty) throw ArchiveError.Invalid();
            return node;
        }
        string Text()
        {
            var scalar = Node<Scalar>();
            if (scalar.Style == ScalarStyle.Plain &&
                (scalar.Value is "" or "~" || scalar.Value.Equals("null", StringComparison.OrdinalIgnoreCase)))
                throw ArchiveError.Invalid();
            return scalar.Value;
        }

        parser.Consume<StreamStart>();
        parser.Consume<DocumentStart>();
        Node<MappingStart>();
        var values = new Dictionary<string, string>();
        var arrays = new Dictionary<string, string[]>();
        var keys = new HashSet<string>();
        while (!parser.TryConsume<MappingEnd>(out _))
        {
            var key = Text();
            if (!keys.Add(key)) throw ArchiveError.Invalid();
            if (key is "tags" or "related_ids")
            {
                Node<SequenceStart>();
                var items = new List<string>();
                while (!parser.TryConsume<SequenceEnd>(out _)) items.Add(Text());
                arrays[key] = items.ToArray();
            }
            else if (key == "schema_version")
            {
                var version = Node<Scalar>();
                if (version.Style != ScalarStyle.Plain || version.Value != "1") throw ArchiveError.Invalid();
            }
            else if (key is "id" or "title" or "category" or "type" or "status" or "ai_policy" or "created_at" or "updated_at")
                values[key] = Text();
            else throw ArchiveError.Invalid();
        }
        parser.Consume<DocumentEnd>();
        parser.Consume<StreamEnd>();
        if (keys.Count != 11) throw ArchiveError.Invalid();
        var id = Fields.Id(values["id"]);
        var fields = new Fields(values["title"], values["category"], arrays["tags"], values["type"],
            values["status"], values["ai_policy"], arrays["related_ids"].Select(Fields.Id).ToArray(), body);
        return new Note(id, Timestamp(values["created_at"]), Timestamp(values["updated_at"]), fields.Validate(id));
    }

    private static DateTimeOffset Timestamp(string value)
    {
        if (!(value.EndsWith('Z') || value.EndsWith("+00:00", StringComparison.Ordinal)) ||
            !DateTimeOffset.TryParseExact(value, "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp))
            throw ArchiveError.Invalid();
        return timestamp;
    }
}
