using System.Text.Json;
using System.Text.Json.Nodes;
using JasbyteArchive.Api.Domain;
using static JasbyteArchive.Api.ArchiveSettings;

namespace JasbyteArchive.Api.Repositories;

internal sealed class BlogFiles(ArchiveSettings data)
{
    internal string Root => Path.Join(data.Root, "blog");
    private string Candidates => Path.Join(Root, "candidates.json");
    private string Drafts => Path.Join(Root, "drafts");
    private string DraftPath(Guid id) => Path.Join(Drafts, $"{id:D}.md");
    private static JsonSerializerOptions Json => DraftInput.Strict;

    public (Guid[] Ids, string Revision) ReadCandidates()
    {
        if (!Exists(Root, true) || !Exists(Candidates)) return ([], Frontmatter.Revision([]));
        var bytes = Read(Candidates);
        var file = JsonSerializer.Deserialize<CandidateFile>(bytes, Json) ?? throw ArchiveError.Storage();
        if (file.Format != 1 || file.Ids.Contains(Guid.Empty) || file.Ids.Distinct().Count() != file.Ids.Length)
            throw ArchiveError.Storage();
        return (file.Ids, Frontmatter.Revision(bytes));
    }

    public void SetCandidates(Guid[] ids, string expected, CancellationToken token)
    {
        EnsureChild(data.Root, "blog");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new CandidateFile(1, ids), Json);
        Write(Candidates, bytes, expected, token);
    }

    // JSON flow mappings are valid YAML. Only metadata goes before the Markdown delimiter.
    private static byte[] Encode(Draft draft)
    {
        var header = JsonSerializer.SerializeToNode(draft, Json)!;
        header["content"]!.AsObject().Remove("body");
        return Fields.Utf8.GetBytes("---\n" + header.ToJsonString() + "\n---\n" + draft.Content.Body);
    }

    public SavedDraft Get(Guid id)
    {
        var path = DraftPath(id);
        if (!Exists(Root, true) || !Exists(Drafts, true) || !Exists(path)) throw ArchiveError.Missing();
        var bytes = Read(path);
        var text = Fields.Utf8.GetString(bytes);
        var end = text.IndexOf("\n---\n", StringComparison.Ordinal);
        if (!text.StartsWith("---\n", StringComparison.Ordinal) || end < 5) throw ArchiveError.Storage();
        var header = JsonSerializer.Deserialize<JsonObject>(text[4..end], Json);
        if (header?["content"] is not JsonObject content || content.ContainsKey("body")) throw ArchiveError.Storage();
        content.Add("body", text[(end + 5)..]);
        var draft = header.Deserialize<Draft>(Json) ?? throw ArchiveError.Storage();
        if (draft.Format != 1 || draft.Id != id || id == Guid.Empty || draft.CreatedAt == default ||
            draft.UpdatedAt < draft.CreatedAt) throw ArchiveError.Storage();
        var normalized = draft.Content.Normalize();
        if (!draft.Content.Tags.SequenceEqual(normalized.Tags)) throw ArchiveError.Storage();
        return new(draft, Frontmatter.Revision(bytes));
    }

    public IEnumerable<SavedDraft> All(bool snapshot = false)
    {
        if (!Exists(Root, true) || !Exists(Drafts, true)) yield break;
        foreach (var path in Directory.EnumerateFileSystemEntries(Drafts))
        {
            if (!snapshot && IsTemp(path)) continue;
            var id = Fields.Id(Path.GetFileNameWithoutExtension(path));
            if (path != DraftPath(id)) throw ArchiveError.Storage();
            yield return Get(id);
        }
    }

    internal string Assets => Path.Join(Root, "assets");
    private string Folder(Guid draftId) => Path.Join(Assets, draftId.ToString("D"));
    private string ImagePath(Guid draftId, Guid id) => Path.Join(Folder(draftId), $"{id:D}.png");

    public byte[] Image(Guid draftId, Guid id)
    {
        var path = ImagePath(draftId, id);
        if (!Exists(Assets, true) || !Exists(Folder(draftId), true) || !Exists(path))
            throw new ArchiveError(404, "IMAGE_NOT_FOUND", "원고 이미지 사본을 찾을 수 없습니다.");
        if (new FileInfo(path).Length > ClipboardPng.MaxBytes) throw ClipboardPng.TooLarge();
        var bytes = Read(path);
        ClipboardPng.Validate(bytes);
        return bytes;
    }

    public void VerifyImages(Guid draftId, DraftImage[] images)
    {
        foreach (var image in images)
            if (Frontmatter.Revision(Image(draftId, image.Id)) != image.Hash)
                throw new ArchiveError(409, "IMAGE_CONFLICT", "원고 이미지가 변경됐습니다. 사본을 확인하세요.");
    }

    public object Upload(Guid draftId, Guid imageId, byte[] bytes, CancellationToken token)
    {
        ClipboardPng.Validate(bytes);
        EnsureChild(EnsureChild(Root, "assets"), draftId.ToString("D"));
        var path = ImagePath(draftId, imageId);
        if (!Exists(path)) Write(path, bytes, null, token);
        else if (!bytes.AsSpan().SequenceEqual(Image(draftId, imageId)))
            throw new ArchiveError(409, "IMAGE_CONFLICT", "다른 이미지가 이미 등록된 ID입니다.");
        return new { id = imageId, hash = Frontmatter.Revision(bytes) };
    }

    internal static bool IsTemp(string path)
    {
        var name = Path.GetFileName(path);
        return name.Length == 37 && name[0] == '.' && name.EndsWith(".tmp", StringComparison.Ordinal)
            && Guid.TryParseExact(name[1..33], "N", out _) && Exists(path);
    }

    public SavedDraft Save(Draft draft, string? expected, CancellationToken token)
    {
        EnsureChild(EnsureChild(data.Root, "blog"), "drafts");
        var bytes = Encode(draft);
        Write(DraftPath(draft.Id), bytes, expected, token);
        return new(draft, Frontmatter.Revision(bytes));
    }

    internal static void Write(string path, byte[] bytes, string? expected, CancellationToken token)
    {
        var folder = Path.GetDirectoryName(path)!;
        var temp = Path.Join(folder, $".{Guid.NewGuid():N}.tmp");
        bool owned = false;
        try
        {
            RequireDirectory(folder);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                owned = true;
                stream.Write(bytes);
                stream.Flush(true);
            }
            if (!bytes.AsSpan().SequenceEqual(Read(temp))) throw ArchiveError.Storage();
            bool present = Exists(path);
            if (expected == null ? present : expected != Frontmatter.Revision(present ? Read(path) : []))
                throw ArchiveError.Conflict();
            token.ThrowIfCancellationRequested();
            if (present) File.Replace(temp, path, null);
            else File.Move(temp, path);
            owned = false;
        }
        finally
        {
            if (owned && Exists(temp)) File.Delete(temp);
        }
    }

    // Only paths derived from validated local IDs enter the snapshot.
    internal IEnumerable<SnapshotFile> Inspect(bool snapshot)
    {
        if (!Exists(Root, true)) yield break;
        var publications = new PublicationFiles(data);
        foreach (var child in Directory.EnumerateFileSystemEntries(Root))
        {
            if (!snapshot && IsTemp(child)) continue;
            if (child != Candidates && child != Drafts && child != Assets && child != publications.Folder) throw ArchiveError.Invalid();
        }
        if (Exists(Candidates))
            yield return new("blog/candidates.json", ReadCandidates().Revision);

        var ids = new HashSet<Guid>();
        var slugs = new HashSet<string>();
        foreach (var saved in All(snapshot))
        {
            var draft = saved.Draft;
            if (!ids.Add(draft.Id) || draft.Content.Slug != "" && !slugs.Add(draft.Content.Slug))
                throw ArchiveError.Invalid();
            VerifyImages(draft.Id, draft.Content.Images);
            yield return new($"blog/drafts/{draft.Id:D}.md", saved.Revision);
        }
        foreach (var item in publications.ReadAll(snapshot))
        {
            if (item.Value.DraftId is Guid draftId && !ids.Contains(draftId)) throw ArchiveError.Storage();
            yield return new($"blog/publications/{item.Value.Id:D}.json", item.Revision);
        }
        if (!Exists(Assets, true)) yield break;
        foreach (var folder in Directory.EnumerateFileSystemEntries(Assets))
        {
            var draftId = Fields.Id(Path.GetFileName(folder));
            if (!ids.Contains(draftId) || folder != Folder(draftId)) throw ArchiveError.Invalid();
            RequireDirectory(folder);
            foreach (var path in Directory.EnumerateFileSystemEntries(folder))
            {
                if (!snapshot && IsTemp(path)) continue;
                var imageId = Fields.Id(Path.GetFileNameWithoutExtension(path));
                if (path != ImagePath(draftId, imageId)) throw ArchiveError.Invalid();
                var bytes = Image(draftId, imageId);
                yield return new($"blog/assets/{draftId:D}/{imageId:D}.png", Frontmatter.Revision(bytes));
            }
        }
    }

    public void CopyTo(ArchiveSettings target, CancellationToken token)
    {
        foreach (var file in Inspect(false))
        {
            token.ThrowIfCancellationRequested();
            var bytes = Read(Path.Join(data.Root, file.Path));
            if (Frontmatter.Revision(bytes) != file.Sha256) throw ArchiveError.Conflict("SNAPSHOT_CHANGED");
            var parts = file.Path.Split('/');
            var folder = target.Root;
            foreach (var part in parts[..^1]) folder = EnsureChild(folder, part);
            CreateFile(Path.Join(folder, parts[^1]), bytes);
        }
    }
}
