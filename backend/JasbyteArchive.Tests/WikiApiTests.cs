using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests
{
    [Fact]
    public async Task WikiManualAndInlineReferencesAreIndependentAcrossRestore()
    {
        await Login();
        var b = await Create("pool");
        var id = b["id"]!.ToString();
        var a = await Send("POST", "documents", new { title = "issue", body = Wiki(id), related_ids = new[] { id } }, 201);
        var source = "documents/" + a["id"];
        var target = "documents/" + id;
        var updated = await Send("PUT", target, Edit("renamed", [a["id"]!.ToString()]), revision:Version(b));
        var forward = await Send("GET", source);
        Assert.Equal("renamed", forward["connections"]!["outgoing"]![0]!["title"]!.ToString());
        Assert.Null(forward["connections"]!["backlinks"]!["items"]![0]!["first_ordinal"]);
        await Send("DELETE", target, revision:Version(updated));
        var deleted = (await Send("GET", source))["connections"]!["outgoing"]![0]!;
        Assert.Equal("unavailable", deleted["state"]!.ToString());
        Assert.Null(deleted["title"]);
        await Send("POST", $"trash/{id}/restore");
        var direct = await Send("PUT", source, Edit("issue", [id]), revision:Version(a));
        var back = (await Send("GET", target))["connections"]!["backlinks"]!;
        Assert.Equal(0, (int)Assert.Single(back["items"]!.AsArray())!["mention_count"]!);
        await Send("PUT", source, Edit("issue", []), revision:Version(direct));
        Assert.Equal(0, (int)(await Send("GET", target))["connections"]!["backlinks"]!["total"]!);
        Assert.Equal(1, (int)(await Send("GET", source))["connections"]!["backlinks"]!["total"]!);
    }

    [Fact]
    public async Task WikiPagesVerifyVisibilityAndVersionBeforeReturningContext()
    {
        await Send("GET", $"documents/{Guid.NewGuid()}/backlinks", status:403);
        await Login();
        var target = await Create("pool");
        var id = target["id"]!.ToString();
        var url = "documents/" + id;
        var page = url + "/backlinks";
        var revision = Version(target);
        var link = Wiki(id);
        var both = await Send("POST", "documents", new { title = "two", related_ids = new[] { id },
            body = $"문맥 {link} `private-code` {link}" }, 201);
        var source = "documents/" + both["id"];
        var first = (await Send("GET", url))["connections"]!["backlinks"]!;
        var item = Assert.Single(first["items"]!.AsArray())!;
        Assert.True((bool)item["manual"]!);
        Assert.Equal(2, (int)item["mention_count"]!);
        Assert.Equal(0, (int)item["first_ordinal"]!);
        Assert.Contains("문맥 풀링", item["excerpt"]!.ToString());
        Assert.DoesNotContain("private-code", item.ToString());
        var outgoing = Assert.Single((await Send("GET", source))["connections"]!["outgoing"]!.AsArray())!;
        Assert.Equal(2, outgoing["occurrences"]!.AsArray().Count);
        await Send("GET", page, status:422);
        foreach (var bad in new[] { "?page=0", "?page=2147483648", "?page=1&page=2", "?limit=2", "?x=1&page=1" })
            await Send("GET", page + bad, status:422, revision:revision);
        await Send("GET", page, status:409, revision:Version(both));

        var hidden = await Send("PUT", source, Edit("fixture-marker", [id], "archived"), revision:Version(both));
        for (var i = 0; i < 21; i++) await Create($"source {i} {link}");
        var current = await Send("GET", page, revision:revision);
        var last = await Send("GET", page + "?page=2", revision:revision);
        Assert.Equal(21, (int)current["total"]!);
        Assert.Equal(20, current["items"]!.AsArray().Count);
        Assert.Single(last["items"]!.AsArray());
        Assert.DoesNotContain(both["id"]!.ToString(), current.ToString() + last);
        Assert.DoesNotContain("fixture-marker", current.ToString() + last);
        await Send("DELETE", source, revision:Version(hidden));
        Assert.Equal(21, (int)(await Send("GET", page, revision:revision))["total"]!);
        File.AppendAllText(Path.Join(Notes, "source 0 풀링.md"), " external");
        var stale = (await Send("GET", url))["connections"]!;
        Assert.Equal("reindex_required", stale["state"]!.ToString());
        Assert.Null(stale["backlinks"]);
        await Send("GET", page, status:503, revision:revision);
    }
}
