using JasbyteArchive.Api.Services;
using Xunit;

namespace JasbyteArchive.Launcher.Tests;

public sealed partial class HarnessTests
{
    [Fact]
    public void MatchesOnlyDirectedEvidenceOfTheSameKindAndKeepsBothLineNumbers()
    {
        var dir = Folder("app");
        File.WriteAllText(Path.Join(dir, "AGENTS.md"), "[spec](specs/demo/spec.md)");
        File.WriteAllText(Path.Join(dir, "CLAUDE.md"), "hello");
        File.WriteAllText(Path.Join(dir, "test.ps1"), "exit 1");
        File.WriteAllText(Path.Join(Folder("app/.agents/skills/demo"), "SKILL.md"),
            "[ordinary](../../../test.ps1)\n\n`pwsh -File test.ps1`");
        var spec = Folder("app/specs/demo");
        File.WriteAllText(Path.Join(spec, "spec.md"), "[plan](plan.md)\n[tasks](tasks.md)");
        File.WriteAllText(Path.Join(spec, "plan.md"), "[reverse](spec.md)");
        File.WriteAllText(Path.Join(spec, "tasks.md"), "test");
        File.WriteAllText(Path.Join(dir, "extra.md"), "unused");
        File.WriteAllText(Path.Join(dir, "harness.yaml"), """
            version: 1
            project: {id: demo, name: Demo}
            agents:
              codex: {instructions: agents.md, skills: [demo]}
              claude-code: {instructions: CLAUDE.md}
            rules: [{id: orphan, path: extra.md}]
            skills: [{id: demo, path: .agents/skills/demo/SKILL.md, checks: [test]}]
            checks: [{id: test, path: test.ps1}]
            specifications: [{id: demo, spec: specs/demo/spec.md, plan: specs/demo/plan.md, tasks: specs/demo/tasks.md}]
            """);
        var report = new HarnessScan([Select(dir)], default).Read();
        Assert.False(report.Partial);
        var comparison = report.Comparison!;
        Assert.Equal(7, comparison.Files.Count(f => f.State == "matched"));
        Assert.Single(comparison.Files, f => f.State == "declared");
        var pairs = comparison.Relations;
        var links = report.Convention.Links!;
        Assert.Equal(5, pairs.Count(r => r.State == "matched"));
        Assert.Equal("skills", links[Assert.Single(pairs, r => r.State == "declared").Declaration!.Value].Field);
        var check = Assert.Single(pairs, r => r.State == "matched" && links[r.Declaration!.Value].Field == "checks");
        Assert.Equal(7, links[check.Declaration!.Value].Line);
        Assert.Equal(3, report.Edges[check.Discovery!.Value].Line);
        Assert.Contains(pairs, r => r.State == "discovered" && report.Edges[r.Discovery!.Value].Reason == "스킬 폴더");
        Assert.Contains(pairs, r => r.State == "discovered" && report.Edges[r.Discovery!.Value].Reason == "문서 링크"
            && report.Edges[r.Discovery!.Value].To == report.Edges[check.Discovery.Value].To);
        Assert.Equal(Enumerable.Range(0, report.Edges.Count), pairs.Where(p => p.Discovery.HasValue)
            .Select(p => p.Discovery!.Value).Order());
    }

    [Fact]
    public void KeepsDuplicateIdentitiesAndUnresolvedRootsOutOfMatches()
    {
        var src = Folder("app");
        var docs = Folder("docs");
        File.WriteAllText(Path.Join(src, "AGENTS.md"), "[test](test.ps1) `maybe.md`");
        File.WriteAllText(Path.Join(docs, "AGENTS.md"), "other");
        File.WriteAllText(Path.Join(src, "test.ps1"), "");
        File.WriteAllText(Path.Join(docs, "harness.yaml"), TwoRoots +
            "\nrules: [{id: one, path: src:AGENTS.md}, {id: two, path: notes:missing.md}]");
        HarnessReport Scan(HarnessChoice? choice) => new HarnessScan([Select(src), Select(docs)], default).Read(choice);
        var unbound = Scan(null).Comparison!;
        Assert.All(unbound.Files.Concat(unbound.Relations), r => Assert.Equal("pending", r.State));
        var report = Scan(new(1, 0, 1));
        var results = report.Comparison!;
        Assert.Equal(3, results.Files.Count(f => f.Reason == "같은 경로에 여러 선언"));
        Assert.Contains(results.Files, f => f.State == "discovered" && report.Nodes[f.Discovery!.Value].Root == 1);
        Assert.Contains(results.Files, f => f.Reason == "파일 누락");
        Assert.Contains(results.Relations, r => r.State == "pending" && r.Reason == "참조 불명확");
        Assert.DoesNotContain(results.Relations, r => r.State == "matched");
    }

    [Fact]
    public void AnAmbiguousCommandDoesNotInvalidateOtherDeclarationsFromTheSameSkill()
    {
        var src = Folder("src");
        var docs = Folder("docs");
        File.WriteAllText(Path.Join(src, "AGENTS.md"), "[review](skills/demo/SKILL.md)");
        File.WriteAllText(Path.Join(Folder("src/skills/demo"), "SKILL.md"), "`pwsh -File check.ps1`");
        foreach (var root in new[] { src, docs })
            File.WriteAllText(Path.Join(root, "check.ps1"), "");
        File.WriteAllText(Path.Join(src, "other.ps1"), "");
        File.WriteAllText(Path.Join(src, "harness.yaml"), SingleRoot + """
            skills: [{id: demo, path: skills/demo/SKILL.md, checks: [check, other]}]
            checks: [{id: check, path: check.ps1}, {id: other, path: other.ps1}]
            """);
        var report = new HarnessScan([Select(src), Select(docs)], default).Read();
        var rows = report.Comparison!.Relations;
        Assert.Contains(rows, r => r.Declaration == 1 && r.State == "pending" && r.Reason == "대상 경로 불명확");
        Assert.Contains(rows, r => r.Declaration == 2 && r.State == "declared");
    }

    [Fact]
    public void ReusesDeclaredSlotsAndRetainsPositiveEvidenceWhenTruncated()
    {
        var dir = Folder("wide");
        var docs = Folder("wide/docs");
        File.WriteAllText(Path.Join(dir, "harness.yaml"), SingleRoot + "rules: [{id: tail, path: docs/255.md}]");
        for (var i = 1; i <= 256; i++) File.WriteAllText(Path.Join(docs, $"{i}.md"), "ok");
        var root = Select(dir);
        HarnessReport Scan(int count)
        {
            File.WriteAllText(Path.Join(dir, "AGENTS.md"),
                string.Join("\n", Enumerable.Range(1, count).Select(i => $"[doc](docs/{i}.md)")));
            return new HarnessScan([root], default).Read();
        }
        var full = Scan(255);
        Assert.False(full.Partial);
        Assert.Equal(256, full.Budget.Files);
        Assert.Equal(2, full.Comparison!.Files.Count(f => f.State == "matched"));
        Assert.Equal(254, full.Comparison.Files.Count(f => f.State == "discovered"));
        var cut = Scan(256);
        Assert.True(cut.Partial);
        Assert.Equal(1, cut.Budget.SkippedReferences);
        Assert.Equal(0, cut.Unprocessed);
        Assert.Contains(cut.Comparison!.Relations, r => r.State == "matched");
        Assert.Equal(254, cut.Comparison.Files.Count(f => f.State == "pending" && f.Reason == "부분 분석"));
        Assert.DoesNotContain(cut.Comparison.Relations, r => r.State is "declared" or "discovered");
    }
}
