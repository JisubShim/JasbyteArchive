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
        File.WriteAllBytes(Path.Join(root.FullName, "blog", "assets", id.ToString(), images[0] + ".png"), []);
        await Send("GET", url + download + "1", status:409);
    }
}
