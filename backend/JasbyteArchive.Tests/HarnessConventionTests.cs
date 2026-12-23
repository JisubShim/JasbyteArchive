using System.Text;
using System.Text.Json;
using JasbyteArchive.Api.Services;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed class HarnessConventionTests
{
    private const string Minimal = "version: 1\nproject: {id: demo, name: Example}\nagents: {codex: {instructions: AGENTS.md}}\n";

    private static string Example(string name)
    {
        using var reader = new StreamReader(typeof(HarnessConventionTests).Assembly.GetManifestResourceStream($"Harness.{name}.yaml")!);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    private static HarnessDeclaration Valid(string source)
    {
        var parsed = HarnessConvention.Parse(Encoding.UTF8.GetBytes(source));
        Assert.Null(parsed.Error);
        return Assert.IsType<HarnessDeclaration>(parsed.Declaration);
    }

    private static HarnessDiagnostic Invalid(string source, string code)
    {
        var parsed = HarnessConvention.Parse(Encoding.UTF8.GetBytes(source));
        Assert.Null(parsed.Declaration);
        var error = Assert.IsType<HarnessDiagnostic>(parsed.Error);
        Assert.Equal(code, error.Code);
        Assert.DoesNotContain("secret-marker", JsonSerializer.Serialize(error));
        return error;
    }

    [Fact]
    public void PublishedExamplesKeepTypedEdgesAndEvidence()
    {
        var single = Valid(Example("minimal"));
        Assert.Equal("demo", single.ProjectId);
        Assert.Empty(single.Roots);
        Assert.Equal(5, Assert.Single(single.Relations).Line);
        var shared = Valid(Example("shared"));
        Assert.Equal(9, shared.Relations.Length);
        Assert.Equal(2, shared.Relations.Count(e => e.To == new HarnessKey(HarnessKind.Skill, "review")));
        Assert.Equal([17L, 23L], shared.Relations.Where(e => e.To.Kind == HarnessKind.Check).Select(e => e.Line));
        Assert.All(shared.Relations, edge =>
        {
            Assert.Contains(edge.From, shared.Entries.Keys);
            Assert.Contains(edge.To, shared.Entries.Keys);
        });
        var split = Valid(Example("split"));
        Assert.Equal(7, split.Relations.Length);
        Assert.Equal("documentation", split.Roots["docs"]);
        Assert.Equal("source", split.Roots["src"]);
        Assert.Equal(new HarnessPath("src", "scripts/verify.sh"), split.Entries[new(HarnessKind.Check, "verify")].Path);
        Assert.Equal(new HarnessPath("docs", "specs/search/spec.md"), split.Entries[new(HarnessKind.Specification, "search")].Path);
    }

    [Fact]
    public void SameFileAndSameIdInDifferentNamespacesAreAllowed()
    {
        const string rules = "rules: [{id: item, path: same.md}, {id: other, path: same.md}]\n";
        const string skills = "skills: [{id: item, path: same.md, requires: [item], checks: []}]\n";
        var first = Valid(Minimal + rules + skills);
        var second = Valid(skills + rules + Minimal);
        Assert.Equal(5, first.Entries.Count);
        Assert.Equal(first.Relations.Select(e => (e.From, e.To)), second.Relations.Select(e => (e.From, e.To)));
        Assert.Equal(HarnessKind.Rule, first.Relations.Single(e => e.Field == "requires").To.Kind);
    }

    [Fact]
    public void QuotingAndNonVersionScalarsArePreserved()
    {
        foreach (var name in new[] { "true", "2026-01-01", "01234", "'null'", "\"테스트\"" })
        {
            var value = Valid("\uFEFF# comment\r\n---\n" + Minimal.Replace("Example", name) + "...\n");
            Assert.Equal(name.Trim('\'', '"'), value.Name);
        }
        Assert.Equal("syntax", HarnessConvention.Parse([0xff, 0xfe]).Error?.Code);
    }

    [Theory]
    [InlineData("name: \"\\UFFFFFFFF\"\n")]
    [InlineData("%YAML 1.1\n---\n")]
    [InlineData("%TAG !x! tag:example.org,2026:\n---\n")]
    [InlineData("version: 1\n")]
    [InlineData("name: &secret-marker value\n")]
    [InlineData("name: *secret-marker\n")]
    [InlineData("name: !!str value\n")]
    [InlineData("name: !custom {a: b}\n")]
    [InlineData("<<: {id: a}\n")]
    [InlineData("? [key]\n: value\n")]
    [InlineData("name:\n")]
    [InlineData("name: ''\n")]
    [InlineData("name: Null\n")]
    [InlineData("name: ~\n")]
    [InlineData("name: >\n  value\n")]
    [InlineData("name: \"value\n  continued\"\n")]
    [InlineData("name: \"secret-marker\\t\"\n")]
    [InlineData("name: [secret-marker\n")]
    public void RejectsInvalidSyntax(string prefix) => Invalid(prefix + Minimal, "syntax");

    [Fact]
    public void ExactlyOneDocumentIsRequired()
    {
        Invalid("", "syntax");
        Invalid(Minimal + "---\nsecret-marker: 1", "syntax");
    }

    [Theory]
    [InlineData("version: 1", "version: '1'", "schema")]
    [InlineData("version: 1", "version: 2\nunknown: true", "unsupported-version")]
    [InlineData("version: 1", "version: 1.0", "schema")]
    [InlineData("version: 1", "secret-marker: 1", "schema")]
    [InlineData("id: demo", "id: Demo", "schema")]
    [InlineData("name: Example", "name: ' test'", "schema")]
    [InlineData("name: Example", "name: []", "schema")]
    [InlineData("codex", "secret-marker", "schema")]
    [InlineData("instructions", "secret-marker", "schema")]
    [InlineData("AGENTS.md", "[]", "schema")]
    [InlineData("AGENTS.md", "AGENTS.md, skills: [a, a]", "duplicate")]
    [InlineData("AGENTS.md", "AGENTS.md, skills: [secret-marker]", "invalid-reference")]
    public void RejectsInvalidFields(string before, string after, string code) =>
        Invalid(Minimal.Replace(before, after), code);

    [Theory]
    [InlineData("rules: {}", "schema")]
    [InlineData("rules: [{id: demo}]", "schema")]
    [InlineData("rules: [{id: r, path: a.md}, {id: r, path: b.md}]", "duplicate")]
    [InlineData("specifications: [{id: s, spec: spec.md, tasks: bad.ps1}]", "invalid-path")]
    [InlineData("skills: [{id: s, path: skill.md, checks: [s]}]", "invalid-reference")]
    [InlineData("secret-marker: abc", "schema")]
    [InlineData("roots: {a: {role: source}, bb: {role: documentation}}", "schema")]
    [InlineData("roots: {aa: {role: source}, bb: {role: source}}", "schema")]
    [InlineData("roots: {aa: {role: source}, bb: {role: documentation}}", "invalid-path")]
    public void RejectsInvalidSections(string section, string code) => Invalid(Minimal + section, code);

    [Theory]
    [InlineData("../outside.md")]
    [InlineData("x/./outside.md")]
    [InlineData("/root.md")]
    [InlineData("C:/file.md")]
    [InlineData("docs:outside.md")]
    [InlineData("https://example.org/a.md")]
    [InlineData("dir\\x.md")]
    [InlineData("\\\\host\\file.md")]
    [InlineData("dir//a.md")]
    [InlineData("dir./a.md")]
    [InlineData("CON.md")]
    [InlineData("com1.txt/file.md")]
    [InlineData("LPT².md")]
    [InlineData("docs/aux .md")]
    [InlineData("docs/.env.md")]
    [InlineData(".claude/other.md")]
    [InlineData("rules/*/a.md")]
    [InlineData("a.md?q.md")]
    [InlineData("a.md#b.md")]
    [InlineData("run.sh")]
    [InlineData("1/2/3/4/5/6/7/8/9/10/a.md")]
    public void RejectsBadPaths(string path) => Invalid(Minimal.Replace("AGENTS.md", $"'{path}'"), "invalid-path");

    [Fact]
    public void ReportsPositionAndDiscardsFailedState()
    {
        var source = Example("split");
        var error = Invalid(source.Replace("src:AGENTS", "secret-marker:AGENTS"), "invalid-path");
        Assert.Equal(8, error.Line);
        Assert.Equal(19, error.Column);
        Assert.Equal("instructions", error.Field);
        Invalid(source.Replace("src:AGENTS", "src:docs:AGENTS"), "invalid-path");
        Invalid(source.Replace("[quality]", "[verify]"), "invalid-reference");
        Assert.Equal(7, Valid(source).Relations.Length);
    }

    [Fact]
    public void AcceptsSupportedPathsAndChecksLengthInUtf16()
    {
        foreach (var path in new[] { "1/2/3/4/5/6/7/8/9/파일 1.MD", ".agents/skills/demo/SKILL.md",
            ".claude/rules/demo.md", new string('a', 117) + ".md" })
            Valid(Minimal.Replace("AGENTS.md", path));
        Invalid(Minimal.Replace("AGENTS.md", new string('a', 118) + ".md"), "invalid-path");
        foreach (var extension in new[] { "md", "PS1", "sh", "cmd", "bat", "py", "js", "mjs" })
            Valid(Minimal + $"checks: [{{id: run, path: test.{extension}}}]");
        var name = string.Concat(Enumerable.Repeat("👍", 40));
        Valid(Minimal.Replace("Example", name));
        Invalid(Minimal.Replace("Example", name + "a"), "schema");
    }

    [Fact]
    public void InputLimitsAreInclusive()
    {
        var bytes = "\uFEFF" + Minimal + "#";
        bytes += new string('a', 65536 - Encoding.UTF8.GetByteCount(bytes));
        Valid(bytes);
        Invalid(bytes + "a", "limit");
        string Nested(int n) => new string('[', n) + "x" + new string(']', n);
        Invalid(Nested(8), "schema");
        Invalid(Nested(9), "limit");
        Invalid(new string('x', 512), "schema");
        Invalid(new string('x', 513), "limit");
        string Scalars(int n) => "[" + string.Join(",", Enumerable.Repeat("a", n)) + "]";
        Invalid(Scalars(4096), "schema");
        Invalid(Scalars(4097), "limit");
    }

    [Fact]
    public void CountsCombinedEntriesAndReferencesAcrossLists()
    {
        var ids = Enumerable.Range(0, 64).Select(i => "a" + i).ToArray();
        var rules = "rules:\n" + string.Concat(ids.Select(id => $"  - {{id: {id}, path: r.md}}\n"));
        var skills = "skills:\n" + string.Concat(ids.Select(id => $"  - {{id: {id}, path: s.md}}\n"));
        Valid(Minimal + rules + skills);
        Invalid(Minimal + rules + skills + "checks: [{id: extra, path: check.sh}]", "limit");
        var refs = rules + "skills:\n" + string.Concat(ids.Take(8).Select(id =>
            $"  - {{id: {id}, path: skill.md, requires: [{string.Join(", ", ids)}]}}\n"));
        Assert.Equal(513, Valid(Minimal + refs).Relations.Length);
        Invalid(Minimal + refs + "  - {id: extra, path: s.md, requires: [a0]}", "limit");
    }

    [Fact]
    public void WorkflowExampleResolvesEachAgentsInstructionAndDoesNotAddGraphEdges()
    {
        var model = Valid(Example("shared"));
        var entries = model.Entries.Values.ToArray();
        int Index(HarnessKey key) => Array.FindIndex(entries, e => e.Key == key);
        var items = entries.Select((e, i) => new ConventionItem(i, e.Key.Kind.ToString().ToLowerInvariant(),
            e.Key.Id, null, e.Path?.Relative, 0, "present", e.Line)).ToList();
        var links = model.Relations.Select(e => new ConventionLink(Index(e.From), Index(e.To), e.Field, e.Line)).ToArray();
        var declaration = new ConventionReport("valid", [0], 0, ProjectId: model.ProjectId, Items: items, Links: links);
        var parsed = HarnessConvention.ParseWorkflow(Encoding.UTF8.GetBytes(Example("shared.workflow")), declaration);
        Assert.Equal("valid", parsed.Status);
        var routes = parsed.Routes!;
        Assert.Equal(["codex", "claude-code"], routes.Select(r => r.Agent));
        Assert.Equal("AGENTS.md", items[routes[0].Steps[0].Refs[0].Index].Path);
        Assert.Equal(1, routes[0].Steps[0].Refs[0].Line);
        Assert.Equal(".claude/CLAUDE.md", items[routes[1].Steps[0].Refs[0].Index].Path);
        Assert.Equal("change", routes[0].Steps[1].Branch!.Resume);
        Assert.Null(routes[1].Steps[0].Branch!.Resume);
        Assert.Equal("verify", items[Assert.Single(routes[0].Steps[1].Options).Check].Id);
        Assert.Equal(9, declaration.Links!.Length);
    }
}
