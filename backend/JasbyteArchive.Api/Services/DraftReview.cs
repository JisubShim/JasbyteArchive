using System.Security.Cryptography;
using System.Text.Json;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;

namespace JasbyteArchive.Api.Services;

internal sealed record ReviewPreview(string Channel, PublicDraft? Public, string? ExpectedUrl,
    Guid[] ImageIds, List<Blocker> Issues, string? ReviewId = null, DateTimeOffset? ExpiresAt = null);
internal sealed record ConfirmReview(string Channel, string ReviewId, bool RightsChecked, bool SensitiveChecked);

internal sealed class DraftReview(TimeProvider clock)
{
    private sealed record Ticket(Guid Id, string Channel, string Revision, string Fingerprint, DateTimeOffset ExpiresAt);
    private readonly Dictionary<(string Session, string Key), Ticket> pending = [];

    public void EndSession(string session)
    {
        lock (pending)
            foreach (var key in pending.Keys.Where(k => k.Session == session).ToArray()) pending.Remove(key);
    }

    private static ReviewPreview Inspect(BlogService service, SavedDraft saved, string channel)
    {
        if (channel is not ("blog" or "velog")) throw ArchiveError.Invalid();
        var draft = saved.Draft;
        var pages = channel == "blog";
        var review = new ReviewContent(draft, pages);
        var output = review.Build();
        if (pages && service.SlugTaken(draft.Id, draft.Content.Slug))
            review.Block("글 주소 이름", "다른 원고가 사용하는 이름입니다.");
        foreach (var (index, state) in service.States(draft.Content.Sources).Index())
        {
            if (state.State != "active") review.Block($"출처 {index + 1}", state.State switch
            {
                "changed" => "변경된 원문을 읽고 출처 확인 후 저장하세요.",
                "reindex" or "invalid" => "기록 오류를 확인하고 재색인하세요.",
                _ => "출처를 복구하거나 교체하세요."
            });
        }
        try { service.VerifySelected(draft, review.ImageIds); }
        catch (ArchiveError) { review.Block("이미지", "원고 사본이 없거나 변경됐습니다. 다시 확인하세요."); }

        if (review.Issues.Count > 0) return new(channel, null, null, [], review.Issues);
        var url = pages ? $"https://jisubshim.github.io/posts/{draft.Content.Slug}/" : null;
        return new(channel, output, url, review.ImageIds.ToArray(), []);
    }

    private static string Fingerprint(ReviewPreview preview) =>
        Frontmatter.Revision(JsonSerializer.SerializeToUtf8Bytes(preview));

    public ReviewPreview Preview(BlogService service, Guid id, string revision, string channel, string session)
    {
        var preview = Inspect(service, service.Current(id, revision), channel);
        lock (pending)
        {
            var now = clock.GetUtcNow();
            foreach (var key in pending.Keys.Where(k => pending[k].ExpiresAt <= now ||
                k.Session == session && pending[k].Id == id).ToArray()) pending.Remove(key);
            if (preview.Public == null) return preview;
            var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            var expires = now.AddMinutes(10);
            if (pending.Count >= 512) pending.Remove(pending.Keys.First());
            pending[(session, token)] = new(id, channel, revision, Fingerprint(preview), expires);
            return preview with { ReviewId = token, ExpiresAt = expires };
        }
    }

    private static ArchiveError Expired() =>
        new(409, "REVIEW_EXPIRED", "내용이 달라졌거나 검토가 만료됐습니다. 다시 검토하세요.");

    // Called inside the archive write gate. No file or publishing permission is produced.
    public object Complete(BlogService service, Guid id, string revision, ConfirmReview input, string session)
    {
        if (!input.RightsChecked || !input.SensitiveChecked || !DraftInput.ValidHash(input.ReviewId) ||
            input.Channel is not ("blog" or "velog")) throw ArchiveError.Invalid();
        Ticket ticket;
        lock (pending)
        {
            if (!pending.Remove((session,input.ReviewId), out ticket!) || ticket.Id != id ||
                ticket.Channel != input.Channel || ticket.Revision != revision || clock.GetUtcNow() >= ticket.ExpiresAt)
                throw Expired();
        }
        var preview = Inspect(service, service.Current(id, revision), ticket.Channel);
        if (preview.Public == null || ticket.Fingerprint != Fingerprint(preview) || clock.GetUtcNow() >= ticket.ExpiresAt)
            throw Expired();
        return new { ticket.Channel, revision, reviewed_at = clock.GetUtcNow() };
    }
}
