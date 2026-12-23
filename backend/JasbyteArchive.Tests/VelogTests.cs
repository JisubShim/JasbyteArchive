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
    private async Task<JsonNode> Written(string body = "본문")
    {
        var note = await Create("private-source-marker");
        var id = Guid.NewGuid();
        var draft = await Send("POST", Drafts, NewDraft(id, note), 201);
        var content = draft["content"]!;
        content["title"] = "제목";
        content["body"] = body;
        return await Send("PUT", Drafts + "/" + id, content, revision:Rev(draft));
    }

    private static ExportInput Approve(JsonNode prepared) =>
        new(prepared["prepare_id"]!.ToString(), Guid.NewGuid(), true, true);

    private static JsonNode Payload(object value) =>
        System.Text.Json.JsonSerializer.SerializeToNode(value,DraftInput.Strict)!;

    private async Task<JsonNode> ExportDraft(JsonNode draft)
    {
        string url = Drafts + "/" + draft["id"];
        var prepared = await Send("POST", url + "/prepare", new {}, revision:Rev(draft));
        return await Send("POST", url + "/export", Payload(Approve(prepared)), revision:Rev(draft));
    }

    [Fact]
    public async Task ExportTracksOnlyApprovedOccurrencesWithBoundedLayout()
    {
        await Login();
        var draft = await Written();
        var url = Drafts + "/" + draft["id"];
        var image = Guid.NewGuid();
        var asset = await DraftPng($"{url}/images/{image}", Rev(draft), Pixel());
        asset!["alt"] = "그래프";
        var content = draft["content"]!;
        content["images"]!.AsArray().Add(asset);
        string Ref(string width) => $"![비공개](../assets/{draft["id"]}/{image}.png \"jasbyte-image-v1 center {width}\")";
        var example = "~~~\n[이미지 01 삽입 — 그래프]\n~~~\n";
        content["body"] = example + "📈 `예제` " + Ref("500px") + Ref("60%");
        draft = await Send("PUT", url, content, revision:Rev(draft));
        var post = (await ExportDraft(draft))["output"]!;
        Assert.Single(post["images"]!.AsArray());
        Assert.DoesNotContain("비공개", post.ToString());
        Assert.DoesNotContain("jasbyte-image", post.ToString());
        var body = post["body"]!.ToString();
        Assert.StartsWith(example, body);
        var positions = post["placements"]!.AsArray();
        Assert.Equal(2, positions.Count);
        foreach (var (index, width) in new[] {"500px","60%"}.Index())
        {
            var p = positions[index]!;
            Assert.Equal(1, p["number"]!.GetValue<int>());
            Assert.True(p["center"]!.GetValue<bool>());
            Assert.Equal(width, p["width"]!.ToString());
            Assert.Equal($"[이미지 01 삽입 · 가운데 · {width} — 그래프]",
                body[p["start"]!.GetValue<int>()..p["end"]!.GetValue<int>()]);
        }
        foreach (var width in new[] {"101%", "8193px", "0px", "1px\" onerror=\"x", "auto\" ../assets/"})
        {
            content["body"] = Ref(width);
            draft = await Send("PUT", url, content, revision:Rev(draft));
            var blocked = await Send("POST", url + "/prepare", new {}, revision:Rev(draft));
            Assert.Null(blocked["prepare_id"]);
            Assert.NotEmpty(blocked["issues"]!.AsArray());
        }
    }

    [Fact]
    public async Task OrderedImagesUseOneBoundGrantAndNoPrivateMetadata()
    {
        await Login();
        var draft = await Written();
        var id = Guid.Parse(draft["id"]!.ToString());
        var url = Drafts + "/" + id;
        var content = draft["content"]!;
        var images = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        for (int i = 0; i < images.Length; i++)
        {
            var asset = await DraftPng($"{url}/images/{images[i]}", Rev(draft), Pixel());
            asset!["alt"] = "설명" + i;
            content["images"]!.AsArray().Add(asset);
        }
        string Ref(int n) => $"![사진](../assets/{id}/{images[n]}.png)";
        string code = "`![a](example)`\n~~~\n![b](example)\n~~~";
        content["body"] = $"{Ref(2)} {Ref(0)} {Ref(2)}\n{code}";
        draft = await Send("PUT", url, content, revision:Rev(draft));
        var prepared = await Send("POST", url + "/prepare", new {}, revision:Rev(draft));
        var approval = Payload(Approve(prepared));
        var output = await Send("POST", url + "/export", approval, revision:Rev(draft));
        var post = output["output"]!;
        Assert.Equal("[이미지 01 삽입 — 설명2] [이미지 02 삽입 — 설명0] [이미지 01 삽입 — 설명2]\n" + code, post["body"]!.ToString());
        Assert.Equal(2, post["images"]!.AsArray().Count);
        Assert.DoesNotContain("private-source-marker", output.ToString());
        Assert.DoesNotContain(id.ToString(), post.ToString());
        var replay = await Send("POST", url + "/export", approval, revision:Rev(draft));
        Assert.Null(replay["output"]);
        await Send("POST", url + "/export", Payload(Approve(prepared)), 409, Rev(draft));
        var download = "/exports/" + output["export_id"] + "/images/";
        var png = await client.GetByteArrayAsync(url + download + "1", Token);
        ClipboardPng.Validate(png);
        Assert.Equal(ClipboardPng.PublicCopy(Pixel()), png);
        await Send("GET", url + download + "3", status:404);
        await Send("GET", Drafts + "/" + Guid.NewGuid() + download + "1", status:409);
        var time = new Clock();
        var service = new BlogService(new ArchiveSettings(root.FullName));
        var local = new VelogService(time);
        var key = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(
            local.Prepare(service,id,Rev(draft),"s"), DraftInput.Strict))!;
        Assert.Throws<ArchiveError>(() => local.Export(service,id,Rev(draft),"other",Approve(key),Token));
        time.Now = time.Now.AddMinutes(10);
        Assert.Throws<ArchiveError>(() => local.Export(service,id,Rev(draft),"s",Approve(key),Token));
        var files = new PublicationFiles(new ArchiveSettings(root.FullName));
        var history = Assert.Single(files.ReadAll());
        var hashes = Assert.Single(history.Value.Exports).ImageHashes;
        var approved = hashes[1];
        hashes[1] = new string('0', 64);
        var modified = files.Save(history.Value, history.Revision, Token);
        await Send("GET", url + download + "1", status:409);
        hashes[1] = approved;
        files.Save(history.Value, modified, Token);
        Assert.Equal(png, await client.GetByteArrayAsync(url + download + "1", Token));

        File.WriteAllBytes(Path.Join(root.FullName, "blog", "assets", id.ToString(), images[0] + ".png"), []);
        await Send("GET", url + download + "1", status:409);
    }
    [Fact]
    public async Task SelectedBaselineSurvivesLaterEditsAndConflictingConfirmations()
    {
        await Login();
        var draft = await Written("기준 A");
        var a = await ExportDraft(draft);
        var path = "blog/publications/" + a["publication_id"];
        var content = draft["content"]!;
        content["body"] = "이후 B";
        draft = await Send("PUT", Drafts + "/" + draft["id"], content, revision:Rev(draft));
        await ExportDraft(draft);
        var initial = await Send("GET", path);
        Assert.Equal("unpublished",initial["status"]!.ToString());
        var publish = new ConfirmPost("publish", Guid.NewGuid(), true, Guid.Parse(a["export_id"]!.ToString()),
            "https://VELOG.IO/%40writer/%EA%B8%80/?ref=1#section",true);
        var cmd = path + "/confirm";
        await Send("POST", cmd, Payload(publish), revision:Rev(initial));
        await Send("POST", cmd, Payload(publish), revision:Rev(initial));
        await Send("POST", cmd, Payload(publish with {RequestId=Guid.NewGuid()}), 409, Rev(initial));
        var latest = await Send("GET", path);
        Assert.True(latest["changed"]!.GetValue<bool>());
        Assert.Equal("https://velog.io/@writer/글",latest["url"]!.ToString());
        Assert.Single(latest["events"]!.AsArray());
        var update = publish with { RequestId=Guid.NewGuid(), Action="update", Same=false,
            Final=new("완성","실제 게시본",["태그"]) };
        await Send("POST", cmd, Payload(update), revision:Rev(latest));
        latest = await Send("GET", path);
        Assert.Equal("실제 게시본",latest["events"]![1]!["final"]!["body"]!.ToString());
        await Send("POST",cmd,Payload(new ConfirmPost("withdraw",Guid.NewGuid(),true)),revision:Rev(latest));
        Assert.Equal(3,(await Send("GET",path))["events"]!.AsArray().Count);
        Assert.Equal(Rev(draft),Rev(await Send("GET", Drafts + "/" + draft["id"])));
        var other = await ExportDraft(await Written());
        string another = "blog/publications/" + other["publication_id"];
        await Send("POST",another + "/confirm",Payload(publish with { RequestId=Guid.NewGuid(),
            Url="https://velog.io/@writer/글",ExportId=Guid.Parse(other["export_id"]!.ToString()) }),
            409, Rev(await Send("GET",another)));
    }

    [Fact]
    public void OnlyCanonicalVelogArticlesAreAccepted()
    {
        foreach (string path in new[] {"evil.example/@a/p","velog.io.evil/@a/p","velog.io/@a",
            "velog.io/write/p","velog.io/@a/%2e%2e","velog.io/@a/a%2fb","velog.io/@a/a%255cb",
            "user@velog.io/@a/p","velog.io:444/@a/p","velog.io/@a/p/q","velog.io/@a/%00","velog.io/@a/%ff"})
            Assert.Throws<ArchiveError>(() => VelogAddress.Normalize("https://" + path));
    }
}
