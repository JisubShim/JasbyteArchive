using System.Text.Json.Nodes;
using JasbyteArchive.Api;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests
{
    [Theory]
    [InlineData("10. sample\n\n    ")]
    [InlineData("- one\n  - two\n\n    ")]
    public async Task MissingListImageBlocksRestoreAndRescueUntilReplaced(string list)
    {
        await Login();
        var imageId = Guid.NewGuid();
        var url = $"../jasbyte-images/{imageId}.png";
        var image = $"![alt]({url})";
        var live = await Create($"{list}{image} {image}");
        var trash = await Create($"{list}![alt][ref]\n\n[ref]: {url}");
        await Send("DELETE", "documents/" + trash["id"], revision: Rev(trash));

        var source = new ArchiveSettings(root.FullName);
        var before = Backups.Inspect(source);
        var backup = await Send("POST", "backups", status: 201);
        Assert.True((bool)backup["needs_review"]!);
        Assert.Equal(1, (int)backup["review_counts"]!["missing_images"]!);
        var missing = Assert.Single((await Send("GET", "index/status"))["missing_images"]!.AsArray())!;
        Assert.Equal(imageId.ToString(), missing["image_id"]!.ToString());
        var sources = missing["sources"]!.AsArray();
        Assert.Equal(2, sources.Count);
        Assert.Contains(sources, s => s!["note_id"]!.ToString() == live["id"]!.ToString() && !(bool)s["in_trash"]!);
        Assert.Contains(sources, s => s!["note_id"]!.ToString() == trash["id"]!.ToString() && (bool)s["in_trash"]!);

        var output = Directory.CreateTempSubdirectory("jasbyte-list-");
        try
        {
            var destination = Path.Join(output.FullName, "new");
            var id = Guid.Parse(backup["id"]!.ToString());
            Assert.Throws<ArchiveError>(() => Backups.Restore(source, id, destination));
            var error = Assert.Throws<ArchiveError>(() => Backups.RescueNotes(source, destination));
            Assert.Equal("NOTES_INCOMPLETE", error.Code);

            // Older copies can have matching hashes but an incorrect clean flag.
            var manifest = Path.Join(source.Backups, id.ToString(), "manifest.json");
            var legacy = JsonNode.Parse(File.ReadAllText(manifest))!;
            legacy["needs_review"] = false;
            File.WriteAllText(manifest, legacy.ToJsonString());
            Assert.Throws<ArchiveError>(() => Backups.Restore(source, id, destination));
            Assert.Empty(output.EnumerateFileSystemInfos());
            Assert.Equal(before, Backups.Inspect(source));

            await PutImage(imageId, Pixel(), 204);
            var clean = await Send("POST", "backups", status: 201);
            Assert.False((bool)clean["needs_review"]!);
            Backups.Restore(source, Guid.Parse(clean["id"]!.ToString()), destination);
            var restored = new ArchiveSettings(destination);
            Assert.Equal(Backups.Inspect(source), Backups.Inspect(restored));
            Assert.Equal(Pixel(), new ImageRepository(restored).Get(imageId));
        }
        finally { output.Delete(true); }
    }

    [Fact]
    public async Task UnreadableMarkdownCannotPassTheImageCheck()
    {
        await Login();
        var nesting = new string('>', 1024);
        await Create($"deep\n\n{nesting} ![example](../jasbyte-images/{Guid.NewGuid()}.png)");
        var error = await Send("POST", "backups", status: 503);
        Assert.Equal("IMAGE_CHECK_FAILED", error["error"]!["code"]!.ToString());
        Assert.Single(Directory.GetFiles(Notes));
    }

    [Fact]
    public async Task IndentedAndFencedListCodeDoesNotRequireImageFiles()
    {
        await Login();
        var sample = $"![example](../jasbyte-images/{Guid.NewGuid()}.png)";
        await Create($"example\n\n    {sample}\n\n10. item\n\n        {sample}\n\n    ~~~md\n    {sample}\n    ~~~");
        var backup = await Send("POST", "backups", status: 201);
        Assert.False((bool)backup["needs_review"]!);
    }

    [Fact]
    public async Task BackupChecksCurrentReferencesAndMissingNotesWithoutManualRebuild()
    {
        await Login();
        var id = Guid.NewGuid();
        var unused = Guid.NewGuid();
        await PutImage(id, Pixel(), 204);
        await PutImage(unused, Pixel(), 204);
        var image = $"![alt](../jasbyte-images/{id}.png)";
        var example = $"![example](../jasbyte-images/{Guid.NewGuid()}.png)";
        await Create($"body\n{image} {image}\n`{example}`\n```md\n{example}\n```\n" +
            $"![remote](https://example.org/remote.png)\n\\{example}");
        var trash = await Create($"trash\n![alt][ref]\n\n[ref]: ../jasbyte-images/{id}.png");
        await Send("DELETE", "documents/" + trash["id"], revision: trash["revision"]!.ToString());
        await Create("away");
        var data = new ArchiveSettings(root.FullName);
        var png = Path.Join(data.Images, id + ".png");
        var note = Path.Join(Notes, "away.md");
        File.Move(note, note + ".off");
        File.Delete(png);
        var backup = await Send("POST", "backups", status: 201);
        Assert.True((bool)backup["needs_review"]!);
        Assert.Equal(1, (int)backup["review_counts"]!["missing_notes"]!);
        Assert.Equal(1, (int)backup["review_counts"]!["missing_images"]!);
        var issues = (await Send("GET", "index/status"))["missing_images"]!.AsArray();
        var missing = Assert.Single(issues)!;
        Assert.Equal(id.ToString(), missing["image_id"]!.ToString());
        Assert.Equal(2, missing["sources"]!.AsArray().Count);
        Assert.Contains(missing["sources"]!.AsArray(), s => (bool)s!["in_trash"]!);
        var snapshot = Guid.Parse(backup["id"]!.ToString());
        var output = Directory.CreateTempSubdirectory("jasbyte-output-");
        try
        {
            Assert.Throws<ArchiveError>(() => Backups.Restore(data, snapshot, Path.Join(output.FullName, "new")));
            Assert.Empty(output.EnumerateFileSystemInfos());
        }
        finally { output.Delete(true); }
        File.Move(note + ".off", note);
        await PutImage(id, Pixel(), 204);
        var clean = await Send("POST", "backups", status: 201);
        Assert.False((bool)clean["needs_review"]!);
        Assert.Empty((await Send("GET", "index/status"))["missing_images"]!.AsArray());
        var saved = new ArchiveSettings(Path.Join(data.Backups, clean["id"]!.ToString()));
        Assert.Equal(Pixel(), new ImageRepository(saved).Get(unused));
    }
}
