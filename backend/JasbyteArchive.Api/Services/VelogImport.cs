using System.Net;
using System.Text.RegularExpressions;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using static JasbyteArchive.Api.Repositories.PublicationFiles;

namespace JasbyteArchive.Api.Services;

internal sealed record OwnPost(string Url, string Title, string Body, bool OwnerChecked)
{
    internal PostText Content()
    {
        if (!OwnerChecked) throw ArchiveError.Invalid();
        var post = new PostText(Title.Trim(), Body.ReplaceLineEndings("\n"), []);
        post.ValidateFinal();
        string decoded = WebUtility.HtmlDecode(Uri.UnescapeDataString(post.Body));
        if (Regex.IsMatch(decoded, @"jasbyte-images|(?:\.\./|/api/v1/|/notes/|assets/)|\[\[|(?:obsidian|file|vscode):",
            RegexOptions.IgnoreCase | RegexOptions.NonBacktracking))
            throw new ArchiveError(422, "LOCAL_REFERENCE", "기존 글의 내부 링크와 로컬 이미지 경로를 제거하세요.");
        return post;
    }
}

internal sealed record ImportInput(OwnPost Article, string PreviewId, Guid RequestId, string Mode,
    Guid? NoteId = null, string? NoteRevision = null, bool KeepChanges = false);

internal sealed partial class VelogService
{
    private static string EmptyRevision => Frontmatter.Revision([]);

    public object PreviewImport(BlogService service, OwnPost article, string session)
    {
        var url = VelogAddress.Normalize(article.Url);
        var post = article.Content();
        var existing = ByUrl(new PublicationFiles(service.Settings).ReadAll(),url);
        var history = existing?.Value;
        var revision = existing?.Revision ?? EmptyRevision;
        var note = history?.NoteId is Guid id ? service.Source(id) : null;
        var previous = history?.Events.LastOrDefault(e => e.Action != "withdraw");
        var final = previous?.Final ?? history?.Exports.SingleOrDefault(x => x.Id == previous?.ExportId)?.Post;
        var changed = history?.Pending is { } work && note?.State == "active" &&
            Digest(new PostText(note.Title!,new MarkdownRepository(service.Settings).Scan().Find(note.Id).Note.Fields.Body,[]))
                != work.ContentHash;
        var ticket = Issue(session,"import",history?.Id ?? Guid.Empty,revision,Digest(new { url, post, note }));
        return new { revision, url, changed, post, previous = final, note, publication_id = history?.Id,
            draft_id = history?.DraftId, pending = history?.Pending != null,
            preview_id = ticket.Key, expires_at = ticket.Expires };
    }

    public object Import(BlogService service, string revision, string session, ImportInput input,
        CancellationToken token)
    {
        if (!DraftInput.ValidHash(input.PreviewId)) throw ArchiveError.Invalid();
        var url = VelogAddress.Normalize(input.Article.Url);
        var post = input.Article.Content();
        var files = new PublicationFiles(service.Settings);
        var all = files.ReadAll();
        var existing = ByUrl(all,url);
        var receipt = new Receipt(input.RequestId, Digest(new { operation = "import", revision, input }));
        if (Replay(all, receipt) is { } replay) return replay;
        var p = existing?.Value;
        if (p?.DraftId != null || (existing?.Revision ?? EmptyRevision) != revision) throw Expired();
        var note = p?.NoteId is Guid id ? service.Source(id) : null;
        var ticket = Require(session,input.PreviewId,"import",p?.Id ?? Guid.Empty,true);
        if (ticket.Revision != revision || ticket.Digest != Digest(new { url, post, note })) throw Expired();

        string? expected = existing?.Revision;
        string? indexState = null;
        if (input.Mode == "link")
        {
            if (p != null || input.NoteId is not Guid target || target == Guid.Empty ||
                input.NoteRevision == null || !DraftInput.ValidHash(input.NoteRevision)) throw ArchiveError.Invalid();
            if (service.Source(target,input.NoteRevision).State != "active") throw ArchiveError.Conflict();
            p = new(1,Guid.NewGuid(),null,[],[],target);
        }
        else
        {
            if (input.NoteId != null || input.NoteRevision != null) throw ArchiveError.Invalid();
            if (input.Mode == "new" && p == null)
            {
                var pending = new PendingImport(url, Digest(post), receipt, post);
                p = new(1,Guid.NewGuid(),null,[],[],Guid.NewGuid(),pending);
                expected = files.Save(p,null,token);
            }
            else if (p == null || input.Mode != (p.Pending == null ? "refresh" : "resume"))
                throw ArchiveError.Invalid();

            if (p.Pending is { } work)
            {
                if (work.ContentHash != Digest(post))
                    throw new ArchiveError(409,"IMPORT_MISMATCH","이전에 저장을 시작한 제목과 본문으로 다시 확인하세요.");
                var key = p.NoteId!.Value;
                var inventory = new MarkdownRepository(service.Settings).Scan();
                if (inventory.Entries.TryGetValue(key,out var entry))
                {
                    if (entry.InTrash || entry.Note.Fields.Status == "archived" ||
                        inventory.Issues.Any(i=>i.Id == key)) throw ArchiveError.Conflict();
                    var current = new PostText(entry.Note.Fields.Title,entry.Note.Fields.Body,[]);
                    if (Digest(current) != work.ContentHash && (!input.KeepChanges || note?.State != "active")) throw ArchiveError.Conflict();
                    indexState = note?.State == "active" ? "ready" : "dirty";
                }
                else
                {
                    var fields = new Fields(post.Title,"Inbox",[],"knowledge","inbox","local_only",[],post.Body);
                    indexState = new ArchiveService(service.Settings).Save(fields,null,null,token,key).IndexState;
                }
                p = p with { Pending = null };
            }
            else if (note?.State != "active" || p.Events.Last().Url != url) throw ArchiveError.Conflict();
        }

        var last = p.Events.LastOrDefault();
        if (last != null && last.Action != "withdraw" && Digest(last.Final!) == Digest(post))
            return new { publication_id = p.Id, p.NoteId, unchanged = true };
        var action = last == null || last.Action == "withdraw" ? "publish" : "update";
        p.Events.Add(new(Guid.NewGuid(),clock.GetUtcNow(),action,url,null,post,false,receipt));
        try { files.Save(p,expected,token); }
        catch (Exception ex) when (indexState != null && ex is IOException or UnauthorizedAccessException or ArchiveError)
        {
            throw new ArchiveError(503,"IMPORT_PENDING",
                "기록은 저장됐습니다. 같은 글을 다시 확인해 연결만 마치세요. 색인 상태도 확인하세요.");
        }
        return new { publication_id = p.Id, p.NoteId, indexState };
    }
}
