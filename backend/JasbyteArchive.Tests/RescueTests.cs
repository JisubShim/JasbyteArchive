using JasbyteArchive.Api;
using JasbyteArchive.Api.Repositories;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests
{
    [Fact]
    public async Task CorruptHistoryBlocksUncertainWritesButAllowsSeparateNoteRescue()
    {
        await Login();
        var image = Guid.NewGuid();
        var unused = Guid.NewGuid();
        await PutImage(image, Pixel(), 204);
        await PutImage(unused, Pixel(), 204);
        var note = await Create($"saved\n![alt](../jasbyte-images/{image}.png)");
        var deleted = await Create("trash");
        await Send("DELETE", "documents/" + deleted["id"], revision: Rev(deleted));
        var good = (await Send("POST", "backups", status: 201))["id"]!.ToString();
        var preview = await Send("POST", PreviewImport, Payload(Article));
        var source = new ArchiveSettings(root.FullName);
        var id = Guid.NewGuid();
        var folder = root.CreateSubdirectory("blog/publications");
        var broken = Path.Join(folder.FullName, $"{id}.json");
        const string content = "{\"fixture-marker\":";
        File.WriteAllText(broken, content);
        await Send("POST", PreviewImport, new {bad=true}, 422);
        var history = await Send("GET", "blog/publications", status: 503);
        Assert.Equal("PUBLICATION_CORRUPT", history["error"]!["code"]!.ToString());
        Assert.Contains(id.ToString(), history.ToString());
        Assert.DoesNotContain(root.FullName, history.ToString());
        await Send("POST", Import, Payload(Importing(Article, preview, "new")), 503, Rev(preview));
        var backup = await Send("POST", "backups", status: 503);
        Assert.Equal("PUBLICATION_CORRUPT", backup["error"]!["code"]!.ToString());
        Assert.Single(Directory.GetDirectories(source.Backups));
        await Send("GET", "documents/" + note["id"]);
        var output = Directory.CreateTempSubdirectory("jasbyte-rescue-");
        try
        {
            var restored = Path.Join(output.FullName, "old");
            Assert.Equal(0, await RestoreCli(Guid.Parse(good), restored));
            var path = Path.Join(output.FullName, "notes");
            int Rescue(string target) => RestoreCommand.Run(["rescue-notes", "--destination", target],
                source.Root, output.FullName);
            Assert.Equal(0, Rescue(path));
            var rescued = new ArchiveSettings(path);
            Assert.Equal(Backups.Inspect(source, notesOnly: true), Backups.Inspect(rescued, notesOnly: true));
            Assert.Equal(4, Directory.GetFiles(path, "*", SearchOption.AllDirectories).Length);
            Assert.False(Directory.Exists(Path.Join(path, "blog")));
            Assert.False(File.Exists(Path.Join(path, "manifest.json")));
            Assert.Equal(1, Rescue(path));
            Assert.Equal(1, Rescue(Path.Join(source.Root, "overlap")));
            var blocked = Path.Join(output.FullName, "blocked");
            File.Delete(Path.Join(source.Images, $"{image}.png"));
            Assert.Equal(1, Rescue(blocked));
            await PutImage(image, Pixel(), 204);
            File.WriteAllText(Path.Join(Notes, "invalid.md"), "broken");
            Assert.Equal(1, Rescue(blocked));
            Assert.False(Directory.Exists(blocked));
            Assert.Equal(content, File.ReadAllText(broken));
            Assert.Equal(4, Directory.GetFiles(path, "*", SearchOption.AllDirectories).Length);
        }
        finally { output.Delete(true); }
    }
}
