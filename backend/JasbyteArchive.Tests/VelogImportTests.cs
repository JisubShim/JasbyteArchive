using Microsoft.Data.Sqlite;
using System.Text.Json.Nodes;
using JasbyteArchive.Api;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using JasbyteArchive.Api.Services;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests
{
    private const string PreviewImport = "blog/velog/import-preview";
    private const string Import = "blog/velog/import";
    private static readonly OwnPost Article = new("https://velog.io/@test/sample", "기존 Velog 글",
        "검색예시 ![이미지](https://example.org/image.png)", true);
    private static ImportInput Importing(OwnPost post, JsonNode preview, string mode) =>
        new(post,preview["preview_id"]!.ToString(),Guid.NewGuid(),mode);

    [Fact]
    public async Task LinkRequiresCurrentNoteAndPreservesOriginalBytesAndPolicy()
    {
        await Login();
        var existing = await Create("기존 기록");
        var path = Directory.GetFiles(Notes).Single();
        var original = File.ReadAllBytes(path);
        var timestamp = File.GetLastWriteTimeUtc(path);
        await Send("POST",PreviewImport,Payload(Article with {OwnerChecked=false}),422);
        await Send("POST",PreviewImport,Payload(Article with {Body="![사진](../jasbyte-images/example.png)"}),422);
        var preview = await Send("POST",PreviewImport,Payload(Article));
        Assert.False(Directory.Exists(Path.Join(root.FullName,"blog")));
        var link = Importing(Article,preview,"link") with
            {NoteId=Guid.Parse(existing["id"]!.ToString()), NoteRevision=Rev(existing)};
        await Send("POST",Import,Payload(link with {NoteRevision=Frontmatter.Revision([])}),409,Rev(preview));
        preview = await Send("POST",PreviewImport,Payload(Article));
        link = link with {PreviewId=preview["preview_id"]!.ToString()};
        await Send("POST",Import,Payload(link),revision:Rev(preview));
        await Send("POST",Import,Payload(link),revision:Rev(preview));
        Assert.Equal(original,File.ReadAllBytes(path));
        Assert.Equal(timestamp,File.GetLastWriteTimeUtc(path));
        Assert.Single(Directory.GetFiles(Notes));
        var update = Article with {Body="수정한 게시본",Url=Article.Url+"/?ref=2"};
        preview = await Send("POST",PreviewImport,Payload(update));
        Assert.Equal(Article.Body,preview["previous"]!["body"]!.ToString());
        await Send("POST",Import,Payload(Importing(update,preview,"refresh")),revision:Rev(preview));
        var history = "blog/publications/" + preview["publication_id"];
        var confirm = new ConfirmPost("update",Guid.NewGuid(),true,Url:Article.Url+"-renamed",
            Same:false,Final:new("변경한 주소","최종본",[]));
        var version = Rev(await Send("GET",history));
        await Send("POST",history+"/confirm",Payload(confirm),409,version);
        await Send("POST",history+"/confirm",Payload(confirm with {ChangeUrl=true}),revision:version);
        Assert.Equal(original,File.ReadAllBytes(path));
    }

    [Fact]
    public async Task DirtyImportRecoversInSearchWithoutDuplicateNotes()
    {
        await Login();
        await Send("POST","index/rebuild");
        void Execute(string sql)
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=Index,Pooling=false }.ToString());
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
        Execute("CREATE TRIGGER fail BEFORE INSERT ON documents BEGIN SELECT RAISE(ABORT,'test'); END;");
        var preview = await Send("POST",PreviewImport,Payload(Article));
        var save = Importing(Article,preview,"new");
        var result = await Send("POST",Import,Payload(save),revision:Rev(preview));
        Assert.Equal("dirty",result["index_state"]!.ToString());
        Assert.Equal("local_only",(await Send("GET","documents/"+result["note_id"]))["ai_policy"]!.ToString());
        Execute("DROP TRIGGER fail");
        await Send("POST","index/rebuild");
        await Send("POST",Import,Payload(save),revision:Rev(preview));
        Assert.Equal(1,(int)(await Send("GET","search?q=검색예시"))["total"]!);
        Assert.Single(Directory.GetFiles(Notes));
    }

    private sealed class LockedHistory(string directory) : TimeProvider, IDisposable
    {
        private FileStream? handle;
        public override DateTimeOffset GetUtcNow()
        {
            if (Directory.Exists(directory) && Directory.GetFiles(directory,"*.json").SingleOrDefault() is { } path)
                handle ??= File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return DateTimeOffset.UtcNow;
        }
        public void Dispose() => handle?.Dispose();
    }

    [Fact]
    public async Task FailedHistoryCommitCanResumeAfterRestartWithoutOverwritingLocalEdits()
    {
        await Login();
        var data = new ArchiveSettings(root.FullName);
        data.Initialize();
        using (var time = new LockedHistory(new PublicationFiles(data).Folder))
        {
            var local = new VelogService(time);
            var preview = Payload(local.PreviewImport(new(data),Article,"s"));
            var error = Assert.Throws<ArchiveError>(()=>local.Import(new(data),Rev(preview),"s",
                Importing(Article,preview,"new"),Token));
            Assert.Equal("IMPORT_PENDING",error.Code);
        }
        string note = Directory.GetFiles(Notes).Single();
        File.AppendAllText(note,"\n보존할 로컬 편집");
        client.Dispose();
        await app.StopAsync(Token);
        await app.DisposeAsync();
        await InitializeAsync();
        await Login();
        await Send("POST","index/rebuild");
        var retry = await Send("POST",PreviewImport,Payload(Article));
        Assert.True(retry["pending"]!.GetValue<bool>());
        Assert.True(retry["changed"]!.GetValue<bool>());
        await Send("POST",Import,Payload(Importing(Article,retry,"resume")),409,Rev(retry));
        retry = await Send("POST",PreviewImport,Payload(Article));
        var confirm = Importing(Article,retry,"resume") with {KeepChanges=true};
        await Send("POST",Import,Payload(confirm),revision:Rev(retry));
        Assert.Single(Directory.GetFiles(Notes));
        Assert.Contains("보존할 로컬 편집",File.ReadAllText(note));
        Assert.Null(new PublicationFiles(data).ReadAll().Single().Value.Pending);
    }
}
