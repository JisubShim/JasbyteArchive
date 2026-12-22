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
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task VelogReviewExcludesLegacyFieldsRejectsLeaksAndConsumesOnce()
    {
        await Login();
        var note = await Create("private-source-marker");
        var peer = await Create("private-relation-marker");
        await Send("PUT", "organization/relations", new
        {
            source_id = note["id"]!.ToString(), target_id = peer["id"]!.ToString(),
            source_revision = Version(note), target_revision = Version(peer), kind = "derived_from", present = true
        }, revision:Version(await Send("GET", Tree)));
        var id = Guid.NewGuid();
        var url = Drafts + "/" + id;
        var draft = await Send("POST", Drafts, NewDraft(id, note), 201);
        var content = draft["content"]!;
        async Task<JsonNode> Preview(string channel = "velog") =>
            await Send("POST", url + "/preview", new { channel }, revision:Rev(draft));
        async Task Save() => draft = await Send("PUT", url, content, revision:Rev(draft));
        Assert.Null((await Preview())["review_id"]);
        await Send("POST", url + "/preview", new { channel = "velog", host = "invalid" }, 422, Rev(draft));
        await Send("POST", url + "/preview", new { channel = "velog" }, 422);

        content["title"] = "제목";
        content["body"] = "## 절\n[이동](#section-1)\n[참고](https://example.org/doc)\n~~~cs\nvar x = \"<script>\";\n~~~";
        content["summary"] = "Pages-only";
        await Save();
        await Send("POST",url+"/preview",new {channel="blog"},422,Rev(draft));
        Assert.NotNull((await Preview("velog"))["review_id"]);
        content["slug"] = "unity-object-pool";
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        for (int i = 0; i < ids.Length; i++)
        {
            var asset = await DraftPng($"{url}/images/{ids[i]}", Rev(draft), Pixel());
            asset!["alt"] = "alt-" + i;
            content["images"]!.AsArray().Add(asset);
        }
        content["cover"] = ids[1];
        var text = content["body"]!.ToString() + $"\n![이미지](../assets/{id}/{ids[0]}.png)";
        content["body"] = text;
        await Save();
        var velog = await Preview();
        var output = velog["public"]!;
        Assert.Equal("example.org", (string?)output["links"]![0]!["host"]);
        foreach (var marker in new[] { "private-source-marker","private-relation-marker",
            peer["id"]!.ToString(),"derived_from","alt-1","alt-2","Pages-only","../","session","revision","sources",
            note["id"]!.ToString(), id.ToString(), ids[0].ToString(), ids[1].ToString() })
            Assert.DoesNotContain(marker, output.ToString());
        Assert.Single(velog["public"]!["images"]!.AsArray());
        foreach (var key in new[]{"summary","project","slug","cover"}) Assert.Null(velog["public"]![key]);
        Assert.Null(velog["expected_url"]);

        foreach (var line in new[] { "![위험](https://example.org/a.png)", "<iframe src=x>", "[링크](javascript:alert(1))",
            "[링크](https://name:pass@example.org/)", "[절](#section-9)", "[불가](http://example.org/)",
            "~~~\napi_key = example-value\n~~~", "~~~\nC:\\private\\test\n~~~", "[[노트]]",
            "출처 메모 · `#jasbyte-note-private`", "출처 메모 · `../vault/notes/sample.md`",
            Wiki(note["id"]!.ToString()), "#jasbyte-note-internal", "`%23jasbyte-note-private`",
            "[링크](file:///tmp/a)", "![x](unknown.png)", note["id"]!.ToString() })
        {
            content["body"] = "fixture-marker\n" + line;
            await Save();
            var blocked = await Preview();
            Assert.NotEmpty(blocked["issues"]!.AsArray());
            Assert.Null(blocked["public"]);
            Assert.Null(blocked["review_id"]);
            Assert.DoesNotContain("fixture-marker", blocked.ToString());
        }
        content["body"] = text;
        await Save();
        object Confirm(JsonNode preview, string channel = "velog") =>
            new {channel, review_id = (string?)preview["review_id"], rights_checked = true, sensitive_checked = true};
        var confirmPath = url + "/review";
        await Send("POST", confirmPath, Confirm(await Preview(),"blog"), 422, Rev(draft));
        var before = await Preview();
        content["title"] = "바뀐 글";
        await Save();
        await Send("POST", confirmPath, Confirm(before), 409, Rev(draft));
        var missingConsent = await Preview();
        await Send("POST", confirmPath, new { channel = "velog", review_id = (string?)missingConsent["review_id"],
            rights_checked = false, sensitive_checked = true }, 422, Rev(draft));
        var confirmation = Confirm(await Preview());
        using var a = new HttpRequestMessage(HttpMethod.Post, confirmPath) { Content = JsonContent.Create(confirmation) };
        using var b = new HttpRequestMessage(HttpMethod.Post, confirmPath) { Content = JsonContent.Create(confirmation) };
        foreach (var r in new[] {a,b}) r.Headers.TryAddWithoutValidation("If-Match", $"\"{Rev(draft)}\"");
        var responses = await Task.WhenAll(client.SendAsync(a,Token), client.SendAsync(b,Token));
        Assert.Equal(new[]{200,409},responses.Select(r => (int)r.StatusCode).Order().ToArray());
        foreach (var r in responses) r.Dispose();
        await Send("POST", confirmPath, confirmation, 409, Rev(draft));

        var clock = new Clock();
        var local = new DraftReview(clock);
        var data = new ArchiveSettings(root.FullName);
        string Issue() => local.Preview(new(data),id,Rev(draft),"velog","first").ReviewId!;
        void Reject(string key, string session = "first")
        {
            var error = Assert.Throws<ArchiveError>(() => local.Complete(new(data),id,Rev(draft),
                new("velog",key,true,true),session));
            Assert.Equal(409,error.Status);
        }
        Reject(Issue(),"second");
        var ended = Issue();
        local.EndSession("first");
        Reject(ended);
        var expired = Issue();
        clock.Now = clock.Now.AddMinutes(10);
        Reject(expired);
        var changed = Issue();
        var source = Path.Join(Notes, "private-source-marker.md");
        var original = File.ReadAllBytes(source);
        File.AppendAllText(source,"변경");
        Reject(changed);
        File.WriteAllBytes(source,original);
        var swapped = Issue();
        File.WriteAllBytes(Path.Join(data.Root,"blog","assets",id.ToString(),ids[0]+".png"),
            Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII="));
        Reject(swapped);
    }
}
