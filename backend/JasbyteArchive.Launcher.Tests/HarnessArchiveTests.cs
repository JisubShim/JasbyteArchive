using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using JasbyteArchive.Api;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using JasbyteArchive.Api.Services;
using JasbyteArchive.Launcher;
using Xunit;

namespace JasbyteArchive.Launcher.Tests;

public sealed partial class HarnessTests
{
    [Fact]
    public void DashboardSeparatesPathsFromRowsAndOnlyCreditsConfirmedRecovery()
    {
        var dir = Folder("dashboard");
        File.WriteAllText(Path.Join(dir, "harness.yaml"), SingleRoot + """
            specifications:
              - id: one
                spec: spec.md
                checks: [a]
              - id: two
                spec: two.md
                checks: [a, b]
              - id: three
                spec: three.md
            checks:
              - id: a
                path: ok.ps1
              - id: b
                path: absent.ps1
            """);
        foreach (var name in new[] { "spec.md", "two.md", "three.md", "ok.ps1" })
            File.WriteAllText(Path.Join(dir, name), "ok");
        File.WriteAllText(Path.Join(dir, "AGENTS.md"), "[missing](absent.ps1)");
        var scan = new HarnessScan([Select(dir)], default).Read();
        var totals = HarnessDiagnosis.Current(scan);
        Assert.Equal("valid", scan.Convention.Status);
        Assert.Equal(1, totals.Missing);
        Assert.Equal(3, totals.Alignment!.Specs);
        Assert.Equal(1, totals.Alignment.Covered);
        Assert.Equal(scan.Comparison!.Files.Concat(scan.Comparison.Relations).Count(r => r.State == "pending"),
            totals.Alignment.Pending);
        HarnessReport Sample(params HarnessNode[] items) => scan with
        {
            Convention = new("absent", []), Comparison = null, Nodes = [.. items], Edges = []
        };
        var lost = new HarnessNode(0, 0, "note.md", "document", "missing");
        var a = Sample(lost, lost with { Id = 1, Root = 1 }, lost with { Id = 2, Path = "third.md" });
        var b = Sample(lost with { Path = "NOTE.md", Status = "found" }, lost with { Id = 1, Root = 1, Status = "blocked" },
            lost with { Id = 2, Path = "new.md" });
        var points = HarnessDiagnosis.Trend([(1, a), (2, b), (3, b)]).ToArray();
        Assert.Null(points[0].Totals.Alignment);
        Assert.Null(points[0].Recovered);
        Assert.Equal(3, points[0].Totals.Missing);
        Assert.Equal(1, points[1].NewMissing);
        Assert.Equal(1, points[1].Recovered);
        Assert.Equal(0, points[2].NewMissing);
        Assert.Equal(0, points[2].Recovered);
    }

    [Fact]
    public void ProtectsAndBoundsHistoryAndKeepsLastGoodVersion()
    {
        var dir = Folder("one/demo");
        var target = Path.Join(dir, "AGENTS.md");
        var data = Folder("data");
        var root = Select(dir);
        var now = DateTimeOffset.UtcNow;
        HarnessArchive Store() => new(data, new WindowsHarnessProtection());
        HarnessReport Scan() => new HarnessScan([root], default).Read();
        HistoryState Access(string? action = null, string? ticket = null) =>
            Store().Access([root], Scan(), now, root.Check, action, ticket).State;
        File.WriteAllText(target, "private-marker\n[manual](manual.md)");
        File.WriteAllText(Path.Join(dir, "manual.md"), "hello");
        var initial = Access();
        Assert.False(initial.Enabled);
        Assert.Empty(Directory.GetFileSystemEntries(data));
        var saved = Access("30", initial.Ticket);
        Assert.Single(saved.Times!);
        var file = Assert.Single(Directory.GetFiles(Path.Join(data, "harness-history")));
        var bytes = File.ReadAllBytes(file);
        Assert.DoesNotContain("manual.md", Encoding.UTF8.GetString(bytes));
        Assert.DoesNotContain(dir, file);
        var unprotected = new WindowsHarnessProtection().Unprotect(bytes, Convert.FromHexString(Path.GetFileNameWithoutExtension(file)));
        var json = Encoding.UTF8.GetString(unprotected);
        Assert.DoesNotContain("private-marker", json);
        Assert.DoesNotContain(temp.Name, json);
        Assert.Contains("manual.md", json);
        File.WriteAllText(target, "\n\n[manual](manual.md)");
        Assert.False(Access().Due);
        Assert.Equal(saved.Ticket, Access().Ticket);
        Assert.Throws<ArchiveError>(() => Access("clear", initial.Ticket));
        Assert.Equal(bytes, File.ReadAllBytes(file));
        var other = Select(Folder("two/demo"));
        Assert.False(Store().Access([other], Scan(), now, other.Check).State.Enabled);
        Assert.Equal("held", Store().Access([root], Scan() with { Partial = true }, now, root.Check).State.Status);
        Assert.Throws<ArchiveError>(() => Store().Access([root], Scan() with { Partial = true }, now, root.Check, "sync", saved.Ticket));
        Assert.Equal(bytes, File.ReadAllBytes(file));
        for (int i = 0; i < 32; i++)
        {
            now = now.AddMinutes(1);
            File.WriteAllText(target, $"[manual](file{i}.md)");
            var state = Access();
            Assert.True(state.Due);
            saved = Access("sync", state.Ticket);
        }
        Assert.Equal(30, saved.Times!.Length);
        Assert.Equal(saved.Times, saved.Trend!.Select(p => p.Time));
        Assert.Null(saved.Trend![0].NewMissing);
        var paused = Access("off", saved.Ticket);
        Assert.False(paused.Enabled);
        Assert.Equal(saved.Times, paused.Times);
        File.WriteAllText(target, "changed");
        Assert.False(Access().Due);
        now = now.AddDays(31);
        var expired = Access();
        Assert.Empty(expired.Times!);
        Assert.Empty(expired.Trend!);
        Assert.True(expired.Due);
        var cleaned = Access("sync", expired.Ticket);
        Assert.False(cleaned.Due);
        Assert.Empty(cleaned.Times!);
        var resumed = Access("365", cleaned.Ticket);
        Assert.Single(resumed.Times!);
        var damaged = File.ReadAllBytes(file);
        damaged[^1] ^= 1;
        File.WriteAllBytes(file, damaged);
        Assert.Equal("unavailable", Access().Status);
        Assert.Throws<ArchiveError>(() => Access("90", resumed.Ticket));
        Assert.Equal(damaged, File.ReadAllBytes(file));
        File.WriteAllBytes(file, bytes);
        Assert.True(CreateHardLinkW(Path.Join(data, "other.bin"), file, IntPtr.Zero));
        Assert.Equal("unavailable", Access().Status);
        Assert.Throws<ArchiveError>(() => Access("clear", saved.Ticket));
        Assert.Equal(bytes, File.ReadAllBytes(file));
    }

