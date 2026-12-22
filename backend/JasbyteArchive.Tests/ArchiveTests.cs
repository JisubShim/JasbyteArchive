using System.Diagnostics;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using JasbyteArchive.Api;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests : IAsyncLifetime
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("jasbyte-data-");
    private WebApplication app = null!;
    private HttpClient client = null!;
    private string Notes => Path.Join(root.FullName, "vault", "notes");
    private string Index => Path.Join(root.FullName, "index", "archive.sqlite3");
    private const string Origin = "http://127.0.0.1:8000";
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        app = LocalServer.Create(ServerMode.Dev, AppContext.BaseDirectory, 0, root.FullName, imagesMock.ReadAsync);
        await app.StartAsync(Token);
        client = new HttpClient(new HttpClientHandler { UseProxy = false })
        {
            BaseAddress = new Uri(Assert.Single(app.Urls) + "/api/v1/")
        };
        client.DefaultRequestHeaders.Host = "127.0.0.1:8000";
    }

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        await app.StopAsync();
        await app.DisposeAsync();
        root.Delete(true);
    }

    private async Task Login()
    {
        var session = await Send("GET", "session");
        client.DefaultRequestHeaders.Add("Origin", Origin);
        client.DefaultRequestHeaders.Add("X-CSRF-Token", session["csrf_token"]!.ToString());
    }

    private async Task<JsonNode> Send(string method, string path, object? body = null,
        int status = 200, string? revision = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (body != null) request.Content = JsonContent.Create(body);
        if (revision != null) request.Headers.TryAddWithoutValidation("If-Match", $"\"{revision}\"");
        using var result = await client.SendAsync(request, Token);
        Assert.Equal(status, (int)result.StatusCode);
        var data = JsonNode.Parse(await result.Content.ReadAsStringAsync(Token))!;
        if (status >= 400)
        {
            Assert.NotNull(data["error"]?["code"]);
            Assert.DoesNotContain("fixture-marker", data.ToString());
        }
        else
        {
            Assert.True(result.Headers.CacheControl?.NoStore);
            if (data["revision"] != null)
                Assert.Equal($"\"{data["revision"]}\"", result.Headers.ETag?.Tag);
        }
        return data;
    }

    private static byte[] Pixel() => Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

    private async Task PutImage(Guid id, byte[] bytes, int status)
    {
        using var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new("image/png");
        using var result = await client.PutAsync($"images/{id}", content, Token);
        Assert.Equal(status, (int)result.StatusCode);
    }

    [Fact]
    public async Task ClipboardImagesRequireSessionValidPngAndImmutableId()
    {
        var id = Guid.NewGuid();
        var bytes = Pixel();
        await PutImage(id, bytes, 403);
        await Send("GET", $"images/{id}", status: 403);
        await Login();
        await Send("GET", "images/other.png", status: 422);
        await Send("PUT", $"images/{id}", new { path = "../other" }, 422);
        await PutImage(id, "<svg/>"u8.ToArray(), 422);
        await PutImage(id, bytes[..^1], 422);
        var huge = Pixel();
        huge[16] = 1;
        await PutImage(id, huge, 422);
        await PutImage(id, new byte[8 * 1024 * 1024 + 1], 413);
        await Send("GET", $"images/{id}", status: 404);
        await PutImage(id, bytes, 204);
        await PutImage(id, bytes, 204);
        var other = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
        await PutImage(id, other, 409);
        using var image = await client.GetAsync($"images/{id}", Token);
        Assert.Equal("image/png", image.Content.Headers.ContentType!.MediaType);
        Assert.True(image.Headers.CacheControl?.NoStore);
        Assert.Equal(bytes, await image.Content.ReadAsByteArrayAsync(Token));
    }

    private Task<JsonNode> Create(string body) => Send("POST", "documents", new { body }, 201);

    private static object Edit(string title, string[] links, string status = "reviewed") => new
    {
        title, body = "수정 본문", category = "Programming", type = "knowledge",
        status, ai_policy = "local_only", tags = new[] { " C# ", "C#" }, related_ids = links
    };

    [Fact]
    public async Task SearchRanksLiteralTermsAndRespectsFiltersAndIndexState()
    {
        await Send("GET", "search?q=test", status: 403);
        await Login();
        foreach (var query in new[] { "", "q=%20", "q=a&q=b", "q=a&limit=101", "q=a&scope=file", "q=" + new string('a', 201) })
            await Send("GET", "search?" + query, status: 422);

        var first = await Send("POST", "documents", new { title = "풀", body = "단독" }, 201);
        var body = new string('ß', 150) + " 풀 구독 Ｃ# C++ %_ Straße";
        var both = await Send("POST", "documents", new { title = "참고", body, category = "Ideas",
            tags = new[] { "Unity" } }, 201);
        await Send("POST", "documents", new { title = "보관", body, status = "archived" }, 201);
        var all = await Send("GET", "search?q=풀%20구독&limit=1");
        Assert.Equal(2, (int)all["total"]!);
        Assert.Equal(both["id"]!.ToString(), all["items"]![0]!["id"]!.ToString());
        Assert.Contains("구독", all["items"]![0]!["excerpt"]!.ToString());
        var second = await Send("GET", "search?q=풀%20구독&limit=1&page=2");
        Assert.Equal(first["id"]!.ToString(), second["items"]![0]!["id"]!.ToString());
        foreach (var term in new[] { "독", "구독".Normalize(NormalizationForm.FormD), "c#", "C++", "%_", "STRASSE", "unity" })
            Assert.Equal(1, (int)(await Send("GET", "search?q=" + Uri.EscapeDataString(term) + "&tag=Unity&category=Ideas"))["total"]!);
        Assert.Equal(0, (int)(await Send("GET", "search?q=구독&scope=title"))["total"]!);
        Assert.Equal(1, (int)(await Send("GET", "search?q=구독&status=archived"))["total"]!);
        await Send("DELETE", "documents/" + both["id"], revision: both["revision"]!.ToString());
        Assert.Equal(0, (int)(await Send("GET", "search?q=구독"))["total"]!);
        File.WriteAllText(Path.Join(root.FullName, "index", "dirty"), "1");
        await Send("GET", "search?q=풀", status: 503);
    }

    [Fact]
    public async Task ExportOnlyReturnsTheReviewedOriginal()
    {
        await Send("GET", $"documents/{Guid.NewGuid()}/export", status: 403);
        await Login();
        var note = await Create("원본\n아래 줄");
        var id = note["id"]!.ToString();
        var rev = note["revision"]!.ToString();
        var path = $"documents/{id}/export";
        var source = Directory.GetFiles(Notes).Single();
        var original = File.ReadAllBytes(source);
        await Send("GET", path, status: 422);
        await Send("GET", path + "?path=other.md", status: 422, revision: rev);
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("If-Match", $"\"{rev}\"");
        using var response = await client.SendAsync(request, Token);
        Assert.Equal(200, (int)response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal($"\"{rev}\"", response.Headers.ETag?.Tag);
        Assert.Equal("text/markdown", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal($"{id}.md", response.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.Equal(original, await response.Content.ReadAsByteArrayAsync(Token));
        File.AppendAllText(source, "수정");
        await Send("GET", path, status: 409, revision: rev);
        File.WriteAllBytes(source, original);
        var duplicate = Path.Join(Notes, "copy.md");
        File.Copy(source, duplicate);
        await Send("GET", path, status: 409, revision: rev);
        File.Delete(duplicate);
        await Send("DELETE", $"documents/{id}", revision: rev);
        await Send("GET", path, status: 404, revision: rev);
    }

    [Fact]
    public async Task SessionOriginTokenAndInputAreRequiredBeforeWriting()
    {
        await Send("GET", "documents", status: 403);
        await Send("POST", "documents", new { body = "fixture-marker" }, 403);
        Assert.Empty(root.GetFileSystemInfos());
        var session = await Send("GET", "session");
        client.DefaultRequestHeaders.Add("Origin", Origin);
        await Send("POST", "index/rebuild", status: 403);
        client.DefaultRequestHeaders.Add("X-CSRF-Token", "wrong");
        await Send("POST", "backups", status: 403);
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Remove("X-CSRF-Token");
        client.DefaultRequestHeaders.Add("X-CSRF-Token", session["csrf_token"]!.ToString());
        await Send("POST", "index/rebuild", status: 403);
        Assert.Empty(root.GetFileSystemInfos());
        client.DefaultRequestHeaders.Add("Origin", Origin);

        await Send("POST", "documents", new { body = "  \r\n" }, 422);
        await Send("POST", "documents", new { body = "fixture-marker", category = "??" }, 422);
        await Send("POST", "documents", new { body = "fixture-marker", path = "../" }, 422);
        await Send("POST", "documents", new { body = new string('a', 262142) + "가" }, 413);
        await Send("GET", "documents?limit=101", status: 422);
        Assert.Empty(Directory.GetFiles(Notes));
        var input = "\r\n  " + new string('a', 199) + "🌿끝\r\n---\r\n~~~cs\r\nvar x = 1;\r\n~~~";
        var note = await Create(input);
        Assert.Equal(new string('a', 199) + "🌿", note["title"]!.ToString());
        var actual = Frontmatter.Read(File.ReadAllBytes(Assert.Single(Directory.GetFiles(Notes))));
        Assert.Equal(input, actual.Fields.Body);
        Assert.Equal("Inbox", actual.Fields.Category);
        Assert.Equal("knowledge", actual.Fields.Type);
        Assert.Equal("inbox", actual.Fields.Status);
        Assert.Equal("local_only", actual.Fields.AiPolicy);
        Assert.Empty(actual.Fields.Tags);
        Assert.Empty(actual.Fields.RelatedIds);
    }

    [Fact]
    public async Task TenDocumentsAndLinksSurviveTrashRenameAndEmptyIndex()
    {
        await Login();
        var all = new List<JsonNode>();
        for (int i = 0; i < 10; i++) all.Add(await Create($"기록 {i}"));
        var ids = all.Select(n => n["id"]!.ToString()).ToArray();
        var a = "documents/" + ids[0];
        var b = "documents/" + ids[1];
        var original = File.ReadAllBytes(Path.Join(Notes, "기록 1.md"));
        var rev = all[0]["revision"]!.ToString();
        foreach (var bad in new[] { new[] { ids[0] }, new[] { ids[1], ids[1] }, new[] { Guid.NewGuid().ToString() } })
            await Send("PUT", a, Edit("수정", bad), 422, rev);
        var updated = await Send("PUT", a, Edit("수정", [ids[1]]), revision: rev);
        Assert.Equal(all[0]["created_at"]!.ToString(), updated["created_at"]!.ToString());
        Assert.Equal(original, File.ReadAllBytes(Path.Join(Notes, "기록 1.md")));
        Assert.True(File.Exists(Path.Join(Notes, "기록 0.md")));
        var filter = await Send("GET", "documents?tag=C%23&category=Programming&status=reviewed&type=knowledge");
        Assert.Equal(1, (int)filter["total"]!);
        Assert.Null(filter["items"]![0]!["body"]);
        Assert.Single(filter["items"]![0]!["tags"]!.AsArray());
        var page = await Send("GET", "documents?sort=title&page=2&limit=2");
        Assert.Equal("기록 3", page["items"]![0]!["title"]!.ToString());

        var target = await Send("PUT", b, Edit("보관한 대상", [], "archived"), revision: all[1]["revision"]!.ToString());
        Assert.Equal("archived", (await Send("GET", a))["related_documents"]![0]!["state"]!.ToString());
        Assert.Equal(9, (int)(await Send("GET", "documents"))["total"]!);
        await Send("PUT", "documents/" + ids[2], Edit("새 연결", [ids[1]]), 422, all[2]["revision"]!.ToString());
        await Send("DELETE", b, revision: target["revision"]!.ToString());
        Assert.Single((await Send("GET", "trash"))["items"]!.AsArray());
        var unavailable = (await Send("GET", a))["related_documents"]![0]!;
        Assert.Equal("unavailable", unavailable["state"]!.ToString());
        Assert.Null(unavailable["title"]);
        await Send("POST", $"trash/{ids[1]}/restore");
        var restored = await Send("PUT", b, Edit("복원된 대상", []), revision: target["revision"]!.ToString());
        var file = Path.Join(Notes, "기록 1.md");
        var renamed = Path.Join(Notes, "이름 변경.md");
        File.Move(file, renamed);
        File.AppendAllText(renamed, "\n외부 변경");
        File.Delete(Index);
        Assert.Equal(10, (int)(await Send("POST", "index/rebuild"))["count"]!);
        Assert.Equal(ids.Order(), (await Send("GET", "documents"))["items"]!.AsArray()
            .Select(n => n!["id"]!.ToString()).Order());
        Assert.Equal("복원된 대상", (await Send("GET", a))["related_documents"]![0]!["title"]!.ToString());
        Assert.EndsWith("외부 변경", (await Send("GET", b))["body"]!.ToString());
        var bytes = File.ReadAllBytes(renamed);
        await Send("PUT", a, Edit("해제", []), revision: updated["revision"]!.ToString());
        Assert.Equal(bytes, File.ReadAllBytes(renamed));
        Assert.Equal(ids[1], restored["id"]!.ToString());
    }

    [Fact]
    public async Task FilenameCollisionsAndStaleWritesPreserveOriginals()
    {
        await Login();
        var a = await Create("각");
        var key = "documents/" + a["id"];
        var rev = a["revision"]!.ToString();
        var file = Path.Join(Notes, "각.md");
        var original = File.ReadAllBytes(file);
        Assert.Equal(Frontmatter.Revision(original), rev);
        await Create("각".Normalize(NormalizationForm.FormD));
        await Create("A");
        await Create("a");
        await Create("CON.txt");
        await Create("../x:*?");
        Assert.True(File.Exists(Path.Join(Notes, "각 (2).md")));
        Assert.True(File.Exists(Path.Join(Notes, "a (2).md")));
        Assert.DoesNotContain(Directory.GetFiles(Notes), p => Path.GetFileName(p).StartsWith("CON."));
        Assert.Equal(6, Directory.GetFiles(Notes).Length);
        Assert.Equal(original, File.ReadAllBytes(file));
        await Send("DELETE", key, status: 422);
        await Send("PUT", key, Edit("실패", []), 422);
        await Send("PUT", key, new { title = "누락" }, 422, rev);
        File.AppendAllText(file, "외부 변경");
        var edited = File.ReadAllBytes(file);
        await Send("DELETE", key, status: 409, revision: rev);
        await Send("PUT", key, Edit("실패", []), 409, rev);
        Assert.Equal(edited, File.ReadAllBytes(file));
        File.WriteAllBytes(file, original);
        var renamed = Path.Join(Notes, "renamed.md");
        File.Move(file, renamed);
        await Send("PUT", key, Edit("실패", []), 409, rev);
        File.Copy(Path.Join(Notes, "A.md"), file);
        await Send("DELETE", key, status: 409, revision: rev);
        Assert.Equal(original, File.ReadAllBytes(renamed));
        Assert.Equal(File.ReadAllBytes(Path.Join(Notes, "A.md")), File.ReadAllBytes(file));
    }

    [Fact]
    public async Task RebuildExcludesAllDuplicatesAndInvalidFrontmatter()
    {
        await Login();
        var a = await Create("원본");
        var path = Path.Join(Notes, "원본.md");
        var copy = Path.Join(Notes, "copy.md");
        var raw = File.ReadAllText(path);
        foreach (var corrupt in new[]
        {
            raw, raw.Replace("schema_version: 1", "schema_version: 2"),
            raw.Replace("title:", "unexpected: x\ntitle:"),
            raw.Replace("title:", "title: duplicate\ntitle:"),
            raw.Replace("ai_policy:", "other:"),
            raw.Replace("local_only", "maybe"),
            raw.Replace("title:", "title: !obj"),
            raw.Replace("tags: []", "tags: [*unknown]"),
            raw.Replace("tags: []", "tags: [&tag alias, *tag]")
        })
        {
            File.WriteAllText(copy, corrupt);
            var status = await Send("POST", "index/rebuild");
            Assert.Equal(0, (int)status["count"]!);
            Assert.Contains("DUPLICATE_ID", status.ToString());
            Assert.Equal(corrupt, File.ReadAllText(copy));
            await Send("GET", "documents/" + a["id"], status: 409);
        }
        File.WriteAllText(copy, "---\ntitle: no id\n---\ninvalid");
        Assert.Equal(1, (int)(await Send("POST", "index/rebuild"))["count"]!);
        Assert.Equal(raw, File.ReadAllText(path));
        File.Delete(path);
        var missing = await Send("POST", "index/rebuild");
        Assert.Contains("MISSING", missing.ToString());
        Assert.Contains("INVALID_DOCUMENT", missing.ToString());
        Assert.Empty((await Send("GET", "documents"))["items"]!.AsArray());
    }

    [Fact]
    public async Task IndexFailureKeepsCommittedNoteAndDirtyMarkerAcrossRestart()
    {
        await Login();
        await Send("POST", "index/rebuild");
        void Execute(string sql)
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Index, Pooling = false }.ToString());
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
        Execute("CREATE TRIGGER fail BEFORE INSERT ON documents BEGIN SELECT RAISE(ABORT,'test'); END;");
        var result = await Create("색인 실패");
        Assert.Equal("dirty", result["index_state"]!.ToString());
        var id = result["id"]!.ToString();
        client.Dispose();
        await app.StopAsync(Token);
        await app.DisposeAsync();
        await InitializeAsync();
        await Login();
        Assert.Equal("dirty", (await Send("GET", "index/status"))["index_state"]!.ToString());
        await Send("GET", "documents", status: 503);
        Assert.Equal(id, (await Send("GET", "documents/" + id))["id"]!.ToString());
        Execute("DROP TRIGGER fail");
        var rebuild = await Send("POST", "index/rebuild");
        Assert.Equal(1, (int)rebuild["count"]!);
        Assert.Single(Directory.GetFiles(Notes));
        Assert.Equal(id, (await Send("GET", "documents"))["items"]![0]!["id"]!.ToString());
    }

    [Fact]
    public async Task RestoreConflictsKeepTrashAndOccupiedFiles()
    {
        await Login();
        var note = await Create("같은 이름");
        var id = note["id"]!.ToString();
        var path = Path.Join(Notes, "같은 이름.md");
        var trash = Path.Join(root.FullName, "trash", id, "같은 이름.md");
        var original = File.ReadAllBytes(path);
        await Send("DELETE", "documents/" + id, revision: note["revision"]!.ToString());
        await Create("같은 이름");
        var replacement = File.ReadAllBytes(path);
        await Send("POST", $"trash/{id}/restore", status: 409);
        Assert.Equal(replacement, File.ReadAllBytes(path));
        Assert.Equal(original, File.ReadAllBytes(trash));
        File.Move(path, path + ".old");
        var other = Path.Join(Notes, "duplicate.md");
        File.Copy(trash, other);
        await Send("POST", $"trash/{id}/restore", status: 409);
        Assert.Equal(original, File.ReadAllBytes(trash));
        Assert.Equal(original, File.ReadAllBytes(other));
    }

    [Fact]
    public async Task WindowsSharingFailureCannotTruncateOrReportDeletion()
    {
        if (!OperatingSystem.IsWindows()) return;
        await Login();
        var note = await Create("잠금");
        var path = Path.Join(Notes, "잠금.md");
        var bytes = File.ReadAllBytes(path);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            await Send("PUT", "documents/" + note["id"], Edit("교체 실패", []), 503, note["revision"]!.ToString());
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Single(Directory.GetFiles(Notes));
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
            await Send("POST", "index/rebuild", status: 503);
        Assert.Equal("dirty", (await Send("GET", "index/status"))["index_state"]!.ToString());
        Assert.Equal(1, (int)(await Send("POST", "index/rebuild"))["count"]!);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BackupRestoresIntoNewDirectoryAndRejectsTampering(bool withImage)
    {
        await Login();
        var image = Guid.NewGuid();
        if (withImage) await PutImage(image, Pixel(), 204);
        await Create(withImage ? $"보존\n![이미지](../jasbyte-images/{image}.png)" : "보존");
        var b = await Create("휴지통");
        await Send("DELETE", "documents/" + b["id"], revision: b["revision"]!.ToString());
        var response = await Send("POST", "backups", status: 201);
        var id = Guid.Parse(response["id"]!.ToString());
        Assert.Equal(1, (int)response["documents"]!);
        Assert.Equal(1, (int)response["trash"]!);
        var source = new ArchiveSettings(root.FullName);
        var output = Directory.CreateTempSubdirectory("jasbyte-restore-");
        try
        {
            var restored = Path.Join(output.FullName, "recovered");
            Assert.Equal(0, await RestoreCli(id, restored));
            var data = new ArchiveSettings(restored);
            Assert.Single(new SqliteIndex(data).List());
            if (withImage) Assert.Equal(Pixel(), new ImageRepository(data).Get(image));
            foreach (var (path, _) in new MarkdownRepository(source).Files())
                Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(Path.Join(restored, Path.GetRelativePath(source.Root, path))));
            Assert.Equal(1, await RestoreCli(id, restored));
            var snapshot = Path.Join(source.Backups, id.ToString());
            string manifest = Path.Join(snapshot, "manifest.json");
            var text = File.ReadAllText(manifest);
            var bad = Path.Join(output.FullName, "rejected");
            if (withImage)
            {
                var path = Path.Join(snapshot, "vault", "jasbyte-images", $"{image}.png");
                File.Move(path, path + ".bak");
                Assert.Throws<ArchiveError>(() => Backups.Restore(source, id, bad));
                File.Move(path + ".bak", path);
                File.AppendAllText(path, "changed");
                Assert.Throws<ArchiveError>(() => Backups.Restore(source, id, bad));
                File.WriteAllBytes(path, Pixel());
            }
            File.WriteAllText(manifest, text.Replace("vault/notes/", "../"));
            Assert.Throws<ArchiveError>(() => Backups.Restore(source, id, bad));
            File.WriteAllText(manifest, text);
            File.AppendAllText(Path.Join(snapshot, "vault/notes/보존.md"), "changed");
            Assert.Throws<ArchiveError>(() => Backups.Restore(source, id, bad));
            Assert.False(Directory.Exists(bad));
            Assert.Equal(File.ReadAllBytes(Path.Join(Notes, "보존.md")), File.ReadAllBytes(Path.Join(data.Notes, "보존.md")));
        }
        finally { output.Delete(true); }
    }


    private async Task<int> RestoreCli(Guid snapshot, string destination)
    {
        var command = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, RedirectStandardOutput = true,
            ArgumentList = { typeof(LocalServer).Assembly.Location, "restore", "--snapshot",
                snapshot.ToString(), "--destination", destination }
        };
        command.Environment["ARCHIVE_DATA_DIR"] = root.FullName;
        command.Environment["APP_HOST"] = "127.0.0.1";
        command.Environment["APP_PORT"] = "8000";
        command.Environment["AI_ENABLED"] = "false";
        using var process = Process.Start(command)!;
        await process.WaitForExitAsync(Token);
        Assert.DoesNotContain(root.FullName, await process.StandardError.ReadToEndAsync(Token));
        return process.ExitCode;
    }

    [Fact]
    public async Task ValidExternalPropertiesKeepTheExactBodyAndByteLimit()
    {
        await Login();
        await Create("원본");
        var file = Path.Join(Notes, "원본.md");
        var original = Frontmatter.Read(File.ReadAllBytes(file));
        var yaml = $"---\nid: {original.Id}\nschema_version: 1\ntitle: '수정된 제목'\n" +
            "tags:\n  - CSharp\n  - Unity\ncategory: Game Development\ntype: devlog\n" +
            "ai_policy: local_only\nstatus: reviewed\nrelated_ids: []\n" +
            "created_at: 2026-01-02T03:04:05Z\nupdated_at: 2026-01-02T04:05:06Z\n---\n";
        var body = "가" + new string('a', 256 * 1024 - 3);
        var bytes = Encoding.UTF8.GetBytes(yaml.Replace("\n", "\r\n") + body);
        File.WriteAllBytes(file, bytes);
        await Send("POST", "index/rebuild");
        var detail = await Send("GET", $"documents/{original.Id}");
        Assert.Equal("수정된 제목", detail["title"]!.ToString());
        Assert.Equal(body, detail["body"]!.ToString());
        Assert.Equal(bytes, File.ReadAllBytes(file));
        Assert.Throws<ArchiveError>(() => Frontmatter.Read([..bytes, 0xff]));
    }

    [Fact]
    public async Task WindowsLinksCannotEnterTheArchive()
    {
        if (!OperatingSystem.IsWindows()) return;
        await Login();
        await Send("POST", "index/rebuild");
        var file = Path.Join(root.FullName, "outside.md");
        File.WriteAllText(file, "fixture-marker");
        var command = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false, CreateNoWindow = true,
            ArgumentList = { "-NonInteractive", "-NoProfile", "-Command",
                "$ErrorActionPreference='Stop'; " +
                "[void](New-Item -ItemType HardLink -Path $env:TEST_LINK -Target $env:TEST_TARGET)" }
        };
        command.Environment["TEST_LINK"] = Path.Join(Notes, "linked.md");
        command.Environment["TEST_TARGET"] = file;
        using var process = Process.Start(command)!;
        await process.WaitForExitAsync(Token);
        Assert.Equal(0, process.ExitCode);
        await Send("POST", "index/rebuild", status: 503);
        await Send("POST", "backups", status: 503);
        Assert.Equal("fixture-marker", File.ReadAllText(file));
    }

    [Fact]
    public void DataRootMustBeExternalAndExplicit()
    {
        Assert.Throws<ArchiveError>(() => new ArchiveSettings(null));
        Assert.Throws<ArchiveError>(() => new ArchiveSettings("relative"));
        Assert.Throws<ArchiveError>(() => new ArchiveSettings(AppContext.BaseDirectory));
    }
}
