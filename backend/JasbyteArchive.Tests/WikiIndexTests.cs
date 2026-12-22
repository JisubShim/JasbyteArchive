using JasbyteArchive.Api;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using Microsoft.Data.Sqlite;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests
{
    [Fact]
    public async Task WikiIndexMigratesAndRebuildsWithoutWritingTargets()
    {
        await Login();
        var b = await Create("target");
        var id = b["id"]!.ToString();
        var link = Wiki(id);
        var a = await Create("sample");
        var source = a["id"]!.ToString();
        var data = new ArchiveSettings(root.FullName);
        var index = new SqliteIndex(data);
        var files = new MarkdownRepository(data);
        HashSet<Guid> Read() => index.Sources(Guid.Parse(id), files.Scan());
        void Sql(string sql)
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Index, Pooling = false }.ToString());
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
        async Task Change(string body, params string[] ids)
        {
            a = await Send("PUT", "documents/" + source, new { title = "sample", body, tags = Array.Empty<string>(),
                category = "Inbox", status = "inbox", type = "knowledge", ai_policy = "local_only", related_ids = ids },
                revision: Version(a));
        }

        await Change(link + " " + link, id);
        Assert.Equal(Guid.Parse(source), Assert.Single(Read()));
        Sql("DROP TABLE document_mentions; DROP TABLE link_index_state;");
        Assert.False(index.LinksReady());
        await Send("GET", "index/status");
        Assert.True(index.LinksReady());
        Assert.Single(Read());
        await Change(link);
        Assert.Single(Read());
        var path = Path.Join(Notes, "sample.md");
        File.Move(path, path + ".md");
        Assert.Equal("INDEX_DIRTY", Assert.Throws<ArchiveError>(() => Read()).Code);
        await Send("POST", "index/rebuild");
        Assert.Single(Read());
        await Send("DELETE", "documents/" + source, revision: Version(a));
        Assert.Empty(Read());
        await Send("POST", "trash/" + source + "/restore");
        Assert.Single(Read());
        await Change("removed");
        Assert.Empty(Read());
        Assert.Equal(Version(b), Version(await Send("GET", "documents/" + id)));

        Sql("CREATE TRIGGER fail_mentions BEFORE INSERT ON document_mentions BEGIN SELECT RAISE(ABORT,'fixture'); END;");
        await Change(link);
        Assert.Equal("dirty", a["index_state"]!.ToString());
        Assert.True(index.Dirty);
        Sql("DROP TRIGGER fail_mentions;");
        await Send("POST", "index/rebuild");
        Assert.Single(Read());
        Sql("UPDATE link_index_state SET version=2");
        await Send("POST", "index/rebuild", status:503);
        Assert.Equal("LINK_INDEX_VERSION", Assert.Throws<ArchiveError>(() => index.LinksReady()).Code);
    }
}
