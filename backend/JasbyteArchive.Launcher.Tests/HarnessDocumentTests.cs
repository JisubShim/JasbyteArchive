using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using JasbyteArchive.Api;
using JasbyteArchive.Api.Domain;
using Xunit;

namespace JasbyteArchive.Launcher.Tests;

public sealed partial class HarnessTests
{
    [Fact]
    public void DocumentReplacementPreservesOriginalOnLateConflictAndRejectsLinks()
    {
        var root = Select(Folder("edit"));
        var file = Path.Join(root.PathName, "rules.md");
        File.WriteAllText(file, "첫 줄\r\n", new UTF8Encoding(true));
        var opened = root.OpenDocument("rules.md");
        Assert.Equal("첫 줄\n", opened.Body);
        root.SaveDocument("rules.md", opened.Revision, "둘째\n", () => {});
        Assert.Equal(Encoding.UTF8.GetBytes("\uFEFF둘째\r\n"), File.ReadAllBytes(file));
        var revision = root.OpenDocument("rules.md").Revision;
        Assert.Throws<ArchiveError>(() => root.SaveDocument("rules.md", revision, new string('가', 100000), () => {}));
        Assert.Throws<ArchiveError>(() => root.SaveDocument("rules.md", revision, "lost", () => File.WriteAllText(file, "outside")));
        Assert.Equal("outside", File.ReadAllText(file));
        Assert.Single(Directory.GetFiles(root.PathName));
        revision = root.OpenDocument("rules.md").Revision;
        Assert.Throws<FileNotFoundException>(() => root.SaveDocument("rules.md", revision, "lost", () => File.Delete(file)));
        Assert.Empty(Directory.GetFiles(root.PathName));
        var other = Path.Join(Folder("outside"), "readme.md");
        File.WriteAllText(other, "outside");
        Assert.True(CreateHardLinkW(file, other, IntPtr.Zero));
        Assert.Throws<UnauthorizedAccessException>(() => root.SaveDocument("rules.md", revision, "lost", () => {}));
        Assert.Equal("outside", File.ReadAllText(other));
    }

    [Fact]
    public async Task DocumentsRequireCurrentProjectEvidenceSessionAndOriginalRevision()
    {
        var backend = Folder("app/backend");
        File.WriteAllText(Path.Join(backend, "JasbyteArchive.slnx"), "");
        File.WriteAllText(Path.Join(Folder("app/frontend/dist"), "index.html"), "test");
        var folder = Folder("project");
        var entry = Path.Join(folder, "AGENTS.md");
        var file = Path.Join(Folder("project/rules"), "flow.md");
        File.WriteAllText(entry, "[rules](rules/flow.md) [script](run.ps1)");
        File.WriteAllText(Path.Join(folder, "run.ps1"), "never");
        File.WriteAllText(file, "private-marker");
        await using var app = LocalServer.Create(ServerMode.Built, backend, 0, Folder("data"),
            pickProject: () => Task.FromResult<string?>(folder));
        var token = TestContext.Current.CancellationToken;
        await app.StartAsync(token);
        try
        {
            var url = app.Urls.Single();
            using var owner = new HttpClient(new HttpClientHandler { UseProxy=false }) { BaseAddress=new(url) };
            using var other = new HttpClient(new HttpClientHandler { UseProxy=false }) { BaseAddress=new(url) };
            foreach (var client in new[] { owner, other })
            {
                var session = await client.GetFromJsonAsync<JsonElement>("/api/v1/session", token);
                client.DefaultRequestHeaders.Add("Origin", url);
                client.DefaultRequestHeaders.Add("X-CSRF-Token", session.GetProperty("csrf_token").GetString());
            }
            const string route = "/api/v1/harness";
            var picked = await (await owner.PostAsync(route, null, token)).Content.ReadFromJsonAsync<JsonElement>(token);
            var project = route + "/" + picked.GetProperty("id").GetString();
            var scan = await owner.GetFromJsonAsync<JsonElement>(project, token);
            Assert.DoesNotContain("private-marker", scan.GetRawText());
            var files = scan.GetProperty("documents").EnumerateArray().ToArray();
            Assert.Equal(2, files.Length);
            var key = files.Single(f => f.GetProperty("path").GetString() == "rules/flow.md").GetProperty("key").GetString();
            var path = project + "/documents/" + key;
            Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync(path, null, token)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await owner.PostAsync(project+"/documents/"+Guid.NewGuid(),null,token)).StatusCode);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await owner.PostAsJsonAsync(path, new { path=file }, token)).StatusCode);
            var response = await owner.PostAsync(path, null, token);
            Assert.True(response.Headers.CacheControl?.NoStore);
            var doc = await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(token);
            Assert.Equal("private-marker", doc.GetProperty("body").GetString());
            var revision = doc.GetProperty("revision").GetString();
            var change = new { revision, body="saved" };
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await owner.PutAsJsonAsync(path, new { revision, body="x", path=file }, token)).StatusCode);
            (await owner.PutAsJsonAsync(path, change, token)).EnsureSuccessStatusCode();
            Assert.Equal("saved", File.ReadAllText(file));
            Assert.Equal(HttpStatusCode.Conflict, (await owner.PutAsJsonAsync(path, new { revision, body="stale" }, token)).StatusCode);
            File.WriteAllText(entry, "reference removed");
            Assert.Equal(HttpStatusCode.NotFound, (await owner.PutAsJsonAsync(path, change, token)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await owner.PostAsync(path, null, token)).StatusCode);
            Assert.Equal("saved", File.ReadAllText(file));
            (await owner.DeleteAsync(project, token)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.NotFound, (await owner.PostAsync(path, null, token)).StatusCode);
            owner.DefaultRequestHeaders.Remove("X-CSRF-Token");
            Assert.Equal(HttpStatusCode.Forbidden, (await owner.PutAsJsonAsync(path, change, token)).StatusCode);
        }
        finally { await app.StopAsync(CancellationToken.None); }
    }
}
