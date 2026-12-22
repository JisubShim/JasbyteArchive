namespace JasbyteArchive.Api.Domain;

internal sealed record PostText(string Title, string Body, string[] Tags)
{
    public void ValidateFinal()
    {
        Validate();
        if (System.Text.RegularExpressions.Regex.IsMatch(Body, @"\[이미지\s+[0-9]+\s+삽입"))
            throw new ArchiveError(422, "IMAGE_MARKER", "게시한 본문에서 이미지 삽입 표식을 제거하세요.");
    }

    public void Validate()
    {
        if (Fields.Utf8.GetByteCount(Body) > 256 * 1024) throw ArchiveError.Large();
        if (string.IsNullOrWhiteSpace(Title) || Title.Any(char.IsControl) || Title.EnumerateRunes().Count() > 200 ||
            string.IsNullOrWhiteSpace(Body) || Body.Contains('\0') || Tags.Length > 20 ||
            Tags.Any(t => string.IsNullOrWhiteSpace(t) || t.Any(char.IsControl) || t.EnumerateRunes().Count() > 40))
            throw ArchiveError.Invalid();
    }
}

internal sealed record Receipt(Guid RequestId, string Digest);
internal sealed record ExportCopy(Guid Id, DateTimeOffset At, string DraftRevision, PostText Post,
    string[] ImageHashes, Receipt Receipt);
internal sealed record PostEvent(Guid Id, DateTimeOffset At, string Action, string Url,
    Guid? ExportId, PostText? Final, bool Replaced, Receipt Receipt);
internal sealed record PendingImport(string Url, string ContentHash, Receipt Receipt, PostText Post);
internal sealed record Publication(int Format, Guid Id, Guid? DraftId, List<ExportCopy> Exports,
    List<PostEvent> Events, Guid? NoteId = null, PendingImport? Pending = null);
internal sealed record SavedPublication(Publication Value, string Revision);
