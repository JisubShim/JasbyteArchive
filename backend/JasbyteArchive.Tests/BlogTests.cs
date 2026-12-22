using System.Net.Http.Json;
using System.Text.Json.Nodes;
using JasbyteArchive.Api;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using JasbyteArchive.Api.Services;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests
{
    private const string Drafts = "blog/drafts";
    private const string Candidates = "blog/candidates";
    private static string Rev(JsonNode value) => value["revision"]!.ToString();
    private static object NewDraft(Guid id, params JsonNode[] notes) =>
        new { id, sources = notes.Select(n => new { id = n["id"]!.ToString(), revision = Rev(n) }) };

    [Fact]
    public async Task BlogSelectionAndDraftsKeepNotesPrivateAndDetectConflicts()
    {
        await Send("GET", Candidates, status: 403);
        await Send("POST", Drafts, new { }, 403);
        await Login();
        var note = await Create("비공개원본");
        var path = Directory.GetFiles(Notes).Single();
        var original = File.ReadAllBytes(path);
        var modified = File.GetLastWriteTimeUtc(path);
        var index = File.ReadAllBytes(Index);
        var select = Candidates + "/" + note["id"];
        var empty = await Send("GET", Candidates);
        Assert.False(Directory.Exists(Path.Join(root.FullName, "blog")));
        var yes = new { selected = true };
        await Send("PUT", select, yes, 422);
        await Send("GET", Drafts + "/bad.md", status: 422);
        await Send("POST", Drafts, new { id = Guid.NewGuid(), sources = new[] { "bad" } }, 422);
        var list = await Send("PUT", select, yes, revision: Rev(empty));
        await Send("PUT", select, yes, 409, Rev(empty));
        Assert.Single((await Send("PUT", select, yes, revision: Rev(list)))["items"]!.AsArray());

        var id = Guid.NewGuid();
        var url = Drafts + "/" + id;
        var input = NewDraft(id, note);
        var saved = await Send("POST", Drafts, input, 201);
        Assert.Equal(Rev(saved), Rev(await Send("POST", Drafts, input, 201)));
        Assert.Equal("", saved["content"]!["body"]!.ToString());
        Assert.DoesNotContain("비공개원본", File.ReadAllText(Path.Join(root.FullName, "blog", "drafts", id + ".md")));
        await Send("PUT", select, new { selected = false }, revision: Rev(list));
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(modified, File.GetLastWriteTimeUtc(path));
        Assert.Equal(index, File.ReadAllBytes(Index));

        var edit = saved["content"]!;
        edit["body"] = "fixture-marker\r\n---\n";
        foreach (var slug in new[] { "a--b", "a b", "A", "a/b", "https://test", "a%20", "-abc", "a.", new string('a', 65) })
        {
            edit["slug"] = slug;
            await Send("PUT", url, edit, 422, Rev(saved));
        }
        edit["slug"] = "test-1";
        var newer = await Send("PUT", url, edit, revision: Rev(saved));
        await Send("PUT", url, edit, 409, Rev(saved));
        var fetched = await Send("GET", url);
        Assert.Equal(Rev(newer), Rev(fetched));
        Assert.Equal(edit["body"]!.ToString(), fetched["content"]!["body"]!.ToString());
        Assert.Single(fetched["content"]!["sources"]!.AsArray());
        var other = await Send("POST", Drafts, NewDraft(Guid.NewGuid(), note), 201);
        await Send("PUT", Drafts + "/" + other["id"], edit, 409, Rev(other));
        edit["slug"] = "";
        edit["body"] = new string('x', 262145);
        await Send("PUT", url, edit, 413, Rev(newer));
        edit["body"] = "";
        edit["id"] = id;
        await Send("PUT", url, edit, 422, Rev(newer));
        Assert.Equal(0, (int)(await Send("GET", "search?q=fixture-marker"))["total"]!);
        var archived = await Send("PUT", "documents/" + note["id"], Edit("보관", [], "archived"), revision: Rev(note));
        await Send("PUT", select, yes, 409, Rev(empty));
        await Send("DELETE", "documents/" + note["id"], revision: Rev(archived));
        await Send("PUT", select, yes, 409, Rev(empty));
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", "https://example.invalid");
        await Send("POST", url + "/preview", new {channel = "velog"}, 403, Rev(newer));
        await Send("PUT", url, edit, 403, Rev(newer));
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", Origin);
        client.DefaultRequestHeaders.Remove("X-CSRF-Token");
        await Send("POST", Drafts, input, 403);
        await Send("PUT", select, yes, 403, Rev(empty));
    }

    private async Task<JsonNode?> DraftPng(string path, string revision, byte[] png, int expected = 200)
    {
        using var content = new ByteArrayContent(png);
        content.Headers.ContentType = new("image/png");
        using var request = new HttpRequestMessage(HttpMethod.Put, path) { Content = content };
        request.Headers.TryAddWithoutValidation("If-Match", $"\"{revision}\"");
        using var response = await client.SendAsync(request, Token);
        Assert.Equal(expected, (int)response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Token));
    }

    [Fact]
    public async Task BlogCopiesAreImmutableAndSourcesRequireExplicitReconfirmation()
    {
        await Login();
        var note = await Create("기록");
        var id = Guid.NewGuid();
        var url = Drafts + "/" + id;
        var draft = await Send("POST", Drafts, NewDraft(id, note), 201);
        var image = Guid.NewGuid();
        var path = $"{url}/images/{image}";
        var other = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
        await DraftPng(path, Rev(note), Pixel(), 409);
        await DraftPng(path, Rev(draft), [1,2], 422);
        await DraftPng(path, Rev(draft), Pixel());
        var asset = await DraftPng(path, Rev(draft), Pixel());
        await DraftPng(path, Rev(draft), other, 409);
        var edit = draft["content"]!;
        edit["images"] = new JsonArray(asset);
        asset!["alt"] = "사본";
        edit["body"] = $"![사본](../assets/{id}/{image}.png)";
        var second = await Send("POST", Drafts, NewDraft(Guid.NewGuid(), note), 201);
        await Send("PUT", Drafts + "/" + second["id"], edit, 404, Rev(second));
        draft = await Send("PUT", url, edit, revision: Rev(draft));
        Assert.Equal(Pixel(), await client.GetByteArrayAsync(path, Token));

        async Task<string> State() => (await Send("GET", url))["source_states"]![0]!["state"]!.ToString();
        var moved = Path.Join(Notes, "이름 변경.md");
        File.Move(Directory.GetFiles(Notes).Single(), moved);
        Assert.Equal("reindex", await State());
        await Send("POST", "index/rebuild");
        Assert.Equal("active", await State());
        File.AppendAllText(moved, "새 문장");
        Assert.Equal("reindex", await State());
        await Send("POST", "index/rebuild");
        Assert.Equal("changed", await State());
        draft = await Send("PUT", url, edit, revision: Rev(draft));
        Assert.Equal("changed", await State());
        var current = await Send("GET", "documents/" + note["id"]);
        edit["sources"]![0]!["revision"] = Rev(current);
        draft = await Send("PUT", url, edit, revision: Rev(draft));
        Assert.Equal("active", await State());
        var archived = await Send("PUT", "documents/" + note["id"], Edit("보관", [], "archived"), revision: Rev(current));
        Assert.Equal("archived", await State());
        await Send("DELETE", "documents/" + note["id"], revision: Rev(archived));
        Assert.Equal("missing", await State());
        await Send("PUT", url, edit, revision: Rev(draft));
        Assert.Equal(Pixel(), await client.GetByteArrayAsync(path, Token));
    }

    [Fact]
    public async Task BlogBackupPreservesDraftsAndRejectsUnexpectedFilesOrRace()
    {
        await Login();
        var note = await Create("백업용 출처");
        var second = await Create("두 번째 기록");
        var third = await Create("세 번째 기록");
        var data = new ArchiveSettings(root.FullName);
        var folder = Directory.CreateTempSubdirectory("jasbyte-blog-restore-");
        try
        {
            var old = Guid.Parse((await Send("POST","backups",status:201))["id"]!.ToString());
            var legacy = Path.Join(folder.FullName, "legacy");
            Assert.Equal(0, await RestoreCli(old,legacy));
            Assert.Empty(new BlogFiles(new(legacy)).All());

            var candidates = await Send("GET", Candidates);
            await Send("PUT", Candidates + "/" + note["id"], new { selected = true }, revision: Rev(candidates));
            var id = Guid.NewGuid();
            var image = Guid.NewGuid();
            var draft = await Send("POST",Drafts,NewDraft(id,note,second,third),201);
            var url = Drafts + "/" + id;
            var png = await DraftPng($"{url}/images/{image}",Rev(draft),Pixel());
            png!["alt"] = "합성 화면";
            var edit = draft["content"]!;
            edit["slug"] = "backup-test";
            edit["project"] = "개인 프로젝트";
            edit["summary"] = "개인 요약";
            edit["cover"] = image;
            edit["title"] = "원고";
            edit["body"] = $"확인\n![이미지](../assets/{id}/{image}.png)";
            edit["images"] = new JsonArray(png);
            draft = await Send("PUT",url,edit,revision:Rev(draft));
            var changes = edit.DeepClone();
            foreach (var field in new[]{"summary","project","slug"}) changes[field] = "";
            changes["cover"] = null;
            draft = await Send("PUT",url,changes,revision:Rev(draft));
            var preview = await Send("POST",url + "/preview",new {channel = "velog"},revision:Rev(draft));
            Assert.NotNull(preview["review_id"]);
            client.Dispose();
            await app.StopAsync(Token);
            await app.DisposeAsync();
            await InitializeAsync();
            await Login();
            var reopened = await Send("GET",url);
            Assert.True(JsonNode.DeepEquals(edit, reopened["content"]));
            Assert.Equal(3, reopened["source_states"]!.AsArray().Count);
            Assert.Single((await Send("GET", Candidates))["items"]!.AsArray());
            var confirm = new { channel = "velog", review_id = (string?)preview["review_id"],
                rights_checked = true, sensitive_checked = true };
            await Send("POST",url+"/review",confirm,409,Rev(draft));
            var current = await Send("POST",url+"/preview",new {channel = "velog"},revision:Rev(draft));
            Assert.Null(current["expected_url"]);
            await Send("POST",url+"/review",confirm with { review_id = (string?)current["review_id"] },revision:Rev(draft));
            var info = await Send("POST","backups",status:201);
            var backup = Guid.Parse(info["id"]!.ToString());
            Assert.Equal(3,(int)info["documents"]!);
            var restored = Path.Join(folder.FullName,"restored");
            Assert.Equal(0,await RestoreCli(backup,restored));
            var copy = new BlogFiles(new(restored));
            Assert.Single(copy.ReadCandidates().Ids);
            Assert.Equal(3,copy.Get(id).Draft.Content.Sources.Length);
            Assert.Equal("backup-test",copy.Get(id).Draft.Content.Slug);
            Assert.Equal(Rev(draft),copy.Get(id).Revision);
            Assert.Equal(Pixel(),copy.Image(id,image));
            var review = new DraftReview(TimeProvider.System);
            Assert.Throws<ArchiveError>(() => review.Complete(new(new(restored)),id,Rev(draft),
                new("velog",preview["review_id"]!.ToString(),true,true),"new"));
            Assert.NotNull(review.Preview(new(new(restored)),id,Rev(draft),"velog","new").ReviewId);
            Assert.Equal(1,await RestoreCli(backup,restored));
            Assert.Equal(Rev(draft),copy.Get(id).Revision);

            var snapshot = Path.Join(data.Backups,backup.ToString(),"blog");
            var bad = Path.Join(folder.FullName,"bad");
            var extra = Path.Join(snapshot,"unexpected.md");
            File.WriteAllText(extra,"x");
            Assert.Throws<ArchiveError>(() => Backups.Restore(data,backup,bad));
            File.Delete(extra);
            var imagePath = Path.Join(snapshot,"assets",id.ToString(),image+".png");
            File.Delete(imagePath);
            Assert.Throws<ArchiveError>(() => Backups.Restore(data,backup,bad));
            File.WriteAllBytes(imagePath,Pixel());
            File.AppendAllText(Path.Join(snapshot,"drafts",id+".md"),"tampered");
            Assert.Equal(1,await RestoreCli(backup,bad));
            Assert.False(Directory.Exists(bad));
            Assert.Equal(Rev(draft),new BlogFiles(data).Get(id).Revision);

            var before = Backups.Inspect(data);
            var stage = new ArchiveSettings(Directory.CreateDirectory(Path.Join(folder.FullName,"stage")).FullName);
            stage.Initialize();
            File.AppendAllText(Path.Join(data.Root,"blog","drafts",id+".md"),"change");
            var conflict = Assert.Throws<ArchiveError>(() => Backups.Copy(data,stage,before,Token));
            Assert.Equal("SNAPSHOT_CHANGED",conflict.Code);
            File.Delete(Path.Join(data.Root,"blog","assets",id.ToString(),image+".png"));
            Assert.Throws<ArchiveError>(() => Backups.Create(data,Token));
            Assert.Equal(2,Directory.GetDirectories(data.Backups).Length);
        }
        finally { folder.Delete(true); }
    }
}
