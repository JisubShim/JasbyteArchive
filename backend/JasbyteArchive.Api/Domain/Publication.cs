namespace JasbyteArchive.Api.Domain;

internal sealed record PostText(string Title, string Body, string[] Tags)
{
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
internal sealed record Publication(int Format, Guid Id, Guid DraftId, List<ExportCopy> Exports);
internal sealed record SavedPublication(Publication Value, string Revision);
