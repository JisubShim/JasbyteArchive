using JasbyteArchive.Api.Services;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests
{
    private static string Wiki(string id) => $"[풀링](#jasbyte-note-{id})";

    [Fact]
    public void WikiLinksRecognizeOnlyDirectInlineReferences()
    {
        var target = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-123456789abc");
        var link = Wiki(target.ToString());
        var sample = $"😀 {link}\r\n\r\n> {link}\n\n- {link}\n\n| 개념 |\n|---|\n| {link} |";
        var hits = NoteLinks.Read(sample);
        Assert.Equal(4, hits.Count);
        Assert.All(hits, m => Assert.Equal(target, m.Target));
        Assert.DoesNotContain("#jasbyte", NoteLinks.TitleSource(sample));
        foreach (var text in new[] { "!" + link, "\\" + link, "`" + link + "`", "    " + link,
            "~~~\n" + link + "\n~~~", "[[풀링]]", "<div>\n" + link + "\n</div>",
            "[풀링][ref]\n\n[ref]: #jasbyte-note-" + target, Wiki(Guid.Empty.ToString()),
            Wiki(target.ToString().ToUpperInvariant()), Wiki(target + "?q"), link.Replace(")", " \"title\")") })
            Assert.Empty(NoteLinks.Read(text));
    }

    [Fact]
    public async Task WikiCreationUsesLabelAndValidatesOnlyNewTargets()
    {
        await Login();
        var target = await Create("pool");
        var id = target["id"]!.ToString();
        var body = $"[제목 \\[예시\\]](#jasbyte-note-{id})";
        var attempt = Guid.NewGuid().ToString();
        client.DefaultRequestHeaders.Add("Idempotency-Key", attempt);
        var a = await Create(body);
        client.DefaultRequestHeaders.Remove("Idempotency-Key");
        Assert.Equal("제목 [예시]", a["title"]!.ToString());
        Assert.True(File.Exists(Path.Join(Notes, "제목 [예시].md")));
        var url = "documents/" + a["id"];
        object FieldsFor(string value) => new { title = "sample", body = value, category = "Inbox",
            type = "knowledge", tags = Array.Empty<string>(), related_ids = Array.Empty<string>(),
            status = "inbox", ai_policy = "local_only" };
        await Send("PUT", url, FieldsFor(Wiki(a["id"]!.ToString())), 422, Version(a));
        await Send("DELETE", "documents/" + id, revision: Version(target));
        await Send("POST", "documents", new { body }, 422);
        client.DefaultRequestHeaders.Add("Idempotency-Key", attempt);
        var replay = await Send("POST", "documents", new { body });
        Assert.Equal(Version(a), Version(replay));
        client.DefaultRequestHeaders.Remove("Idempotency-Key");
        await Send("PUT", url, FieldsFor(body + " 유지"), revision: Version(a));
        Assert.Single((await Send("GET", "documents"))["items"]!.AsArray());
    }
}
