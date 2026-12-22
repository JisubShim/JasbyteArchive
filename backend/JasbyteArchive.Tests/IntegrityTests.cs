using Microsoft.Data.Sqlite;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests
{
    private string Ledger => Path.Join(root.FullName, "integrity", "known-notes.json");

    [Fact]
    public async Task MissingSurvivesRebuildRestartAndIndexLossUntilConfirmedOrReturned()
    {
        await Login();
        var first = (await Create("one"))["id"]!.ToString();
        var original = Assert.Single(Directory.GetFiles(Notes));
        var second = (await Create("two"))["id"]!.ToString();
        var other = Assert.Single(Directory.GetFiles(Notes), p => p != original);
        await Create("three");
        File.Move(original, original + ".away");
        await Send("POST", "index/rebuild");
        Assert.Contains(first, (await Send("POST", "index/rebuild"))["issues"]!.ToString());
        client.Dispose();
        await app.StopAsync(Token);
        await app.DisposeAsync();
        File.Delete(Index);
        await InitializeAsync();
        await Login();
        var status = await Send("GET", "index/status");
        Assert.Equal(2, (int)status["count"]!);
        Assert.Contains(first, status["issues"]!.ToString());
        File.Move(other, other + ".away");
        var path = $"index/missing/{first}/acknowledge";
        await Send("POST", path, status: 422);
        var tag = status["missing_revision"]!.ToString();
        await Send("POST", path, new { file = "fixture-marker" }, 422, tag);
        await Send("POST", path + "?path=fixture-marker", status: 422, revision: tag);
        var csrf = client.DefaultRequestHeaders.GetValues("X-CSRF-Token").Single();
        client.DefaultRequestHeaders.Remove("X-CSRF-Token");
        await Send("POST", path, status: 403, revision: tag);
        client.DefaultRequestHeaders.Add("X-CSRF-Token", csrf);
        await Send("POST", path, status: 409, revision: status["missing_revision"]!.ToString());
        var version = (await Send("POST", "index/rebuild"))["missing_revision"]!.ToString();
        var remaining = await Send("POST", path, revision: version);
        Assert.Equal(second, Assert.Single(remaining["issues"]!.AsArray())!["id"]!.ToString());
        await Send("POST", path, status: 409, revision: version);
        File.Move(other + ".away", Path.Join(Notes, "renamed.md"));
        await Send("POST", $"index/missing/{second}/acknowledge", status: 409,
            revision: remaining["missing_revision"]!.ToString());
        Assert.Empty((await Send("POST", "index/rebuild"))["issues"]!.AsArray());
        Assert.True(File.Exists(original + ".away"));
    }

    [Fact]
    public async Task FirstMigrationKeepsOlderMissingAndPreviouslyIndexedIds()
    {
        await Login();
        var id = (await Create("existing"))["id"]!.ToString();
        var older = Guid.NewGuid().ToString();
        File.Delete(Ledger);
        File.Move(Assert.Single(Directory.GetFiles(Notes)), Path.Join(root.FullName, "away"));
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Index, Pooling = false }.ToString()))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                DROP TABLE integrity_initialized;
                INSERT INTO index_state VALUES ($id,'old.md','error','MISSING',NULL,CURRENT_TIMESTAMP)
                """;
            command.Parameters.AddWithValue("$id", older);
            command.ExecuteNonQuery();
        }
        var issues = (await Send("POST", "index/rebuild"))["issues"]!.ToString();
        Assert.Contains(older, issues);
        Assert.Contains(id, issues);
    }

    [Fact]
    public async Task FailedConfirmationKeepsWarningAcrossIndexRepair()
    {
        await Login();
        var id = (await Create("lost"))["id"]!.ToString();
        File.Move(Assert.Single(Directory.GetFiles(Notes)), Path.Join(root.FullName, "away"));
        var version = (await Send("POST", "index/rebuild"))["missing_revision"]!.ToString();
        var before = File.ReadAllBytes(Ledger);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Index, Pooling = false }.ToString()))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "CREATE TRIGGER fail BEFORE DELETE ON index_state BEGIN SELECT RAISE(ABORT,'test'); END;";
            command.ExecuteNonQuery();
            await Send("POST", $"index/missing/{id}/acknowledge", status: 503, revision: version);
            Assert.Equal(before, File.ReadAllBytes(Ledger));
            command.CommandText = "DROP TRIGGER fail";
            command.ExecuteNonQuery();
        }
        Assert.Contains(id, (await Send("POST", "index/rebuild"))["issues"]!.ToString());
    }

    [Fact]
    public async Task InvalidOrLostLedgerCannotResetKnownIds()
    {
        await Login();
        await Create("fixture-marker");
        var valid = File.ReadAllText(Ledger);
        Assert.DoesNotContain("fixture-marker", valid);
        File.WriteAllText(Ledger, "{");
        await Send("POST", "index/rebuild", status: 503);
        Assert.Equal("{", File.ReadAllText(Ledger));
        File.Delete(Ledger);
        await Send("POST", "index/rebuild", status: 503);
        File.WriteAllText(Ledger, valid);
        Assert.Equal(1, (int)(await Send("POST", "index/rebuild"))["count"]!);
    }
}
