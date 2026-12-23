using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JasbyteArchive.Api;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Endpoints;
using JasbyteArchive.Api.Repositories;
using JasbyteArchive.Api.Services;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace JasbyteArchive.Launcher.Tests;

public sealed partial class HarnessTests
{
    [Fact]
    public void KnowledgeChecksTheSourceAndIndexBeforeSearchReadOrTraversal()
    {
        var token = TestContext.Current.CancellationToken;
        var settings = new ArchiveSettings(Folder("data"));
        settings.Initialize();
        var archive = new ArchiveService(settings);
        archive.Rebuild();
        DocumentView Add(string title, string policy = "allow_external", string status = "reviewed",
            string body = "needle", params Guid[] links) =>
            archive.Save(new(title,"Inbox",[],"knowledge",status,policy,links,body), null, null, token);
        var local = Add("forbidden-local", "local_only");
        var ok = Add("allowed-target");
        var source = Add("allowed-source", body:$"needle [forbidden-label](#jasbyte-note-{local.Id})",
            links:[local.Id,ok.Id]);
        var archived = Add("forbidden-archive", status:"archived");
        var trash = Add("forbidden-trash");
        archive.Move(trash.Id, false, trash.Revision, token);
        var stale = Add("forbidden-stale");
        var missing = Add("forbidden-missing");
        var invalid = Add("forbidden-invalid");
        var files = new MarkdownRepository(settings).Scan();
        string PathOf(DocumentView note) => Path.Join(settings.Notes, files.Find(note.Id).Filename);
        File.AppendAllText(PathOf(stale), "modified");
        File.WriteAllLines(PathOf(missing), File.ReadAllLines(PathOf(missing)).Where(l=>!l.StartsWith("ai_policy:")));
        File.WriteAllText(PathOf(invalid), File.ReadAllText(PathOf(invalid)).Replace("allow_external", "maybe"));
        string Result(string tool, object input) => JsonSerializer.Serialize(
            McpQuery.Parse(tool, JsonSerializer.SerializeToElement(input)).Knowledge(settings));
        const string project = "example";
        var search = Result("search_documents", new { project, query="needle", limit=10 });
        var related = Result("get_related_documents", new { project, id=source.Id });
        var read = Result("read_document", new { project, id=source.Id });
        Assert.Contains("allowed-source", search);
        Assert.Contains("allowed-target", related);
        Assert.Contains("needle", read);
        Assert.DoesNotContain("forbidden", search + related + read);
        foreach (var note in new[] {local, archived, trash, stale, missing, invalid})
        {
            Assert.DoesNotContain(note.Id.ToString(), search + related + read);
            foreach (var tool in new[] {"read_document", "get_related_documents"})
                Assert.Throws<ArchiveError>(()=>Result(tool, new { project, id=note.Id }));
        }
        Assert.Throws<ArchiveError>(()=>Result("search_documents", new { project, query="needle", limit=11 }));
        Assert.Throws<ArchiveError>(()=>Result("read_document", new { project, id=ok.Id, path="other" }));
        new SqliteIndex(settings).MarkDirty();
        Assert.Throws<ArchiveError>(()=>Result("read_document", new { project, id=ok.Id }));
    }

