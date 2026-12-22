using Microsoft.Data.Sqlite;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests
{
    [Fact]
    public async Task RetryingCreateMatchesTheOriginalEvenAfterRestartAndRejectsDifferentInput()
    {
        await Login();
        const string header = "Idempotency-Key";
        var key = Guid.NewGuid().ToString();
        var input = new { body = "같은 글", tags = new[] { "하나", "둘" } };
        client.DefaultRequestHeaders.Add(header, key);
        var first = await Send("POST", "documents", input, 201);
        var path = Assert.Single(Directory.GetFiles(Notes));
        var original = File.ReadAllBytes(path);
        client.Dispose();
        await app.StopAsync(Token);
        await app.DisposeAsync();
        await InitializeAsync();
        await Login();
        client.DefaultRequestHeaders.Add(header, key);
        var retry = await Send("POST", "documents", input);
        Assert.Equal(key, retry["id"]!.ToString());
        Assert.Equal(Rev(first), Rev(retry));
        await Send("POST", "documents", new { input.body, tags = new[] { "둘" } }, 409);
        await Send("POST", "documents", new { body = "다른 글", input.tags }, 409);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Single(Directory.GetFiles(Notes));
        client.DefaultRequestHeaders.Add(header, Guid.NewGuid().ToString());
        await Send("POST", "documents", input, 422);
        client.DefaultRequestHeaders.Remove(header);
        client.DefaultRequestHeaders.Add(header, "bad");
        await Send("POST", "documents", input, 422);
        client.DefaultRequestHeaders.Remove(header);
        client.DefaultRequestHeaders.Add(header, Guid.NewGuid().ToString());
        await Send("POST", "documents", input, 201);
        Assert.Equal(2, Directory.GetFiles(Notes).Length);
        client.DefaultRequestHeaders.Remove(header);
        await Send("DELETE", "documents/" + key, revision: Rev(first));
        client.DefaultRequestHeaders.Add(header, key);
        await Send("POST", "documents", input, 409);
        Assert.Single(Directory.GetFiles(Notes));
    }

    [Fact]
    public async Task RetryAfterIndexFailureDoesNotWriteTheNoteAgain()
    {
        await Login();
        await Send("POST", "index/rebuild");
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Index, Pooling = false }.ToString()))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "CREATE TRIGGER fail BEFORE INSERT ON documents BEGIN SELECT RAISE(ABORT,'test'); END;";
            command.ExecuteNonQuery();
        }
        var key = Guid.NewGuid().ToString();
        client.DefaultRequestHeaders.Add("Idempotency-Key", key);
        var first = await Create("저장 후 색인 실패");
        var replay = await Send("POST", "documents", new { body = "저장 후 색인 실패" });
        Assert.Equal(key, replay["id"]!.ToString());
        Assert.Equal("dirty", replay["index_state"]!.ToString());
        Assert.Equal(Rev(first), Rev(replay));
        var path = Assert.Single(Directory.GetFiles(Notes));
        File.Move(path, path + ".off");
        await Send("POST", "documents", new { body = "저장 후 색인 실패" }, 409);
        Assert.Empty(Directory.GetFiles(Notes, "*.md"));
    }
}
