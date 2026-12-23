using System.Net;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text.Json;
using JasbyteArchive.Api;
using JasbyteArchive.Api.Repositories;
using JasbyteArchive.Api.Services;
using Xunit;

namespace JasbyteArchive.Launcher.Tests;

public sealed partial class HarnessTests : IDisposable
{
    private readonly DirectoryInfo temp = Directory.CreateTempSubdirectory("harness-test-");
    public void Dispose() => temp.Delete(true);

    private string Folder(string name) => temp.CreateSubdirectory(name).FullName;
    private HarnessRoot Select(string path) => HarnessRoot.Select(path, Folder("data"));

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateHardLinkW(string link, string target, IntPtr reserved);

    [Fact]
    public void OnlyExplicitEvidenceIsFollowedAcrossApprovedRoots()
    {
        var project = Folder("project");
        var docs = Folder("manual");
        var primary = Select(project);
        var secondary = Select(docs);
        Assert.Equal(2, new HarnessScan([primary], default).Read().Nodes.Count);
        File.WriteAllText(Path.Join(project, "AGENTS.override.md"), "priority");
        File.WriteAllText(Path.Join(project, "AGENTS.md"), "private-source-marker\n`../manual/spec.md`\n[shared](docs/shared.md)\n\n```\n[skip](skip.md)\n```");
        File.WriteAllText(Path.Join(project, "CLAUDE.md"), "@docs/shared.md");
        File.WriteAllText(Path.Join(Folder("project/docs"), "shared.md"), "[cycle](../AGENTS.md)");
        File.WriteAllText(Path.Join(docs, "spec.md"), "[check](verify.ps1)");
        File.WriteAllText(Path.Join(Folder("project/.agents/skills/build"), "SKILL.md"), "build");
        File.WriteAllText(Path.Join(Folder("project/.claude/skills/run"), "SKILL.md"), "run");
        File.WriteAllText(Path.Join(Folder("project/.claude/rules/nested"), "rule.md"), "rule");
        var first = new HarnessScan([primary], default).Read();
        Assert.Contains(first.Nodes, n => n.Status == "outside");
        Assert.DoesNotContain(first.Nodes, n => n.Path.Contains("manual") || n.Path == "skip.md");
        var report = new HarnessScan([primary, secondary], default).Read();
        Assert.False(report.Partial);
        Assert.Contains(report.Edges, e => e.Reason.Contains("대체"));
        Assert.Equal(2, report.Nodes.Count(n => n.Kind == "skill"));
        Assert.Contains(report.Nodes, n => n.Kind == "rule");
        var shared = Assert.Single(report.Nodes, n => n.Path == "docs/shared.md");
        Assert.Equal(2, report.Edges.Count(e => e.To == shared.Id && e.Line > 0));
        Assert.Contains(report.Nodes, n => n.Path == "verify.ps1" && n.Status == "missing" && n.Root == 1);
        File.WriteAllText(Path.Join(docs, "verify.ps1"), "throw 'never run'");
        var after = new HarnessScan([primary, secondary], default).Read();
        Assert.Contains(after.Nodes, n => n.Status == "unverified");
        Assert.DoesNotContain("private-source-marker", JsonSerializer.Serialize(after));
        Assert.DoesNotContain("never run", JsonSerializer.Serialize(after));
    }

    [Fact]
    public void HintsResolveAcrossRootsButLinksStayRelativeAndArgumentsRemainPrivate()
    {
        var code = Folder("app");
        var manual = Folder("handbook");
        File.WriteAllText(Path.Join(code, "AGENTS.md"), "`../handbook/AGENTS.md`");
        File.WriteAllText(Path.Join(manual, "AGENTS.md"), "[instructions](docs/work.md)");
        File.WriteAllText(Path.Join(Folder("handbook/docs"), "work.md"), """
            `check.ps1` [broken](check.ps1) `shared.md` `example.md`
            `node --test tests/run.mjs private-source-marker` `git ls-files -- AGENTS.md`
            `pwsh -File check.ps1 -Arg private-source-marker` `npm.cmd ci`
            `node ../private-source-marker/run.js` [outside](../../private-source-marker/details.md)
            """);
        File.WriteAllText(Path.Join(code, "check.ps1"), "throw 'should not run'");
        File.WriteAllText(Path.Join(Folder("app/tests"), "run.mjs"), "throw 'should not run'");
        foreach (var folder in new[] { code, manual })
            File.WriteAllText(Path.Join(folder, "shared.md"), "[not selected](exposed.md)");
        var report = new HarnessScan([Select(code), Select(manual)], default).Read();
        Assert.False(report.Partial);
        var actual = Assert.Single(report.Nodes, n => n.Status == "unverified" && n.Path == "check.ps1");
        Assert.Equal(0, actual.Root);
        Assert.Equal("docs/check.ps1", Assert.Single(report.Nodes, n => n.Status == "missing").Path);
        Assert.Contains(report.Edges, e => e.To == actual.Id && e.Reason.Contains("다른 루트") && e.Line == 1);
        Assert.Contains(report.Edges, e => e.To == actual.Id && e.Reason.Contains("명령 대상") && e.Line == 3);
        Assert.Contains(report.Nodes, n => n.Status == "ambiguous" && n.Path == "shared.md");
        Assert.Contains(report.Nodes, n => n.Status == "review" && n.Path == "example.md");
        Assert.Contains(report.Nodes, n => n.Status == "unverified" && n.Path == "tests/run.mjs");
        Assert.DoesNotContain(report.Nodes, n => n.Path.Contains("exposed") || n.Path.StartsWith("git ") ||
            n.Path.StartsWith("node ") || n.Path.StartsWith("pwsh ") || n.Path == "npm.cmd");
        Assert.DoesNotContain("private-source-marker", JsonSerializer.Serialize(report));
        Assert.Contains(report.Nodes, n => n.Status == "outside");
    }