    private sealed class ReviewClock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task McpGrantAndSingleReviewNeverSurviveSwitchExpiryOrSourceChanges()
    {
        var backend = Folder("app/backend");
        File.WriteAllText(Path.Join(backend, "JasbyteArchive.slnx"), "");
        File.WriteAllText(Path.Join(Folder("app/frontend/dist"), "index.html"), "test");
        var folder = Folder("sample");
        var file = Path.Join(folder,"AGENTS.md");
        File.WriteAllText(file, "[ignored](docs/test.md) " + new string('가', 6000) + "🚩");
        File.WriteAllText(Path.Join(Folder("sample/docs"),"test.md"), "never");
        var data = Folder("data");
        var settings = new ArchiveSettings(data);
        settings.Initialize();
        var archive = new ArchiveService(settings);
        archive.Rebuild();
        var fields = new Fields("allowed","Inbox",[],"knowledge","reviewed","allow_external",[],"sample");
        var note = archive.Save(fields,null,null,TestContext.Current.CancellationToken);
        var folders = new Queue<string>([folder, Folder("other")]);
        await using var app = LocalServer.Create(ServerMode.Built, backend, 0, data,
            pickProject: () => Task.FromResult<string?>(folders.Dequeue()));
        var clock = new ReviewClock();
        var endpoints = app.Services.GetRequiredService<ArchiveEndpoints>();
        McpPipe.Attach(app, (request, result, _) => Task.FromResult(
            request.StartsWith("get_project_context ") && result.Contains("AGENTS.md")), clock);
        var token = TestContext.Current.CancellationToken;
        await app.StartAsync(token);
        try
        {
            var url = app.Urls.Single();
            HttpClient Client() => new(new HttpClientHandler { UseProxy=false }) { BaseAddress=new(url) };
            using var owner = Client();
            using var other = Client();
            foreach (var client in new[] {owner,other})
            {
                var session = await client.GetFromJsonAsync<JsonElement>("/api/v1/session", token);
                client.DefaultRequestHeaders.Add("Origin", url);
                client.DefaultRequestHeaders.Add("X-CSRF-Token",session.GetProperty("csrf_token").GetString());
            }
            const string access = "/api/v1/mcp";
            const string harness = "/api/v1/harness";
            async Task<string> SelectAsync() => (await (await owner.PostAsync(harness,null,token))
                .Content.ReadFromJsonAsync<JsonElement>(token)).GetProperty("id").GetString()!;
            var first = await SelectAsync();
            var second = await SelectAsync();
            const string project = "sample";
            const string context = "get_project_context";
            const string open = "read_project_document";
            int count = 0;
            Task<string?> QueryAsync(string tool, object args, Func<Task<bool>>? decision=null) =>
                endpoints.QueryAsync(tool,JsonSerializer.SerializeToElement(args),(_,preview,_) =>
                {
                    count++;
                    Assert.DoesNotContain("test.md", tool == context ? preview : "");
                    Assert.DoesNotContain(folder, preview);
                    return decision?.Invoke() ?? Task.FromResult(true);
                },token);
            Assert.Null(await QueryAsync(context,new {project}));
            Assert.Equal(HttpStatusCode.NotFound,(await other.PostAsync(access+"/"+first,null,token)).StatusCode);
            (await owner.PostAsync(access+"/"+first,null,token)).EnsureSuccessStatusCode();
            Assert.Null(await QueryAsync(context,new {project="other"}));
            Assert.Equal(0,count);
            Assert.Null(await QueryAsync(context,new {project},()=>Task.FromResult(false)));
            var list = await QueryAsync(context,new {project});
            Assert.Equal(list, await McpPipe.SendAsync(context, JsonSerializer.SerializeToElement(new {project}), token));
            using var result = JsonDocument.Parse(list!);
            var id = result.RootElement.GetProperty("items")[0].GetProperty("id").GetGuid();
            var body = await QueryAsync(open,new {project,id,offset=6000});
            Assert.Contains("🚩",JsonSerializer.Deserialize<JsonElement>(body!).GetProperty("text").GetString());
            Assert.Null(await QueryAsync(open,new {project,id},() =>
            {
                File.AppendAllText(file, "changed outside page");
                return Task.FromResult(true);
            }));
            await Assert.ThrowsAsync<ArchiveError>(()=>QueryAsync("read_document",new {project,id=note.Id},() =>
            {
                archive.Save(fields with {AiPolicy="local_only"},note.Id,note.Revision,token);
                return Task.FromResult(true);
            }));
            Assert.Null(await QueryAsync(context,new {project},async () =>
            {
                (await owner.PostAsync(access+"/"+second,null,token)).EnsureSuccessStatusCode();
                return true;
            }));
            await Assert.ThrowsAsync<ArchiveError>(()=>QueryAsync(open,new {project="other",id}));
            clock.Now = clock.Now.AddMinutes(30);
            Assert.Null(await QueryAsync(context,new {project="other"}));
            (await owner.PostAsync(access+"/"+first,null,token)).EnsureSuccessStatusCode();
            (await owner.DeleteAsync(access,token)).EnsureSuccessStatusCode();
            Assert.Null(await QueryAsync(context,new {project}));
            (await owner.PostAsync(access+"/"+first,null,token)).EnsureSuccessStatusCode();
            (await owner.DeleteAsync(harness+"/"+first,token)).EnsureSuccessStatusCode();
            Assert.Null(await QueryAsync(context,new {project}));
            owner.DefaultRequestHeaders.Remove("X-CSRF-Token");
            Assert.Equal(HttpStatusCode.Forbidden,(await owner.PostAsync(access+"/"+second,null,token)).StatusCode);
        }
        finally { await app.StopAsync(CancellationToken.None); }
    }
}
