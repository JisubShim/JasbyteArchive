using JasbyteArchive.Api.Services;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests
{
    [Fact]
    public async Task ReimportKeepsTagsUntilExplicitlyReplacedOrCleared()
    {
        await Login();
        var tagged = Article with { Tags = ["개발","도구"] };
        var preview = await Send("POST",PreviewImport,Payload(tagged));
        await Send("POST",Import,Payload(Importing(tagged,preview,"new")),revision:Rev(preview));
        var path = Assert.Single(Directory.GetFiles(Notes));
        var original = File.ReadAllBytes(path);
        preview = await Send("POST",PreviewImport,Payload(Article));
        Assert.Equal("도구",preview["post"]!["tags"]![1]!.ToString());
        var unchanged = await Send("POST",Import,Payload(Importing(Article,preview,"refresh")),revision:Rev(preview));
        Assert.True(unchanged["unchanged"]!.GetValue<bool>());
        var again = await Send("POST",PreviewImport,Payload(Article));
        Assert.Equal(Rev(preview),Rev(again));
        var replacement = Article with { Tags = ["교체"] };
        await Send("POST",Import,Payload(Importing(replacement,again,"refresh")),409,Rev(again));
        foreach (var post in new[] {replacement, Article with { Tags = [] }})
        {
            preview = await Send("POST",PreviewImport,Payload(post));
            await Send("POST",Import,Payload(Importing(post,preview,"refresh")),revision:Rev(preview));
            var next = await Send("POST",PreviewImport,Payload(Article));
            Assert.Equal(post.Tags!,next["post"]!["tags"]!.AsArray().Select(t => t!.ToString()).ToArray());
        }
        await Send("POST",PreviewImport,Payload(Article with { Tags = [" "] }),422);
        Assert.Equal(original,File.ReadAllBytes(path));
    }

    [Fact]
    public async Task PublicPathsAreNotLocalReferencesAndCannotHideAdjacentLocalLinks()
    {
        await Login();
        const string safe = "![사진](https://example.org/assets/photo.png) [링크](https://example.org/notes/api/v1/page)";
        await Send("POST",PreviewImport,Payload(Article with { Body = safe }));
        foreach (var link in new[] { "assets/image.png", "/notes/view", "%2Fapi%2Fv1%2Fdocuments",
            "../jasbyte-images/test.png", "file:///sample", "http://127.0.0.1:8000/",
            "https://localhost/assets/a", "https://[::1]/", "https://192.168.2.1/doc", "obsidian:open" })
            await Send("POST",PreviewImport,Payload(Article with { Body = safe + "[내부](" + link + ")" }),422);
    }
}
