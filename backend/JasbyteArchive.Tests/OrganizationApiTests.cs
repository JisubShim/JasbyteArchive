using System.Net.Http.Json;
using System.Text.Json.Nodes;
using JasbyteArchive.Api;
using JasbyteArchive.Api.Repositories;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests
{
    private const string Tree = "organization";
    private const string Folders = Tree + "/folders";
    private static string Version(JsonNode item) => item["revision"]!.ToString();
    private async Task<JsonNode> AddFolder(string name, string? parent = null) =>
        await Send("POST", Folders, new { name, parent_id = parent }, 201, Version(await Send("GET", Tree)));

    [Fact]
    public async Task TreeWritesRequirePermissionAndSerializeConcurrentChanges()
    {
        await Send("GET", Tree, status: 403);
        await Login();
        var before = Version(await Send("GET", Tree));
        var fields = new { name = "parent", parent_id = (string?)null };
        await Send("POST", Folders, fields, 422);
        await Send("POST", Folders, new { name = "a", parent_id = "", path = "x" }, 422, before);
        var csrf = client.DefaultRequestHeaders.GetValues("X-CSRF-Token").Single();
        client.DefaultRequestHeaders.Remove("X-CSRF-Token");
        await Send("POST", Folders, fields, 403, before);
        client.DefaultRequestHeaders.Add("X-CSRF-Token", csrf);
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", "https://example.org");
        await Send("POST", Folders, fields, 403, before);
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", Origin);
        Assert.Equal(before, Version(await Send("GET", Tree)));

        async Task<int> Add(string name)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Folders)
            {
                Content = JsonContent.Create(new { name, parent_id = (string?)null })
            };
            request.Headers.TryAddWithoutValidation("If-Match", $"\"{before}\"");
            using var response = await client.SendAsync(request, Token);
            return (int)response.StatusCode;
        }
        var results = await Task.WhenAll(Add("A"), Add("B"));
        Assert.Equal(new[] { 201, 409 }, results.Order().ToArray());
        var latest = await Send("GET", Tree);
        var folder = Assert.Single(latest["folders"]!.AsArray())!;
        await Send("DELETE", Folders + "/" + folder["id"], revision: Version(latest));
        Assert.Empty((await Send("GET", Tree))["folders"]!.AsArray());
    }

    [Fact]
    public async Task OrganizationFiltersBeforeCountingAndPaging()
    {
        await Login();
        var parent = (await AddFolder("Projects"))["id"]!.ToString();
        var child = (await AddFolder("Game", parent))["id"]!.ToString();
        var notes = new List<JsonNode>();
        for (var i = 0; i < 41; i++)
            notes.Add(await Create($"sample {i:D2}"));
        var rev = Version(await Send("GET", Tree));
        foreach (var item in notes.Take(22))
        {
            var url = Tree + "/documents/" + item["id"];
            var placed = await Send("PUT", url + "/placement",
                new { document_revision = Version(item), folder_id = child }, revision: rev);
            rev = Version(placed);
            if (item == notes[0])
                rev = Version(await Send("PUT", url + "/favorite",
                    new { document_revision = Version(item), favorite = true }, revision: rev));
        }
        var filter = $"folder={parent}&include_descendants=true&status=inbox&category=Inbox";
        Assert.Equal(0, (int)(await Send("GET", $"documents?folder={parent}"))["total"]!);
        Assert.Equal(19, (int)(await Send("GET", "documents?folder=none"))["total"]!);
        var page = await Send("GET", $"documents?{filter}&sort=title&page=2");
        Assert.Equal(22, (int)page["total"]!);
        Assert.Equal(2, page["items"]!.AsArray().Count);
        Assert.Equal(notes[20]["id"]!.ToString(), page["items"]![0]!["id"]!.ToString());
        var search = await Send("GET", $"search?q=sample&scope=title&{filter}&favorite=true");
        Assert.Equal(1, (int)search["total"]!);
        var hit = Assert.Single(search["items"]!.AsArray())!;
        Assert.Equal(Version(notes[0]), Version(hit));
        Assert.Equal(child, hit["organization"]!["folder_id"]!.ToString());
        await Send("GET", "documents?folder=none&include_descendants=true", status: 422);
        await Send("GET", "trash?favorite=true", status: 422);
    }

    [Fact]
    public async Task HiddenPlacementsSurviveRestoreAndDoNotAllowFolderDeletion()
    {
        await Login();
        var note = await Create("fixture-marker");
        var id = note["id"]!.ToString();
        var folder = await AddFolder("Project");
        var f = folder["id"]!.ToString();
        var url = Tree + "/documents/" + id;
        var fields = new { document_revision = Version(note), folder_id = f };
        var assigned = await Send("PUT", url + "/placement", fields, revision: Version(folder));
        var star = await Send("PUT", url + "/favorite",
            new { document_revision = Version(note), favorite = true }, revision: Version(assigned));
        var archived = await Send("PUT", "documents/" + id, Edit("item", [], "archived"), revision: Version(note));
        await Send("PUT", url + "/placement", fields, 404, Version(star));
        Assert.Equal(0, (int)(await Send("GET", "documents?favorite=true"))["total"]!);
        Assert.Equal(1, (int)(await Send("GET", "documents?favorite=true&status=archived"))["total"]!);
        await Send("DELETE", "documents/" + id, revision: Version(archived));
        await Send("DELETE", Folders + "/" + f, status: 409, revision: Version(star));
        await Send("POST", $"trash/{id}/restore");
        var restored = await Send("GET", "documents/" + id);
        Assert.True((bool)restored["organization"]!["favorite"]!);
        Assert.Equal(f, restored["organization"]!["folder_id"]!.ToString());
        var path = Path.Join(root.FullName, OrganizationRepository.Relative);
        File.WriteAllText(path, "{}");
        await Send("GET", Tree, status: 503);
        await Send("GET", "documents?favorite=true", status: 503);
        await Create("still searchable");
        Assert.Equal(1, (int)(await Send("GET", "search?q=searchable"))["total"]!);
        Assert.Equal("{}", File.ReadAllText(path));
    }
}
