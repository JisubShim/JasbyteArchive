using System.Text.Json;
using JasbyteArchive.Api.Repositories;
using JasbyteArchive.Api.Services;
using JasbyteArchive.Launcher;
using Xunit;

namespace JasbyteArchive.Launcher.Tests;

public sealed partial class HarnessTests
{
    [Fact]
    public void ResolvesOnlyExplicitBoundAliasesAndDocumentRelativeMarkdown()
    {
        var app = Folder("app");
        var notes = Folder("notes");
        var docs = Folder("notes/docs");
        File.WriteAllText(Path.Join(notes, "harness.yaml"), TwoRoots);
        File.WriteAllText(Path.Join(app, "AGENTS.md"), "app");
        File.WriteAllText(Path.Join(notes, "AGENTS.md"), "[guide](docs/guide.md)");
        File.WriteAllText(Path.Join(app, "only.md"), "other");
        File.WriteAllText(Path.Join(docs, "a b.md"), "ok");
        File.WriteAllText(Path.Join(docs, "near.md"), "local");
        File.WriteAllText(Path.Join(app, "near.md"), "other");
        File.WriteAllText(Path.Join(app, "run.ps1"), "never run");
        File.WriteAllText(Path.Join(docs, "guide.md"), """
            `src:AGENTS.md` `notes:AGENTS.md`
            `notes:only.md` `./only.md` `./near.md` [space](a%20b.md#part)
            `pwsh -File ./run.ps1 private-marker`
            `src:../private-marker.md` `other:private-marker.md` `C:\private-marker.md`
            `src:vault/private-marker.md` [bad](%2e%2e/private-marker.md) [bad](a%2fprivate-marker.md)
            """);
        HarnessReport Read(HarnessChoice? choice) => new HarnessScan([Select(app), Select(notes)], default).Read(choice);
        var unbound = Read(null);
        Assert.Contains(unbound.Nodes, n => n.Status == "unbound");
        Assert.DoesNotContain(unbound.Edges, e => e.Reason.StartsWith("별칭") && unbound.Nodes[e.To].Kind != "scope");
        var report = Read(new(1, 0, 1));
        Assert.False(report.Partial);
        var aliases = report.Edges.Where(e => e.Line == 1 && e.Reason.StartsWith("별칭 경로")).ToArray();
        Assert.Equal(new[] { 0, 1 }, aliases.Select(e => report.Nodes[e.To].Root));
        Assert.All(aliases, e => Assert.Equal("AGENTS.md", report.Nodes[e.To].Path));
        Assert.Equal(new[] { "docs/only.md", "only.md" }, report.Nodes.Where(n => n.Status == "missing")
            .Select(n => n.Path).Order(StringComparer.Ordinal));
        Assert.Contains(report.Nodes, n => n.Path == "docs/a b.md" && n.Status == "found");
        Assert.Contains(report.Nodes, n => n.Path == "docs/near.md" && n.Status == "found");
        Assert.Contains(report.Nodes, n => n.Path == "run.ps1" && n.Root == 0 && n.Status == "unverified");
        Assert.DoesNotContain(report.Nodes, n => n.Root == 0 && n.Path is "near.md" or "only.md");
        Assert.DoesNotContain("private-marker", JsonSerializer.Serialize(report));
    }

    [Fact]
    public void KeepsCandidatesPerSourceAndDoesNotReadTheirContentsOrArchiveProbePaths()
    {
        var first = Folder("first");
        var second = Folder("second");
        File.WriteAllText(Path.Join(first, "AGENTS.md"), "[one](docs/one.md) [two](rules/two.md)");
        File.WriteAllText(Path.Join(Folder("first/docs"), "one.md"), "`shared.md` `example.md`");
        File.WriteAllText(Path.Join(Folder("first/rules"), "two.md"), "`shared.md` `example.md`");
        foreach (var dir in new[] { first, second, Folder("first/docs") })
            File.WriteAllText(Path.Join(dir, "shared.md"), "[private](private-marker.md)");
        HarnessRoot[] roots = [Select(first), Select(second)];
        HarnessReport Read() => new HarnessScan(roots, default).Read();
        var report = Read();
        var shared = Assert.Single(report.Nodes, n => n.Status == "ambiguous");
        var hints = report.Edges.Where(e => e.To == shared.Id).ToArray();
        Assert.Equal(2, hints.Length);
        Assert.Equal(3, hints.Single(e => report.Nodes[e.From].Path == "docs/one.md").Candidates!.Length);
        Assert.Equal(2, hints.Single(e => report.Nodes[e.From].Path == "rules/two.md").Candidates!.Length);
        Assert.All(hints, e => Assert.All(e.Candidates!, c => Assert.True(c.Present)));
        var review = report.Edges.Where(e => report.Nodes[e.To].Status == "review").ToArray();
        Assert.Equal(2, review.Length);
        Assert.All(review, e => Assert.All(e.Candidates!, c => Assert.False(c.Present)));
        Assert.DoesNotContain("private-marker", JsonSerializer.Serialize(report));

        var store = new HarnessArchive(Folder("data"), new WindowsHarnessProtection());
        var now = DateTimeOffset.UtcNow;
        var ticket = store.Access(roots, report, now, () => { }).State.Ticket;
        var saved = store.Access(roots, report, now, () => { }, "30", ticket).State;
        Assert.Single(saved.Times!);
        File.WriteAllText(Path.Join(first, "CLAUDE.md"), "new");
        var next = Read();
        var due = store.Access(roots, next, now, () => { }).State;
        var times = store.Access(roots, next, now.AddMinutes(1), () => { }, "sync", due.Ticket).State;
        var pair = store.Access(roots, next, now.AddMinutes(2), () => { }, "compare", times.Ticket,
            times.Times![0], times.Times[1]);
        Assert.Equal(2, pair.Pair!.Length);
        Assert.All(pair.Pair, frame => Assert.All(frame.Report.Edges, e => Assert.Null(e.Candidates)));
        Assert.NotNull(hints[0].Candidates);
    }

    [Fact]
    public void ABlockedThirdCandidateCannotBeSkippedOrLeaked()
    {
        var app = Folder("app");
        var docs = Folder("app/docs");
        var other = Folder("other");
        File.WriteAllText(Path.Join(app, "CLAUDE.md"), "@docs/guide.md");
        File.WriteAllText(Path.Join(docs, "guide.md"), "`shared.md`");
        File.WriteAllText(Path.Join(docs, "shared.md"), "one");
        File.WriteAllText(Path.Join(app, "shared.md"), "two");
        var secret = Path.Join(temp.FullName, "private-marker.md");
        File.WriteAllText(secret, "never read");
        Assert.True(CreateHardLinkW(Path.Join(other, "shared.md"), secret, IntPtr.Zero));
        var report = new HarnessScan([Select(app), Select(other)], default).Read();
        Assert.True(report.Partial);
        Assert.Contains(report.Nodes, n => n.Status == "blocked");
        Assert.DoesNotContain(report.Nodes, n => n.Path == "shared.md" || n.Status == "ambiguous");
        Assert.All(report.Edges, e => Assert.Null(e.Candidates));
    }
}
