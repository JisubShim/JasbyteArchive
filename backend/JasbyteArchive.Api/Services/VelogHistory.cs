using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using static JasbyteArchive.Api.Repositories.PublicationFiles;

namespace JasbyteArchive.Api.Services;

internal sealed record ConfirmPost(string Action, Guid RequestId, bool Verified, Guid? ExportId = null,
    string? Url = null, bool? Same = null, PostText? Final = null, bool Replaced = false, bool ChangeUrl = false);

internal sealed partial class VelogService
{
    private static SavedPublication? ByUrl(List<SavedPublication> all, string url) =>
        all.SingleOrDefault(x => x.Value.Pending?.Url == url || x.Value.Events.Any(e => e.Url == url));

    private static object Describe(BlogService service, SavedPublication entry, bool detail)
    {
        var p = entry.Value;
        var latest = p.Events.LastOrDefault();
        var basis = p.Events.LastOrDefault(e => e.ExportId != null);
        var copy = p.Exports.SingleOrDefault(x => x.Id == basis?.ExportId);
        var newest = p.Exports.LastOrDefault();
        bool changed = false, sourceIssue = false;
        PostText? current = null;
        string? draftRevision = null;
        if (p.DraftId is Guid draftId)
        {
            var saved = service.Current(draftId);
            draftRevision = saved.Revision;
            var content = saved.Draft.Content;
            sourceIssue = service.States(content.Sources).Any(s => s.State != "active");
            var review = new ReviewContent(saved.Draft, true);
            var output = review.Build();
            current = new(output.Title, output.Body, output.Tags);
            if (copy != null)
            {
                changed = Digest(current) != Digest(copy.Post) || review.Issues.Count != 0;
                if (!changed && review.ImageIds.Count > 0)
                {
                    try
                    {
                        service.VerifySelected(saved.Draft,review.ImageIds);
                        changed = !review.ImageIds.Select(image => Frontmatter.Revision(
                            ClipboardPng.PublicCopy(service.Image(draftId,image)))).SequenceEqual(copy.ImageHashes);
                    }
                    catch (ArchiveError) { changed = true; }
                }
            }
        }
        var actual = p.Events.LastOrDefault(e => e.Action != "withdraw");
        return new
        {
            p.Id, p.DraftId, p.NoteId, entry.Revision,
            note = p.NoteId is Guid noteId ? service.Source(noteId) : null,
            pending = p.Pending != null, recovery = detail ? p.Pending?.Post : null, draftRevision, changed, sourceIssue,
            title = p.Pending?.Post.Title ?? actual?.Final?.Title ?? copy?.Post.Title ?? newest?.Post.Title,
            status = latest?.Action ?? "unpublished", url = latest?.Url ?? p.Pending?.Url, confirmedAt = latest?.At,
            prepared = newest != null && newest.Id != copy?.Id,
            current = detail ? current : null,
            exports = detail ? p.Exports.Select(x => new { x.Id, x.At, x.Post, images = x.ImageHashes.Length }) : null,
            events = detail ? p.Events.Select(x => new { x.Id, x.Action, x.At, x.Url, x.ExportId, x.Final, x.Replaced }) : null
        };
    }

    public static object History(BlogService service, Guid? id = null)
    {
        var entries = new PublicationFiles(service.Settings).ReadAll();
        if (id != null) return Describe(service, entries.SingleOrDefault(e => e.Value.Id == id)
            ?? throw ArchiveError.Missing(), true);
        return new { items = entries.Select(e => Describe(service, e, false)).ToArray() };
    }

    public object Confirm(BlogService service, Guid id, string revision, ConfirmPost input, CancellationToken token)
    {
        if (!input.Verified) throw ArchiveError.Invalid();
        var files = new PublicationFiles(service.Settings);
        var all = files.ReadAll();
        var receipt = new Receipt(input.RequestId, Digest(new { operation = "confirm", id, revision, input }));
        if (Replay(all, receipt) is { } replay) return replay;
        var entry = all.SingleOrDefault(e => e.Value.Id == id) ?? throw ArchiveError.Missing();
        if (entry.Revision != revision) throw ArchiveError.Conflict();
        var p = entry.Value;
        var last = p.Events.LastOrDefault();
        var active = last != null && last.Action != "withdraw";
        string url;
        if (input.Action == "withdraw")
        {
            if (!active || input.ExportId != null || input.Final != null || input.Same != null ||
                input.Url != null || input.ChangeUrl || input.Replaced) throw ArchiveError.Invalid();
            url = last!.Url;
        }
        else
        {
            if (input.Action != (active ? "update" : "publish") || input.Url == null ||
                input.Same == null || input.Same.Value != (input.Final == null)) throw ArchiveError.Invalid();
            if (p.DraftId != null)
            {
                var copy = p.Exports.SingleOrDefault(x => x.Id == input.ExportId) ?? throw ArchiveError.Invalid();
                if (copy.ImageHashes.Length > 0 && !input.Replaced)
                    throw new ArchiveError(422, "REPLACE_IMAGES", "이미지 업로드 후 표식을 지웠는지 확인하세요.");
            }
            else if (p.Pending != null || input.ExportId != null || input.Replaced || input.Final == null)
                throw ArchiveError.Invalid();
            input.Final?.ValidateFinal();
            url = VelogAddress.Normalize(input.Url);
            if (last != null && last.Url != url && !input.ChangeUrl)
                throw new ArchiveError(409, "URL_CHANGED", "글 주소 변경을 확인하세요.");
            if (ByUrl(all,url) is { } owner && owner.Value.Id != id)
                throw new ArchiveError(409, "URL_TAKEN", "이미 연결된 글입니다. 작업실에서 기존 게시 이력을 확인하세요.");
        }
        var item = new PostEvent(Guid.NewGuid(),clock.GetUtcNow(),input.Action,url,input.ExportId,
            input.Final,input.Replaced,receipt);
        p.Events.Add(item);
        files.Save(p,revision,token);
        return new { publication_id = id, event_id = item.Id };
    }
}
