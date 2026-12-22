using System.Text.Json;
using JasbyteArchive.Api;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using JasbyteArchive.Api.Services;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests
{
    [Fact]
    public async Task DeveloperCaptureSurvivesExternalEditReindexAndRestore()
    {
        await Login();
        var image = Guid.NewGuid();
        await PutImage(image, Pixel(), 204);
        var concept = (await Create("pool"))["id"]!.ToString();
        var body = $"재발사\n\n## 시도와 결과\n\nOnHit 실패 {Wiki(concept)}\n\n![증상](../jasbyte-images/{image}.png)";
        var result = await Send("POST", "documents", new { title = "issue", type = "troubleshooting", body }, 201);
        var id = Guid.Parse(result["id"]!.ToString());
        await Send("POST", "documents", new { title = "tradeoff", type = "decision", body = "OnHit" }, 201);
        var data = new ArchiveSettings(root.FullName);
        var repo = new OrganizationRepository(data);
        var folder = Guid.NewGuid();
        repo.Change(repo.Load().Revision, o => o.SaveFolder(folder, "sample", null, true).Star(id, true).Place(id, folder), Token);
        var edge = new Relation(id, "applies", Guid.Parse(concept));
        repo.Change(repo.Load().Revision, o => o.SetRelation(edge, true), Token);
        var file = Path.Join(Notes, "issue.md");
        File.AppendAllText(file, "\n\n출처 메모 · `실험 03`");
        await Send("POST", "index/rebuild");
        var before = new ArchiveService(data).Detail(id);
        Assert.Contains("실험 03", before.Body);
        var snapshot = await Send("POST", "backups", status:201);
        Assert.False((bool)snapshot["needs_review"]!);
        var output = Directory.CreateTempSubdirectory("capture-restore-");
        try
        {
            var destination = Path.Join(output.FullName, "restored");
            Backups.Restore(data, Guid.Parse(snapshot["id"]!.ToString()), destination);
            var restored = new ArchiveSettings(destination);
            var service = new ArchiveService(restored);
            var note = service.Detail(id);
            Assert.Equal(before.Body, note.Body);
            Assert.Equal(before.Revision, note.Revision);
            Assert.Equal("troubleshooting", note.Type);
            Assert.True(note.Organization!.Favorite);
            Assert.Equal(folder, note.Organization.FolderId);
            Assert.Equal(Pixel(), File.ReadAllBytes(Path.Join(restored.Images, image + ".png")));
            Assert.Equal(id, Assert.Single(service.Detail(Guid.Parse(concept)).Connections!.Backlinks!.Items).Id);
            var forward = Assert.Single(Assert.IsType<RelationPage>(note.Relations).Items);
            Assert.Equal(edge.TargetId, forward.Id);
            Assert.Equal(new Meaning("applies", "out"), Assert.Single(forward.Meanings));
            var reverse = Assert.Single(Assert.IsType<RelationPage>(service.Detail(edge.TargetId).Relations).Items);
            Assert.Equal(new Meaning("applies", "in"), Assert.Single(reverse.Meanings));
            Assert.DoesNotContain("applies", System.Text.Encoding.UTF8.GetString(service.Export(id, note.Revision)));
            var filters = new Listing(1, 20, null, null, null, note.Type, "updated_at");
            var hits = JsonSerializer.SerializeToElement(service.Find(new SearchQuery(filters, "OnHit", false)));
            Assert.Equal(id, Assert.Single(hits.GetProperty("items").EnumerateArray()).GetProperty("Id").GetGuid());
        }
        finally { output.Delete(true); }
    }
}
