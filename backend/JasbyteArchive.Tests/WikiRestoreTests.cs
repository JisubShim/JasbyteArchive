using JasbyteArchive.Api;
using JasbyteArchive.Api.Repositories;
using JasbyteArchive.Api.Services;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests
{
    [Fact]
    public async Task WikiExportPreservesOriginalAndBackupRestoresFirstCitation()
    {
        await Login();
        var b = await Create("pool");
        var id = b["id"]!.ToString();
        var a = await Send("POST", "documents", new
        {
            title = "issue", body = "context " + Wiki(id) + "\n\n" + Wiki(id), related_ids = new[] { id }
        }, 201);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"documents/{a["id"]}/export");
        request.Headers.TryAddWithoutValidation("If-Match", $"\"{Version(a)}\"");
        using var response = await client.SendAsync(request, Token);
        response.EnsureSuccessStatusCode();
        var original = File.ReadAllBytes(Path.Join(Notes, "issue.md"));
        Assert.Equal(original, await response.Content.ReadAsByteArrayAsync(Token));

        var snapshot = await Send("POST", "backups", status: 201);
        var output = Directory.CreateTempSubdirectory("jasbyte-wiki-copy-");
        try
        {
            var destination = Path.Join(output.FullName, "restored");
            Backups.Restore(new ArchiveSettings(root.FullName), Guid.Parse(snapshot["id"]!.ToString()), destination);
            var service = new ArchiveService(new ArchiveSettings(destination));
            var hit = Assert.Single(service.Detail(Guid.Parse(id)).Connections!.Backlinks!.Items);
            Assert.Equal(a["id"]!.ToString(), hit.Id.ToString());
            Assert.Equal(Version(a), hit.Revision);
            Assert.True(hit.Manual);
            Assert.Equal(2, hit.MentionCount);
            Assert.Equal(0, hit.FirstOrdinal);
            Assert.Contains("context", hit.Excerpt);
            Assert.Equal(new[] { 0, 1 }, Assert.Single(service.Detail(hit.Id).Connections!.Outgoing).Occurrences);
        }
        finally { output.Delete(true); }
    }
}