    [Fact]
    public void PrioritizesSkillEvidenceAndStillLinksKnownTargetsAfterFileLimit()
    {
        var folder = Folder("large");
        File.WriteAllText(Path.Join(folder, "AGENTS.md"), "[history](docs/log.md) [skill](skills/check/SKILL.md)");
        File.WriteAllText(Path.Join(Folder("large/skills/check"), "SKILL.md"), "`verify.ps1`");
        File.WriteAllText(Path.Join(folder, "verify.ps1"), "exit 1");
        File.WriteAllText(Path.Join(Folder("large/.agents/skills/check"), "SKILL.md"), "local");
        File.WriteAllText(Path.Join(Folder("large/.claude/skills/test"), "SKILL.md"), "local");
        File.WriteAllText(Path.Join(Folder("large/docs"), "log.md"),
            string.Join("\n", Enumerable.Range(0, 270).Select(i => $"[entry](note{i}.md)")) + "\n[again](../verify.ps1)");
        var report = new HarnessScan([Select(folder)], default).Read();
        Assert.True(report.Partial);
        Assert.Equal(256, report.Budget.Files);
        Assert.Equal(20, report.Budget.SkippedReferences);
        Assert.Contains(report.Reasons, reason => reason.Contains("파일 항목"));
        Assert.Equal(0, report.Unprocessed);
        var source = Assert.Single(report.Nodes, n => n.SkillLocation == "참조 원본");
        Assert.Contains(report.Nodes, n => n.SkillLocation == "Codex 설치 위치");
        Assert.Contains(report.Nodes, n => n.SkillLocation == "Claude Code 설치 위치");
        var script = Assert.Single(report.Nodes, n => n.Path == "verify.ps1");
        var history = Assert.Single(report.Nodes, n => n.Path == "docs/log.md");
        Assert.True(history.Incomplete);
        Assert.False(source.Incomplete);
        Assert.Contains(report.Edges, e => e.From == source.Id && e.To == script.Id);
        Assert.Contains(report.Edges, e => e.From == history.Id && e.To == script.Id);
    }

    [Fact]
    public void ReportsUnprocessedDocumentsWhenConnectionLimitIsReached()
    {
        var folder = Folder("dense");
        var docs = Folder("dense/docs");
        var references = string.Join("\n", Enumerable.Range(0, 50).Select(i => $"[item](page{i}.md)"));
        File.WriteAllText(Path.Join(folder, "AGENTS.md"), "[start](docs/page0.md)");
        for (int i = 0; i < 50; i++) File.WriteAllText(Path.Join(docs, $"page{i}.md"), references);
        var report = new HarnessScan([Select(folder)], default).Read();
        Assert.True(report.Partial);
        Assert.Equal(1600, report.Edges.Count);
        Assert.True(report.Unprocessed > 0);
        Assert.Contains(report.Reasons, reason => reason.Contains("연결"));
        Assert.True(report.Nodes.Count(n => n.Incomplete) >= report.Unprocessed);
    }

    [Fact]
    public void RejectsHardLinksPrivateFilesOversizeAndReplacedFolders()
    {
        var path = Folder("source");
        var selected = Select(path);
        var outside = Path.Join(temp.FullName, "outside.md");
        File.WriteAllText(outside, "[unsafe](exposed.md)");
        Assert.True(CreateHardLinkW(Path.Join(path, "CLAUDE.md"), outside, IntPtr.Zero));
        File.WriteAllText(Path.Join(path, "AGENTS.md"), "[big](big.md) [private](CLAUDE.local.md) [secret](.env) [link](../outside.md)");
        File.WriteAllText(Path.Join(path, "CLAUDE.local.md"), "[unsafe](exposed.md)");
        File.WriteAllText(Path.Join(path, "big.md"), new string('x', 262145));
        var report = new HarnessScan([selected], default).Read();
        Assert.True(report.Partial);
        Assert.Contains(report.Nodes, n => n.Status == "limit");
        Assert.Contains(report.Nodes, n => n.Status == "blocked");
        Assert.DoesNotContain(report.Nodes, n => n.Path is "exposed.md" or "CLAUDE.local.md" or ".env");
        Assert.Equal("[unsafe](exposed.md)", File.ReadAllText(outside));
        Directory.Move(path, Path.Join(temp.FullName, "moved"));
        Folder("source");
        Assert.Throws<IOException>(selected.Check);
        Assert.Throws<IOException>(() => Select(temp.FullName));
        Assert.Throws<IOException>(() => Select(Folder("data")));
    }

