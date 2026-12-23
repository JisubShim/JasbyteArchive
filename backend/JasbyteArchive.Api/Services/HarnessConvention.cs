using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.Core;

namespace JasbyteArchive.Api.Services;

internal sealed record HarnessDiagnostic(string Code, long? Line, long? Column, string? Field, string Message);
internal sealed record HarnessParseResult(HarnessDeclaration? Declaration, HarnessDiagnostic? Error);
internal sealed record HarnessPath(string? Alias, string Relative);
internal enum HarnessKind { Agent, Instruction, Skill, Rule, Specification, Plan, Tasks, Check }
internal readonly record struct HarnessKey(HarnessKind Kind, string Id);
internal sealed record HarnessEntry(HarnessKey Key, HarnessPath? Path, long Line, HarnessCaption? Caption = null);
internal sealed record HarnessRelation(HarnessKey From, HarnessKey To, string Field, long Line);
internal sealed record HarnessDeclaration(int Version, string ProjectId, string Name,
    ImmutableDictionary<string, string> Roots, ImmutableDictionary<HarnessKey, HarnessEntry> Entries,
    ImmutableArray<HarnessRelation> Relations);

internal sealed partial class HarnessConvention
{
    private static readonly Regex IdPattern = new(@"\A[a-z][a-z0-9-]{0,63}\z", RegexOptions.NonBacktracking);
    private static readonly Regex Segment = new(@"\A[\p{L}\p{N}_-][\p{L}\p{N}_. -]{0,119}\z", RegexOptions.NonBacktracking);
    private static readonly Regex Device = new(@"\A(con|prn|aux|nul|com[1-9¹²³]|lpt[1-9¹²³]) *(?:\.|\z)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private readonly Dictionary<string, string> roots = new(StringComparer.Ordinal);
    private readonly Dictionary<HarnessKey, HarnessEntry> entries = [];
    private readonly List<HarnessRelation> relations = [];
    private readonly List<(HarnessKey Target, HarnessValue Value, string Field)> references = [];
    private int itemCount;

    internal static HarnessParseResult Parse(ReadOnlySpan<byte> bytes)
    {
        try
        {
            var value = HarnessYaml.Read(bytes);
            return new(new HarnessConvention().Build(value), null);
        }
        catch (HarnessInputError error) { return new(null, error.Diagnostic); }
        catch (YamlException error) { return new(null, new HarnessInputError("syntax", error.Start).Diagnostic); }
        catch (DecoderFallbackException) { return new(null, new HarnessInputError("syntax", default).Diagnostic); }
    }

    private HarnessDeclaration Build(HarnessValue document)
    {
        var version = Required(document, "version");
        if (!version.Plain || version.Text is not string number || !number.All(char.IsAsciiDigit))
            throw new HarnessInputError("schema", version.At, "version");
        if (number != "1") throw new HarnessInputError("unsupported-version", version.At, "version");
        Allow(document, "version", "project", "roots", "agents", "skills", "rules", "specifications", "checks");
        var project = Required(document, "project");
        Allow(project, "id", "name");
        var id = Id(Required(project, "id"), "id");
        var title = Required(project, "name");
        if (title.Text is not string name || name.Length > 80 || name.Trim() != name)
            throw new HarnessInputError("schema", title.At, "name");

        if (document.Fields!.TryGetValue("roots", out var aliases))
        {
            if (aliases.Fields?.Count != 2) throw new HarnessInputError("schema", aliases.At, "roots");
            foreach (var (alias, root) in aliases.Fields)
            {
                Allow(root, "role");
                var role = Required(root, "role");
                if (alias.Length < 2 || !IdPattern.IsMatch(alias) ||
                    role.Text is not ("source" or "documentation") || roots.ContainsValue(role.Text))
                    throw new HarnessInputError("schema", root.At, "roots");
                roots.Add(alias, role.Text);
            }
        }

        var agents = Required(document, "agents");
        Allow(agents, "codex", "claude-code");
        if (agents.Fields!.Count == 0) throw new HarnessInputError("schema", agents.At, "agents");
        foreach (var (tool, agent) in agents.Fields)
        {
            Allow(agent, "instructions", "skills");
            var key = new HarnessKey(HarnessKind.Agent, tool);
            entries.Add(key, new(key, null, agent.At.Line));
            FileRelation(key, Required(agent, "instructions"), "instructions", HarnessKind.Instruction);
            References(key, agent, "skills", HarnessKind.Skill);
        }

        Items(document, "rules", HarnessKind.Rule, "id", "path");
        Items(document, "skills", HarnessKind.Skill, "id", "path", "requires", "checks");
        Items(document, "specifications", HarnessKind.Specification, "id", "spec", "plan", "tasks", "checks");
        Items(document, "checks", HarnessKind.Check, "id", "path");

        // Resolve only after every namespace has been populated, including forward references.
        foreach (var reference in references)
            if (!entries.ContainsKey(reference.Target))
                throw new HarnessInputError("invalid-reference", reference.Value.At, reference.Field);
        return new(1, id, name, roots.ToImmutableDictionary(), entries.ToImmutableDictionary(), [.. relations]);
    }

    private void Items(HarnessValue document, string field, HarnessKind kind, params string[] fields)
    {
        foreach (var item in List(document, field))
        {
            if (++itemCount > 128) throw new HarnessInputError("limit", item.At, field);
            Allow(item, fields);
            var id = Required(item, "id");
            var key = new HarnessKey(kind, Id(id, "id"));
            var pathField = kind == HarnessKind.Specification ? "spec" : "path";
            var value = Required(item, pathField);
            var path = ParsePath(value, pathField, kind == HarnessKind.Check);
            if (!entries.TryAdd(key, new(key, path, value.At.Line, value.Caption)))
                throw new HarnessInputError("duplicate", id.At, "id");
            if (kind == HarnessKind.Skill) References(key, item, "requires", HarnessKind.Rule);
            if (kind is HarnessKind.Skill or HarnessKind.Specification)
                References(key, item, "checks", HarnessKind.Check);
            if (kind != HarnessKind.Specification) continue;
            if (item.Fields!.TryGetValue("plan", out var plan)) FileRelation(key, plan, "plan", HarnessKind.Plan);
            if (item.Fields.TryGetValue("tasks", out var tasks)) FileRelation(key, tasks, "tasks", HarnessKind.Tasks);
        }
    }

    private void References(HarnessKey from, HarnessValue item, string field, HarnessKind kind)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in List(item, field))
        {
            if (references.Count >= 512) throw new HarnessInputError("limit", value.At, field);
            var id = Id(value, field);
            if (!seen.Add(id)) throw new HarnessInputError("duplicate", value.At, field);
            var to = new HarnessKey(kind, id);
            references.Add((to, value, field));
            relations.Add(new(from, to, field, value.At.Line));
        }
    }

    private void FileRelation(HarnessKey from, HarnessValue value, string field, HarnessKind kind)
    {
        var path = ParsePath(value, field, false);
        var to = new HarnessKey(kind, value.Text!);
        entries.TryAdd(to, new(to, path, value.At.Line, value.Caption));
        relations.Add(new(from, to, field, value.At.Line));
    }

    private HarnessPath ParsePath(HarnessValue value, string field, bool check)
    {
        if (value.Text is not string text) throw new HarnessInputError("schema", value.At, field);
        int colon = text.IndexOf(':');
        string? alias = colon < 0 ? null : text[..colon];
        var path = text[(colon + 1)..];
        var parts = path.Split('/');
        var special = path.StartsWith(".agents/skills/", StringComparison.Ordinal) ||
            path.StartsWith(".claude/skills/", StringComparison.Ordinal) ||
            path.StartsWith(".claude/rules/", StringComparison.Ordinal) || path == ".claude/CLAUDE.md";
        var extension = path[(path.LastIndexOf('.') + 1)..].ToLowerInvariant();
        if ((alias == null ? roots.Count != 0 : !roots.ContainsKey(alias)) ||
            parts.Length > 10 || !parts[^1].Contains('.') ||
            (extension != "md" && !(check && extension is "ps1" or "sh" or "cmd" or "bat" or "py" or "js" or "mjs")) ||
            parts.Skip(special ? 1 : 0).Any(p => !Segment.IsMatch(p) || p.EndsWith('.') || p.EndsWith(' ') || Device.IsMatch(p)))
            throw new HarnessInputError("invalid-path", value.At, field);
        return new(alias, path);
    }

    private static string Id(HarnessValue value, string field) =>
        value.Text is string id && IdPattern.IsMatch(id) ? id : throw new HarnessInputError("schema", value.At, field);

    private static void Allow(HarnessValue value, params string[] keys)
    {
        if (value.Fields == null) throw new HarnessInputError("schema", value.At);
        foreach (var (key, child) in value.Fields)
            if (!keys.Contains(key)) throw new HarnessInputError("schema", child.At);
    }

    private static HarnessValue Required(HarnessValue item, string field) =>
        item.Fields?.GetValueOrDefault(field) ?? throw new HarnessInputError("schema", item.At, field);

    private static IEnumerable<HarnessValue> List(HarnessValue item, string field)
    {
        if (!item.Fields!.TryGetValue(field, out var value)) return [];
        return value.Items ?? throw new HarnessInputError("schema", value.At, field);
    }
}
