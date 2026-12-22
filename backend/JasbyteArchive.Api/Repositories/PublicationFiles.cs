using System.Text.Json;
using JasbyteArchive.Api.Domain;
using static JasbyteArchive.Api.ArchiveSettings;

namespace JasbyteArchive.Api.Repositories;

internal sealed class PublicationFiles(ArchiveSettings data)
{
    private string Root => Path.Join(data.Root, "blog");
    internal string Folder => Path.Join(Root, "publications");
    private string FilePath(Guid id) => Path.Join(Folder, $"{id:D}.json");
    private static JsonSerializerOptions Json => DraftInput.Strict;
    public static string Digest(object value) => Frontmatter.Revision(JsonSerializer.SerializeToUtf8Bytes(value, Json));

    public List<SavedPublication> ReadAll(bool snapshot = false)
    {
        var entries = new List<SavedPublication>();
        if (!Exists(Root, true) || !Exists(Folder, true)) return entries;
        var drafts = new HashSet<Guid>();
        var operations = new HashSet<Guid>();
        var owners = new Dictionary<string, Guid>();
        var requests = new HashSet<Guid>();
        foreach (var path in Directory.EnumerateFileSystemEntries(Folder))
        {
            if (!snapshot && BlogFiles.IsTemp(path)) continue;
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "D", out var id) ||
                id == Guid.Empty || path != FilePath(id)) throw Corrupt(null);
            var bytes = Read(path);
            try { Validate(id, bytes); }
            catch (Exception error) when (error is JsonException or ArchiveError or FormatException or ArgumentException)
            {
                throw Corrupt(id);
            }
        }
        return entries;

        static ArchiveError Corrupt(Guid? id) => new(503, "PUBLICATION_CORRUPT",
            $"게시 이력 파일을 검증할 수 없습니다. 원본을 보존하고 설정의 복구 안내를 확인하세요. {id:D}".TrimEnd());

        void Validate(Guid id, byte[] bytes)
        {
            var p = JsonSerializer.Deserialize<Publication>(bytes, Json) ?? throw ArchiveError.Storage();
            if (p.Id != id || p.Format != 1) throw ArchiveError.Storage();
            if (p.DraftId is Guid draftId)
            {
                if (draftId == Guid.Empty || !drafts.Add(draftId) || p.Exports.Count == 0 ||
                    p.NoteId != null || p.Pending != null) throw ArchiveError.Storage();
            }
            else if (p.NoteId == null || p.NoteId == Guid.Empty || p.Exports.Count > 0 ||
                (p.Pending == null) != (p.Events.Count > 0)) throw ArchiveError.Storage();
            if (p.Pending is { } work)
            {
                Check(work.Receipt);
                if (VelogAddress.Normalize(work.Url) != work.Url || !owners.TryAdd(work.Url,id) ||
                    Digest(work.Post) != work.ContentHash) throw ArchiveError.Storage();
                work.Post.ValidateFinal();
            }
            foreach (var copy in p.Exports)
            {
                if (copy == null || copy.Id == Guid.Empty || !operations.Add(copy.Id) || copy.At == default ||
                    !DraftInput.ValidHash(copy.DraftRevision) || copy.ImageHashes.Any(h => h == null || !DraftInput.ValidHash(h)))
                    throw ArchiveError.Storage();
                Check(copy.Receipt);
                copy.Post.Validate();
            }
            PostEvent? last = null;
            foreach (var item in p.Events)
            {
                if (item == null || item.Id == Guid.Empty || !operations.Add(item.Id) || item.At == default ||
                    VelogAddress.Normalize(item.Url) != item.Url ||
                    owners.TryGetValue(item.Url, out var owner) && owner != id) throw ArchiveError.Storage();
                owners[item.Url] = id;
                Check(item.Receipt);
                bool active = last != null && last.Action != "withdraw";
                if (item.Action == "withdraw")
                {
                    if (!active || last!.Url != item.Url || item.ExportId != null || item.Final != null || item.Replaced)
                        throw ArchiveError.Storage();
                }
                else
                {
                    var copy = p.Exports.SingleOrDefault(x => x.Id == item.ExportId);
                    if (item.Action != (active ? "update" : "publish")) throw ArchiveError.Storage();
                    if (p.DraftId != null)
                    {
                        if (copy == null || copy.ImageHashes.Length > 0 && !item.Replaced) throw ArchiveError.Storage();
                    }
                    else if (item.ExportId != null || item.Replaced || item.Final == null) throw ArchiveError.Storage();
                    item.Final?.ValidateFinal();
                }
                last = item;
            }
            entries.Add(new(p, Frontmatter.Revision(bytes)));
        }

        void Check(Receipt r)
        {
            if (r.RequestId == Guid.Empty || !requests.Add(r.RequestId) || !DraftInput.ValidHash(r.Digest))
                throw ArchiveError.Storage();
        }
    }

    public string Save(Publication entry, string? expected, CancellationToken token)
    {
        EnsureChild(EnsureChild(data.Root, "blog"), "publications");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(entry, Json);
        BlogFiles.Write(FilePath(entry.Id), bytes, expected, token);
        return Frontmatter.Revision(bytes);
    }
}
