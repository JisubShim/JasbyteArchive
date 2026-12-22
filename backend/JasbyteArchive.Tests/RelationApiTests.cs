using System.Text.Json.Nodes;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests
{
    [Fact]
    public async Task RelationChangesUseThreeVersionsAndPreserveOrdinaryReferences()
    {
        const string write = "organization/relations";
        await Send("PUT", write, status:403);
        await Login();
        var a = await Create("alpha");
        var b = await Create("hidden-target");
        var first = a["id"]!.ToString();
        var second = b["id"]!.ToString();
        var path = $"organization/documents/{first}/relations";
        var reverse = $"organization/documents/{second}/relations";
        var original = Version(await Send("GET", path));
        object Edge(string kind, bool flip = false, bool present = true) => new
        {
            source_id = flip ? second : first, target_id = flip ? first : second, kind, present,
            source_revision = Version(flip ? b : a), target_revision = Version(flip ? a : b)
        };
        await Send("PUT", write, Edge("unknown"), 422, original);
        await Send("PUT", write, Edge("solves"), 422);
        await Send("GET", path + "?peer_id=" + first, status:422);
        var revision = original;
        foreach (var kind in new[] { "applies","solves","compares","depends_on","verifies","derived_from" })
            revision = Version(await Send("PUT", write, Edge(kind), revision:revision));
        await Send("PUT", write, Edge("solves"), 409, original);
        Assert.Equal(revision, Version(await Send("PUT", write, Edge("compares", true), revision:revision)));
        var inbound = Assert.Single((await Send("GET", reverse))["items"]!.AsArray())!;
        Assert.Equal(6, inbound["meanings"]!.AsArray().Count);
        Assert.Equal("in", inbound["meanings"]![0]!["direction"]!.ToString());
        Assert.Equal("both", inbound["meanings"]![2]!["direction"]!.ToString());
        revision = Version(await Send("PUT", write, Edge("solves", true), revision:revision));
        revision = Version(await Send("PUT", write, Edge("applies", present:false), revision:revision));
        var detail = await Send("GET", "documents/" + first);
        Assert.Equal(Version(a), Version(detail));
        Assert.Empty(detail["connections"]!["outgoing"]!.AsArray());
        Assert.Equal(6, detail["relations"]!["items"]![0]!["meanings"]!.AsArray().Count);

        var fresh = await Send("PUT", "documents/" + second, Edit("renamed", []), revision:Version(b));
        await Send("PUT", write, Edge("solves", present:false), 409, revision);
        await Send("DELETE", "documents/" + second, revision:Version(fresh));
        var hidden = await Send("GET", path);
        Assert.Equal(0, (int)hidden["total"]!);
        Assert.DoesNotContain(second, hidden.ToString());
        await Send("GET", path + "?peer_id=" + second, status:404);
        await Send("POST", "trash/" + second + "/restore");
        Assert.Equal("renamed", (await Send("GET", path))["items"]![0]!["title"]!.ToString());
    }

    [Fact]
    public async Task RelationVisibilityPrecedesGroupingAndPaging()
    {
        await Login();
        var a = await Create("concept");
        var path = $"organization/documents/{a["id"]}/relations";
        var revision = Version(await Send("GET", path));
        for (var i = 0; i < 23; i++)
        {
            var b = await Create($"example {i:D2}");
            foreach (var kind in new[] { "verifies", "compares" })
            {
                var result = await Send("PUT", "organization/relations", new
                {
                    source_id = b["id"]!.ToString(), target_id = a["id"]!.ToString(), present = true,
                    source_revision = Version(b), target_revision = Version(a), kind
                }, revision:revision);
                revision = Version(result);
            }
            if (i < 2) await Send("PUT", "documents/" + b["id"], Edit($"hidden {i}", [], "archived"), revision:Version(b));
        }
        var first = await Send("GET", path);
        Assert.Equal(21, (int)first["total"]!);
        Assert.Equal(20, first["items"]!.AsArray().Count);
        var last = await Send("GET", path + "?page=2");
        Assert.Single(last["items"]!.AsArray());
        Assert.DoesNotContain("hidden", first.ToString() + last);
    }

    [Fact]
    public async Task RecentIsOrderedBoundedAndHidesUnavailableEntries()
    {
        await Login();
        var instance = (await Send("GET","session"))["instance_id"]!.ToString();
        var a = await Create("alpha");
        var b = await Create("beta");
        var c = await Create("gamma");
        string[] ids = [c["id"]!.ToString(), a["id"]!.ToString(), b["id"]!.ToString()];
        const string url = "navigation/recent";
        await Send("POST",url,new {instance_id=Guid.NewGuid(), ids},409);
        await Send("POST",url,new {instance_id=instance, ids=ids.Concat(ids)},422);
        await Send("POST",url,new {instance_id=instance, ids=Enumerable.Range(0,11).Select(_ => Guid.NewGuid())},422);
        var request = new {instance_id=instance, ids};
        var items = (await Send("POST",url,request))["items"]!.AsArray();
        Assert.Equal(ids, items.Select(i => i!["id"]!.ToString()).ToArray());
        await Send("PUT","documents/"+ids[1],Edit("hidden", [], "archived"),revision:Version(a));
        await Send("DELETE","documents/"+ids[0],revision:Version(c));
        var visible = Assert.Single((await Send("POST",url,request))["items"]!.AsArray())!;
        Assert.Equal("beta", visible["title"]!.ToString());
        Assert.Null(visible["body"]);
        Assert.Null(visible["excerpt"]);
    }

    [Fact]
    public async Task TitleCandidatesRequireTheCurrentInstanceAndOmitContent()
    {
        await Login();
        var instance = (await Send("GET","session"))["instance_id"]!.ToString();
        await Create("visible");
        const string path = "navigation/titles";
        await Send("POST", path, new { instance_id = Guid.NewGuid(), q = "visible", page = 1 }, 409);
        await Send("POST", path, new { instance_id = instance, q = "visible", page = 0 }, 422);
        var page = await Send("POST", path, new { instance_id = instance, q = "VISIBLE", page = 1 });
        var item = Assert.Single(page["items"]!.AsArray())!;
        Assert.Null(item["excerpt"]);
        Assert.Null(item["body"]);
        Assert.Equal("visible", item["title"]!.ToString());
    }
}
