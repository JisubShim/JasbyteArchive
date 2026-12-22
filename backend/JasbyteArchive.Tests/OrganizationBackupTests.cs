using System.Text.Json.Nodes;
using JasbyteArchive.Api;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests
{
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