    [Fact]
    public void DoesNotTraverseDirectoryJunctions()
    {
        var target = Folder("outside");
        var folder = Folder("linked");
        File.WriteAllText(Path.Join(target, "check.md"), "[unsafe](exposed.md)");
        File.WriteAllText(Path.Join(folder, "AGENTS.md"), "[check](docs/check.md)");
        File.WriteAllText(Path.Join(folder, "harness.yaml"), SingleRoot + "rules: [{id: linked, path: docs/check.md}]");
        var junction = Path.Join(folder, "docs");
        var setup = new System.Diagnostics.ProcessStartInfo("pwsh")
        {
            UseShellExecute = false, CreateNoWindow = true,
            ArgumentList = { "-NoProfile", "-NonInteractive", "-Command",
                "New-Item -ItemType Junction -Path $env:TEST_LINK -Target $env:TEST_TARGET -ErrorAction Stop | Out-Null" }
        };
        setup.Environment["TEST_LINK"] = junction;
        setup.Environment["TEST_TARGET"] = target;
        using var process = System.Diagnostics.Process.Start(setup)!;
        Assert.True(process.WaitForExit(15000));
        Assert.Equal(0, process.ExitCode);
        try
        {
            Assert.Throws<UnauthorizedAccessException>(() => Select(junction));
            var report = new HarnessScan([Select(folder)], default).Read();
            Assert.Contains(report.Nodes, n => n.Path == "docs/check.md" && n.Status == "blocked");
            Assert.Contains(report.Convention.Items!, n => n.Id == "linked" && n.Status == "blocked");
            Assert.DoesNotContain(report.Nodes, n => n.Path.Contains("exposed"));
        }
        finally { Directory.Delete(junction); }
    }

    [Fact]
    public async Task OnlySessionOwnerMayAttachReadAndForgetAPickedFolder()
    {
        var backend = Folder("app/backend");
        File.WriteAllText(Path.Join(backend, "JasbyteArchive.slnx"), "");
        File.WriteAllText(Path.Join(Folder("app/frontend/dist"), "index.html"), "test");
        var first = Folder("one/game");
        var original = Path.Join(first, "AGENTS.md");
        File.WriteAllText(original, "private-source-marker");
        Queue<string?> choices = new([null, first, Folder("two/game"), Folder("companion")]);
        await using var app = LocalServer.Create(ServerMode.Built, backend, 0, Folder("data"),
            pickProject: () => Task.FromResult(choices.Dequeue()));
        var token = TestContext.Current.CancellationToken;
        await app.StartAsync(token);
        try
        {
            var url = app.Urls.Single();
            using var owner = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new(url) };
            using var other = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new(url) };
            const string route = "/api/v1/harness";
            var auth = await owner.GetFromJsonAsync<JsonElement>("/api/v1/session", token);
            await other.GetAsync("/api/v1/session", token);
            owner.DefaultRequestHeaders.Add("Origin", url);
            Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsync(route, null, token)).StatusCode);
            owner.DefaultRequestHeaders.Add("X-CSRF-Token", auth.GetProperty("csrf_token").GetString());
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await owner.PostAsJsonAsync(route, new { path = first }, token)).StatusCode);
            async Task<JsonElement> Pick(string path) =>
                await (await owner.PostAsync(path, null, token)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(token);
            Assert.True((await Pick(route)).GetProperty("cancelled").GetBoolean());
            var project = route + "/" + (await Pick(route)).GetProperty("id").GetString();
            Assert.NotEqual(project, route + "/" + (await Pick(route)).GetProperty("id").GetString());
            Assert.Equal(2, (await Pick(project + "/attach")).GetProperty("names").GetArrayLength());
            Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(project, token)).StatusCode);
            var scan = await owner.GetStringAsync(project, token);
            Assert.Contains("AGENTS.md", scan);
            Assert.DoesNotContain("private-source-marker", scan);
            Assert.DoesNotContain(temp.Name, scan);
            (await owner.DeleteAsync(project, token)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(project, token)).StatusCode);
            Assert.Equal("private-source-marker", File.ReadAllText(original));
        }
        finally { await app.StopAsync(CancellationToken.None); }
    }
}
