using System.Text.Json.Nodes;
using JasbyteArchive.Api;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests
{
    [Fact]
    public async Task RestoreUsesOnlySelectedSourceAndDoesNotCreateMissingDefault()
    {
        await Login();
        await Create("custom");
        var custom = (await Send("POST", "backups", status: 201))["id"]!.ToString();
        var profile = Directory.CreateTempSubdirectory("jasbyte-profile-");
        try
        {
            string target = Path.Join(profile.FullName, "recovered");
            int Restore(string? configured, string id) => RestoreCommand.Run(
                ["restore", "--snapshot", id, "--destination", target], configured, profile.FullName);
            var documents = profile.CreateSubdirectory("Documents");
            Assert.Equal(1, Restore(null, custom));
            Assert.Empty(documents.EnumerateFileSystemInfos());
            var source = new ArchiveSettings(ArchiveSettings.DataPath(null, profile.FullName, createDefault: true));
            source.Initialize();
            var backup = Backups.Create(source, Token);
            var other = System.Text.Json.JsonSerializer.SerializeToNode(backup)!["Id"]!.ToString();
            Assert.Equal(1, Restore(null, custom));
            Assert.Equal(1, Restore("", other));
            Assert.Equal(1, Restore(Path.Join(profile.FullName, "missing"), other));
            Assert.Equal(1, Restore(root.FullName, other));
            Assert.Equal(0, Restore(null, other));
            Assert.Empty(new SqliteIndex(new ArchiveSettings(target)).List());
            target = Path.Join(profile.FullName, "custom-copy");
            Assert.Equal(0, Restore(root.FullName, custom));
            Assert.Single(new SqliteIndex(new ArchiveSettings(target)).List());
            Assert.Equal(1, Restore(null, other));
            Assert.Single(new SqliteIndex(new ArchiveSettings(target)).List());
            target = Path.Join(root.FullName, "overlap");
            Assert.Equal(1, Restore(root.FullName, custom));
            Assert.False(Directory.Exists(target));
        }
        finally { profile.Delete(true); }
    }

    [Fact]
    public async Task IndexFailureCannotPublishStagedRestore()
    {
        await Login();
        await Create("keep");
        var id = (await Send("POST", "backups", status: 201))["id"]!.ToString();
        var snapshot = new ArchiveSettings(Path.Join(root.FullName, "backups", id));
        var bytes = File.ReadAllBytes(Path.Join(snapshot.Root, "manifest.json"));
        var files = Backups.Inspect(snapshot, snapshot: true);
        var manifest = new Snapshot(Guid.Parse(id), DateTimeOffset.UtcNow, 1, 0, false, files);
        var parent = Directory.CreateTempSubdirectory("jasbyte-stage-");
        try
        {
            var stage = new ArchiveSettings(parent.CreateSubdirectory("partial").FullName);
            stage.Initialize();
            Backups.Copy(snapshot, stage, files, Token);
            Directory.CreateDirectory(Path.Join(stage.Index, "archive.sqlite3"));
            var target = Path.Join(parent.FullName, "final");
            Assert.Throws<ArchiveError>(() => Backups.FinishRestore(snapshot, bytes, manifest, stage, target));
            Assert.False(Directory.Exists(target));
            Assert.Equal(files, Backups.Inspect(snapshot, snapshot: true));
        }
        finally { parent.Delete(true); }
    }

    [Fact]
    public async Task LegacyCleanFlagDoesNotOverrideBrokenReferences()
    {
        await Login();
        await Create($"missing\n![alt](../jasbyte-images/{Guid.NewGuid()}.png)");
        var backup = await Send("POST", "backups", status: 201);
        var id = Guid.Parse(backup["id"]!.ToString());
        var source = new ArchiveSettings(root.FullName);
        var manifest = Path.Join(source.Backups, id.ToString(), "manifest.json");
        var legacy = JsonNode.Parse(File.ReadAllText(manifest))!;
        legacy["needs_review"] = false;
        File.WriteAllText(manifest, legacy.ToJsonString());
        var output = Directory.CreateTempSubdirectory("jasbyte-legacy-");
        try
        {
            var path = Path.Join(output.FullName, "copy");
            Assert.Throws<ArchiveError>(() => Backups.Restore(source, id, path));
            Assert.Empty(output.EnumerateFileSystemInfos());
        }
        finally { output.Delete(true); }
    }
}
