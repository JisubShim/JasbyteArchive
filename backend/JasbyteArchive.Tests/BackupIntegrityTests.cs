using JasbyteArchive.Api;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests
{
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
