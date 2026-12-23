using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JasbyteArchive.Api;
using JasbyteArchive.Api.Services;
using Xunit;

namespace JasbyteArchive.Launcher.Tests;

public sealed partial class HarnessTests
{
    private const string SingleRoot = "version: 1\nproject: {id: demo, name: Demo}\nagents: {codex: {instructions: AGENTS.md}}\n";
    private const string TwoRoots = """
        version: 1
        project: {id: demo, name: Demo}
        roots: {src: {role: source}, notes: {role: documentation}}
        agents: {codex: {instructions: src:AGENTS.md, skills: [verify]}}
        skills: [{id: verify, path: notes:skills/verify.md, checks: [test]}]
        checks: [{id: test, path: src:test.ps1}]
        """;

    [Fact]
    public void ReloadDropsOldDeclarationsButKeepsAutomaticAnalysis()
    {
        var dir = Folder("source");
        var root = Select(dir);
        File.WriteAllText(Path.Join(dir, "AGENTS.md"), "file-marker");
        File.WriteAllText(Path.Join(Folder("source/docs"), "harness.yaml"), SingleRoot);
        var path = Path.Join(dir, "harness.yaml");
        HarnessReport Scan() => new HarnessScan([root], default).Read();
        var before = Scan();
        Assert.Equal("absent", before.Convention.Status);
        File.WriteAllText(path, SingleRoot);
        Assert.Single(Scan().Convention.Links!);
        File.WriteAllText(path, SingleRoot + "private-marker: secret");
        var invalid = Scan();
        Assert.Equal("schema", invalid.Convention.Status);
        Assert.Null(invalid.Convention.Items);
        Assert.Equal(before.Edges, invalid.Edges);
        Assert.DoesNotContain("marker", JsonSerializer.Serialize(invalid));
        File.WriteAllBytes(path, [0xff]);
        Assert.Equal("syntax", Scan().Convention.Status);
        File.WriteAllText(path, new string('a', 65537));
        Assert.Equal("limit", Scan().Convention.Status);
        File.Delete(path);
        Assert.Equal("absent", Scan().Convention.Status);
        var outside = Path.Join(temp.FullName, "other.yaml");
        File.WriteAllText(outside, SingleRoot);
        Assert.True(CreateHardLinkW(path, outside, IntPtr.Zero));
        Assert.Equal("unreadable", Scan().Convention.Status);
        Assert.Throws<OperationCanceledException>(() => new HarnessScan([root], new CancellationToken(true)).Read());
    }

    [Fact]
    public void ChecksApprovedFilesWithoutParsingTargetsOrFollowingLinks()
    {
        var dir = Folder("source");
        var outside = Path.Join(temp.FullName, "other.md");
        File.WriteAllText(outside, "outside-marker");
        Assert.True(CreateHardLinkW(Path.Join(dir, "link.md"), outside, IntPtr.Zero));
        var check = Path.Join(dir, "test.ps1");
        File.WriteAllText(check, "script-marker");
        File.WriteAllText(Path.Join(dir, "harness.yaml"), SingleRoot + """
            rules:
              - {id: denied, path: vault/private.md}
              - {id: local, path: CLAUDE.local.md}
              - {id: link, path: link.md}
              - {id: locked, path: locked.md}
              - {id: absent, path: docs/absent.md}
            checks: [{id: script, path: test.ps1}]
            """);
        using var locked = File.Create(Path.Join(dir, "locked.md"));
        var report = new HarnessScan([Select(dir)], default).Read();
        var items = report.Convention.Items!;
        Assert.Equal(3, items.Count(n => n.Status == "blocked" && n.Path == null));
        Assert.Contains(items, n => n.Status == "unknown" && n.Id == "locked");
        Assert.Equal(1, report.Convention.Unprocessed);
        Assert.Contains(items, n => n.Status == "missing" && n.Id == "absent");
        Assert.Contains(items, n => n.Status == "present" && n.Id == "script");
        var json = JsonSerializer.Serialize(report);
        Assert.DoesNotContain("marker", json);
        Assert.DoesNotContain("private.md", json);
        Assert.Equal("script-marker", File.ReadAllText(check));
    }

