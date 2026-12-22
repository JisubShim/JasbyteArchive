using System.Text.Json.Nodes;
using JasbyteArchive.Api;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests
{
    [Fact]
    public async Task RelationsRequireMatchingManifestAndSurviveRestore()
    {
        await Login();
        var a = Guid.Parse((await Create("source"))["id"]!.ToString());
        var b = Guid.Parse((await Create("target"))["id"]!.ToString());
        var data = new ArchiveSettings(root.FullName);
        var repo = new OrganizationRepository(data);
        var v1 = repo.Change(repo.Load().Revision, o => o.Star(a, true), Token);
        var edge = new Relation(a, "verifies", b);
        var file = repo.Change(v1.Revision, o => o.SetRelation(edge, true), Token);
        Assert.Contains(a, file.State.Favorites);
        Assert.Throws<ArchiveError>(() => repo.Change(v1.Revision, o => o.Star(b, true), Token));
        Assert.Equal(file.Bytes, repo.Load().Bytes);
        var copy = await Send("POST", "backups", status: 201);
        var id = Guid.Parse(copy["id"]!.ToString());
        var path = Path.Join(data.Backups, id.ToString(), "manifest.json");
        var manifest = JsonNode.Parse(File.ReadAllBytes(path))!;
        Assert.Equal(3, manifest["format_version"]!.GetValue<int>());
        Assert.Equal(2, manifest["organization_schema"]!.GetValue<int>());
        var output = Directory.CreateTempSubdirectory("relations-restore-");
        try
        {
            var target = Path.Join(output.FullName, "restored");
            Backups.Restore(data, id, target);
            Assert.Equal(file.Bytes, new OrganizationRepository(new(target)).Load().Bytes);
            manifest["format_version"] = 2;
            manifest["organization_schema"] = 1;
            File.WriteAllText(path, manifest.ToJsonString());
            var invalid = Path.Join(output.FullName, "invalid");
            Assert.Throws<ArchiveError>(() => Backups.Restore(data, id, invalid));
            Assert.False(Directory.Exists(invalid));
            Assert.Equal(file.Bytes, repo.Load().Bytes);
        }
        finally { output.Delete(true); }
    }

    [Fact]
    public async Task OldAndNewSnapshotsNeverBorrowOrganizationFromLiveData()
    {
        await Login();
        var note = Guid.Parse((await Create("saved"))["id"]!.ToString());
        var source = new ArchiveSettings(root.FullName);
        var empty = await Send("POST", "backups", status: 201);
        Assert.False((bool)empty["organization_present"]!);
        var id = Guid.Parse(empty["id"]!.ToString());
        var output = Directory.CreateTempSubdirectory("jasbyte-org-restore-");
        try
        {
            var repo = new OrganizationRepository(source);
            var folder = Guid.NewGuid();
            var file = repo.Change(repo.Load().Revision, o =>
                o.SaveFolder(folder, "프로젝트", null, true).Place(note, folder).Star(note, true), Token);
            var target = Path.Join(output.FullName, "empty");
            Backups.Restore(source, id, target);
            Assert.False(Directory.Exists(Path.Join(target, "organization")));
            var path = Path.Join(source.Backups, id.ToString(), "manifest.json");
            var manifest = JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
            foreach (var key in new[] { "format_version", "organization_present", "organization_schema" })
                Assert.True(manifest.Remove(key));
            File.WriteAllText(path, manifest.ToJsonString());
            target = Path.Join(output.FullName, "legacy");
            Backups.Restore(source, id, target);
            Assert.False(Directory.Exists(Path.Join(target, "organization")));

            var result = await Send("POST", "backups", status: 201);
            Assert.True((bool)result["organization_present"]!);
            var organized = Guid.Parse(result["id"]!.ToString());
            target = Path.Join(output.FullName, "complete");
            Backups.Restore(source, organized, target);
            Assert.Equal(file.Bytes, new OrganizationRepository(new(target)).Load().Bytes);

            var invalid = Path.Join(output.FullName, "bad");
            var snapshot = Path.Join(source.Backups, organized.ToString());
            var data = Path.Join(snapshot, OrganizationRepository.Relative);
            var header = Path.Join(snapshot, "manifest.json");
            var original = File.ReadAllText(header);
            void Reject()
            {
                Assert.Throws<ArchiveError>(() => Backups.Restore(source, organized, invalid));
                Assert.False(Directory.Exists(invalid));
            }
            var wrong = JsonNode.Parse(original)!;
            wrong["organization_present"] = false;
            File.WriteAllText(header, wrong.ToJsonString());
            Reject();
            File.WriteAllText(header, original);
            var extra = Path.Join(snapshot, "organization", "unknown");
            File.WriteAllText(extra, "");
            Reject();
            File.Delete(extra);
            File.WriteAllBytes(data, [..file.Bytes, 32]);
            Reject();
            File.WriteAllText(data, "{}");
            var forged = JsonNode.Parse(original)!;
            var entry = forged["files"]!.AsArray().Single(f => f!["path"]!.ToString() == OrganizationRepository.Relative)!;
            entry["sha256"] = Frontmatter.Revision(File.ReadAllBytes(data));
            File.WriteAllText(header, forged.ToJsonString());
            Reject();
            File.WriteAllText(header, original);
            File.Delete(data);
            Reject();
            Assert.Equal(file.Bytes, repo.Load().Bytes);

            File.WriteAllText(Path.Join(source.Root, OrganizationRepository.Relative), "{}");
            Assert.Throws<ArchiveError>(() => Backups.Create(source, Token));
            var notes = Path.Join(output.FullName, "notes");
            Backups.RescueNotes(source, notes);
            Assert.False(Directory.Exists(Path.Join(notes, "organization")));
            Assert.Single(Directory.GetFiles(new ArchiveSettings(notes).Notes));
        }
        finally { output.Delete(true); }
    }
}
