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
        client.DefaultRequestHeaders.Remove("X-CSRF-Token");
        await Send("POST", Drafts, input, 403);
        await Send("PUT", select, yes, 403, Rev(empty));
    }
}
