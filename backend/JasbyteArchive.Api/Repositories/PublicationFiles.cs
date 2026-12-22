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
        var requests = new HashSet<Guid>();
        foreach (var path in Directory.EnumerateFileSystemEntries(Folder))
        {
            if (!snapshot && BlogFiles.IsTemp(path)) continue;
            var id = Fields.Id(Path.GetFileNameWithoutExtension(path));
            if (path != FilePath(id)) throw ArchiveError.Storage();
            var bytes = Read(path);
            var p = JsonSerializer.Deserialize<Publication>(bytes, Json) ?? throw ArchiveError.Storage();
            if (p.Id != id || p.Format != 1 || p.DraftId == Guid.Empty || !drafts.Add(p.DraftId) ||
                p.Exports.Count == 0) throw ArchiveError.Storage();
            foreach (var copy in p.Exports)
            {
                if (copy == null || copy.Id == Guid.Empty || !operations.Add(copy.Id) || copy.At == default ||
                    !DraftInput.ValidHash(copy.DraftRevision) || copy.ImageHashes.Any(h => h == null || !DraftInput.ValidHash(h)))
                    throw ArchiveError.Storage();
                Check(copy.Receipt);
                copy.Post.Validate();
            }
            entries.Add(new(p, Frontmatter.Revision(bytes)));
        }
        return entries;

        void Check(Receipt r)
        {
            if (r.RequestId == Guid.Empty || !requests.Add(r.RequestId) || !DraftInput.ValidHash(r.Digest))
                throw ArchiveError.Storage();
        }
    }

    public void Save(Publication entry, string? expected, CancellationToken token)
    {
        EnsureChild(EnsureChild(data.Root, "blog"), "publications");
        BlogFiles.Write(FilePath(entry.Id), JsonSerializer.SerializeToUtf8Bytes(entry, Json), expected, token);
    }
}