    [Fact]
    public void NeverUsesTheOtherRootAndSharesFileBudget()
    {
        var src = Folder("app");
        var docs = Folder("notes");
        File.WriteAllText(Path.Join(docs, "AGENTS.md"), "not the intended file");
        File.WriteAllText(Path.Join(Folder("notes/skills"), "verify.md"), "marker");
        var file = Path.Join(docs, "harness.yaml");
        File.WriteAllText(file, TwoRoots);
        var partial = new HarnessScan([Select(docs)], default).Read(new(0, null, 0)).Convention;
        Assert.Equal(2, partial.Items!.Count(n => n.Status == "unbound"));
        Assert.Single(partial.Items!, n => n.Status == "present");
        var full = new HarnessScan([Select(src), Select(docs)], default).Read(new(1, 0, 1)).Convention;
        Assert.Equal(["instructions", "skills", "checks"], full.Links!.Select(link => link.Field));
        Assert.Equal([4L, 4L, 5L], full.Links!.Select(link => link.Line));
        Assert.Contains(full.Items!, n => n.Root == 0 && n.Status == "missing" && n.Path == "AGENTS.md");
        File.WriteAllText(file, SingleRoot + "specifications:\n" + string.Concat(Enumerable.Range(0, 90)
            .Select(i => $"  - {{id: s{i}, spec: s{i}.md, plan: p{i}.md, tasks: t{i}.md}}\n")));
        var limited = new HarnessScan([Select(docs)], default).Read();
        Assert.True(limited.Partial);
        Assert.Equal(271 - 158, limited.Convention.Unprocessed);
        Assert.Equal(180 + 1, limited.Convention.Links!.Length);
        Assert.Equal(limited.Convention.Unprocessed, limited.Convention.Items!.Count(i => i.Status == "unknown"));
    }

    [Fact]
    public async Task CandidateAndBindingsAreExplicitAndSessionScoped()
    {
        var backend = Folder("host/backend");
        File.WriteAllText(Path.Join(backend, "JasbyteArchive.slnx"), "");
        File.WriteAllText(Path.Join(Folder("host/frontend/dist"), "index.html"), "test");
        var src = Folder("app");
        var docs = Folder("notes");
        File.WriteAllText(Path.Join(src, "harness.yaml"), SingleRoot);
        var file = Path.Join(docs, "harness.yaml");
        File.WriteAllText(file, TwoRoots);
        File.WriteAllText(Path.Join(src, "AGENTS.md"), "private-marker");
        Queue<string?> choices = new([src, docs]);
        await using var app = LocalServer.Create(ServerMode.Built, backend, 0, Folder("data"),
            pickProject: () => Task.FromResult(choices.Dequeue()));
        var ct = TestContext.Current.CancellationToken;
        await app.StartAsync(ct);
        try
        {
            var url = app.Urls.Single();
            using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new(url) };
            using var other = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new(url) };
            async Task Login(HttpClient c)
            {
                var session = await c.GetFromJsonAsync<JsonElement>("/api/v1/session", ct);
                c.DefaultRequestHeaders.Add("Origin", url);
                c.DefaultRequestHeaders.Add("X-CSRF-Token", session.GetProperty("csrf_token").GetString());
            }
            await Login(client);
            await Login(other);
            const string route = "/api/v1/harness";
            async Task<JsonElement> Post(string path) =>
                await (await client.PostAsync(path, null, ct)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(ct);
            var project = route + "/" + (await Post(route)).GetProperty("id").GetString();
            var config = project + "/convention/";
            async Task<JsonElement> Read() => (await client.GetFromJsonAsync<JsonElement>(project, ct)).GetProperty("convention");
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsync(config + "1/-/-", null, ct)).StatusCode);
            await Post(project + "/attach");
            Assert.Equal("conflict", (await Read()).GetProperty("status").GetString());
            Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync(config + "1/0/1", null, ct)).StatusCode);
            foreach (var bad in new[] { "1/0/0", "2/-/-", "1/2/0", "x/-/-", "1/-/-?path=x", "0/1/0" })
                Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsync(config + bad, null, ct)).StatusCode);
            Assert.Equal(HttpStatusCode.UnprocessableEntity,
                (await client.PostAsJsonAsync(config + "1/0/1", new { path = src }, ct)).StatusCode);
            var unbound = (await Post(config + "1/-/-")).GetProperty("convention");
            Assert.Equal(3, unbound.GetProperty("items").EnumerateArray().Count(n => n.GetProperty("status").GetString() == "unbound"));
            await Post(config + "1/0/1");
            var bound = await Read();
            Assert.Equal(1, bound.GetProperty("selected").GetInt32());
            Assert.Equal(["instructions", "skills", "checks"],
                bound.GetProperty("links").EnumerateArray().Select(link => link.GetProperty("field").GetString()));
            Assert.DoesNotContain(temp.Name, bound.ToString());
            Assert.DoesNotContain("private-marker", bound.ToString());
            Assert.Contains(bound.GetProperty("items").EnumerateArray(), i => i.GetProperty("status").GetString() == "present");
            File.WriteAllText(file, TwoRoots.Replace("src:", "code:"));
            Assert.Equal(3, (await Read()).GetProperty("items").EnumerateArray().Count(n => n.GetProperty("status").GetString() == "unbound"));
            File.Delete(file);
            Assert.Equal("conflict", (await Read()).GetProperty("status").GetString());
            Assert.Equal("valid", (await Post(config + "-/-/-")).GetProperty("convention").GetProperty("status").GetString());
            client.DefaultRequestHeaders.Remove("X-CSRF-Token");
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(config + "0/-/-", null, ct)).StatusCode);
            client.DefaultRequestHeaders.Remove("Origin");
            await Login(client);
            (await client.DeleteAsync(project, ct)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(config + "0/-/-", null, ct)).StatusCode);
        }
        finally { await app.StopAsync(CancellationToken.None); }
    }
}
