using System.Security.Cryptography;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using static JasbyteArchive.Api.Repositories.PublicationFiles;

namespace JasbyteArchive.Api.Services;

internal sealed record ExportInput(string PrepareId, Guid RequestId, bool RightsChecked, bool SensitiveChecked);

internal sealed partial class VelogService(TimeProvider clock)
{
    private sealed record Ticket(string Purpose, Guid Target, string Revision, string Digest, DateTimeOffset ExpiresAt);
    private readonly Dictionary<(string Session, string Key), Ticket> tickets = [];

    public void EndSession(string session)
    {
        lock (tickets)
            foreach (var key in tickets.Keys.Where(k => k.Session == session).ToArray()) tickets.Remove(key);
    }

    private (string Key, DateTimeOffset Expires) Issue(string session, string purpose, Guid target,
        string revision, string digest, string? key = null)
    {
        lock (tickets)
        {
            var now = clock.GetUtcNow();
            foreach (var expired in tickets.Keys.Where(k => tickets[k].ExpiresAt <= now).ToArray()) tickets.Remove(expired);
            if (tickets.Count >= 512) tickets.Remove(tickets.Keys.First());
            key ??= Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            tickets[(session, key)] = new(purpose, target, revision, digest, now.AddMinutes(10));
            return (key, now.AddMinutes(10));
        }
    }

    private static ArchiveError Expired() =>
        new(409, "PREVIEW_EXPIRED", "확인이 만료됐거나 내용이 달라졌습니다. 다시 확인하세요.");

    private Ticket Require(string session, string key, string purpose, Guid target, bool consume)
    {
        lock (tickets)
        {
            if (!tickets.TryGetValue((session,key), out var ticket) || ticket.Purpose != purpose ||
                ticket.Target != target || ticket.ExpiresAt <= clock.GetUtcNow()) throw Expired();
            if (consume) tickets.Remove((session,key));
            return ticket;
        }
    }

    private static object? Replay(List<SavedPublication> all, Receipt receipt)
    {
        if (receipt.RequestId == Guid.Empty) throw ArchiveError.Invalid();
        foreach (var p in all.Select(item => item.Value))
        {
            if (p.Pending?.Receipt.RequestId == receipt.RequestId) throw Expired();
            foreach (var item in p.Events.Where(x => x.Receipt.RequestId == receipt.RequestId))
            {
                if (item.Receipt != receipt) throw ArchiveError.Conflict();
                return new { publication_id = p.Id, event_id = item.Id, replayed = true };
            }
            foreach (var copy in p.Exports.Where(x => x.Receipt.RequestId == receipt.RequestId))
            {
                if (copy.Receipt != receipt) throw ArchiveError.Conflict();
                return new { publication_id = p.Id, export_id = copy.Id, replayed = true };
            }
        }
        return null;
    }

    private sealed record Review(ReviewPreview Preview, string[] Hashes)
    {
        public string Fingerprint => Digest(new { Preview, Hashes });
    }

    private static byte[] ConvertSelected(BlogService service, Draft draft, Guid image)
    {
        var bytes = service.Image(draft.Id, image);
        if (Frontmatter.Revision(bytes) != draft.Content.Images.Single(i => i.Id == image).Hash)
            throw Expired();
        return ClipboardPng.PublicCopy(bytes);
    }

    private static Review Inspect(BlogService service, Guid id, string revision)
    {
        var saved = service.Current(id, revision);
        var preview = DraftReview.Inspect(service, saved, "velog", export:true);
        if (preview.Public == null) return new(preview, []);
        if (Fields.Utf8.GetByteCount(preview.Public.Body) > 256 * 1024) throw ArchiveError.Large();
        var hashes = preview.ImageIds.Select(image =>
            Frontmatter.Revision(ConvertSelected(service, saved.Draft, image))).ToArray();
        return new(preview, hashes);
    }

    public object Prepare(BlogService service, Guid id, string revision, string session)
    {
        var review = Inspect(service, id, revision);
        if (review.Preview.Public == null) return review.Preview;
        var ticket = Issue(session, "prepare", id, revision, review.Fingerprint);
        return new { review.Preview.Public, review.Preview.ImageIds, review.Preview.Issues,
            prepare_id = ticket.Key, expires_at = ticket.Expires };
    }

    public object Export(BlogService service, Guid id, string revision, string session, ExportInput input, CancellationToken token)
    {
        if (!input.RightsChecked || !input.SensitiveChecked || !DraftInput.ValidHash(input.PrepareId))
            throw ArchiveError.Invalid();
        var files = new PublicationFiles(service.Settings);
        var all = files.ReadAll();
        var receipt = new Receipt(input.RequestId, Digest(new { operation = "export", id, revision, input }));
        if (Replay(all, receipt) is { } replay) return replay;
        var ticket = Require(session, input.PrepareId, "prepare", id, true);
        if (ticket.Revision != revision) throw Expired();
        var review = Inspect(service, id, revision);
        if (ticket.Digest != review.Fingerprint || ticket.ExpiresAt <= clock.GetUtcNow() ||
            review.Preview.Public is not { } output) throw Expired();
        var previous = all.SingleOrDefault(x => x.Value.DraftId == id);
        var entry = previous?.Value ?? new Publication(1, Guid.NewGuid(), id, [], []);
        var copy = new ExportCopy(Guid.NewGuid(), clock.GetUtcNow(), revision,
            new(output.Title, output.Body, output.Tags), review.Hashes, receipt);
        entry.Exports.Add(copy);
        files.Save(entry, previous?.Revision, token);
        var grant = Issue(session, "download", id, revision, ticket.Digest, copy.Id.ToString());
        return new { publication_id = entry.Id, export_id = copy.Id, output, expires_at = grant.Expires };
    }

    public byte[] Download(BlogService service, Guid id, string session, Guid exportId, int number)
    {
        var ticket = Require(session, exportId.ToString(), "download", id, false);
        var copy = new PublicationFiles(service.Settings).ReadAll().SingleOrDefault(e => e.Value.DraftId == id)
            ?.Value.Exports.SingleOrDefault(e => e.Id == exportId);
        if (copy == null || copy.DraftRevision != ticket.Revision) throw Expired();
        if (number < 1 || number > copy.ImageHashes.Length) throw ArchiveError.Missing();
        var saved = service.Current(id, ticket.Revision);
        // Inspect checks every selected source file, including images other than the requested one.
        var preview = DraftReview.Inspect(service, saved, "velog", export:true);
        if (preview.Public == null || preview.ImageIds.Length != copy.ImageHashes.Length ||
            new Review(preview, copy.ImageHashes).Fingerprint != ticket.Digest) throw Expired();

        var index = number - 1;
        var png = ConvertSelected(service, saved.Draft, preview.ImageIds[index]);
        if (Frontmatter.Revision(png) != copy.ImageHashes[index] || ticket.ExpiresAt <= clock.GetUtcNow())
            throw Expired();
        return png;
    }
}