    [Fact]
    public async Task HistoryRequiresLiveScopeAndRevisionAndReconnectsWithoutGrantingAccess()
    {
        var backend = Folder("host/backend");
        File.WriteAllText(Path.Join(backend, "JasbyteArchive.slnx"), "");
        File.WriteAllText(Path.Join(Folder("host/frontend/dist"), "index.html"), "test");
        var dir = Folder("project");
        var target = Path.Join(dir, "AGENTS.md");
        File.WriteAllText(target, "private-marker");
        File.WriteAllText(Path.Join(dir, "harness.yaml"), SingleRoot);
        await using var app = LocalServer.Create(ServerMode.Built, backend, 0, Folder("data"),
            pickProject: () => Task.FromResult<string?>(dir), protection: new WindowsHarnessProtection());
        var ct = TestContext.Current.CancellationToken;
        await app.StartAsync(ct);
        try
        {
            var url = app.Urls.Single();
            using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new(url) };
            using var other = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new(url) };
            async Task Login(HttpClient c)
            {
                var s = await c.GetFromJsonAsync<JsonElement>("/api/v1/session", ct);
                c.DefaultRequestHeaders.Add("Origin", url);
                c.DefaultRequestHeaders.Add("X-CSRF-Token", s.GetProperty("csrf_token").GetString());
            }
            await Login(client);
            await Login(other);
            const string route = "/api/v1/harness";
            async Task<JsonElement> Post(string path) =>
                await (await client.PostAsync(path, null, ct)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(ct);
            var project = route + "/" + (await Post(route)).GetProperty("id").GetString();
            async Task<JsonElement> Read() => (await client.GetFromJsonAsync<JsonElement>(project, ct)).GetProperty("archive");
            string Command(string action, JsonElement state) => project + "/history/" + action + "/" + state.GetProperty("ticket").GetString();
            var initial = await Read();
            var enable = Command("90", initial);
            Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync(enable, null, ct)).StatusCode);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsJsonAsync(enable, new { path = dir }, ct)).StatusCode);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsync(enable + "?days=1", null, ct)).StatusCode);
            client.DefaultRequestHeaders.Remove("X-CSRF-Token");
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(enable, null, ct)).StatusCode);
            client.DefaultRequestHeaders.Remove("Origin");
            await Login(client);
            var first = (await Post(enable)).GetProperty("state");
            Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync(enable, null, ct)).StatusCode);
            File.WriteAllText(target, "[missing](extra.md)");
            Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync(Command("clear",first), null, ct)).StatusCode);
            var second = (await Post(Command("sync", await Read()))).GetProperty("state");
            var times = second.GetProperty("times");
            Assert.Equal(2, times.GetArrayLength());
            var trend = second.GetProperty("trend");
            Assert.Equal(2, trend.GetArrayLength());
            Assert.Equal(1, trend[1].GetProperty("new_missing").GetInt32());
            Assert.Equal(1, second.GetProperty("current").GetProperty("missing").GetInt32());
            Assert.DoesNotContain("extra.md", second.ToString());
            var compare = Command("compare", second);
            var pair = (await Post($"{compare}/{times[0]}/{times[1]}")).GetProperty("pair");
            Assert.Equal(2, pair.GetArrayLength());
            Assert.DoesNotContain("private-marker", pair.ToString());
            Assert.DoesNotContain(temp.Name, pair.ToString());
            Assert.Contains("extra.md", pair[1].ToString());
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsync($"{compare}/{times[1]}/{times[0]}",null,ct)).StatusCode);
            (await client.DeleteAsync(project, ct)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(Command("clear",second),null,ct)).StatusCode);
            project = route + "/" + (await Post(route)).GetProperty("id").GetString();
            Assert.Equal(2, (await Read()).GetProperty("times").GetArrayLength());
            var cleared = (await Post(Command("clear",await Read()))).GetProperty("state");
            Assert.False(cleared.GetProperty("enabled").GetBoolean());
            Assert.Equal(0, cleared.GetProperty("trend").GetArrayLength());
            Assert.Equal(0, (await Read()).GetProperty("times").GetArrayLength());
        }
        finally { await app.StopAsync(CancellationToken.None); }
    }
}
