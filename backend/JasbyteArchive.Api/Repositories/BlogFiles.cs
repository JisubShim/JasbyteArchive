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

    public IEnumerable<SavedDraft> All()
    {
        if (!Exists(Root, true) || !Exists(Drafts, true)) yield break;
        foreach (var path in Directory.EnumerateFileSystemEntries(Drafts))
        {
            if (IsTemp(path)) continue;
            var id = Fields.Id(Path.GetFileNameWithoutExtension(path));
            if (path != DraftPath(id)) throw ArchiveError.Storage();
            yield return Get(id);
        }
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
}
