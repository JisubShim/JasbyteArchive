using System.Text.Json;
using System.Text.Json.Serialization;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Services;
using static JasbyteArchive.Api.ArchiveSettings;

namespace JasbyteArchive.Api.Repositories;

internal sealed record SnapshotFile(string Path, string Sha256);
internal sealed record Snapshot(Guid Id, DateTimeOffset CreatedAt, int Documents, int Trash,
    bool NeedsReview, SnapshotFile[] Files);

internal static class Backups
{
    private const string Manifest = "manifest.json";
    private sealed record VersionedSnapshot(Guid Id, DateTimeOffset CreatedAt, int Documents, int Trash,
        bool NeedsReview, SnapshotFile[] Files, int FormatVersion, bool OrganizationPresent, int OrganizationSchema);

    private static Snapshot ParseManifest(byte[] bytes, int schema)
    {
        using var doc = JsonDocument.Parse(bytes);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) throw ArchiveError.Invalid();
        if (!doc.RootElement.TryGetProperty("format_version", out _))
        {
            var legacy = JsonSerializer.Deserialize<Snapshot>(bytes, Options) ?? throw ArchiveError.Invalid();
            if (schema != 0 || legacy.Files.Any(f => f is null || f.Path == OrganizationRepository.Relative))
                throw ArchiveError.Invalid();
            return legacy;
        }
        var current = JsonSerializer.Deserialize<VersionedSnapshot>(bytes, Options) ?? throw ArchiveError.Invalid();
        if (current.FormatVersion != (schema == 2 ? 3 : 2) || current.OrganizationSchema != schema ||
            current.OrganizationPresent != (schema != 0) ||
            current.Files.Any(f => f is null) ||
            current.OrganizationPresent != current.Files.Any(f => f.Path == OrganizationRepository.Relative))
            throw ArchiveError.Invalid();
        return new(current.Id, current.CreatedAt, current.Documents, current.Trash, current.NeedsReview, current.Files);
    }

    private static IEnumerable<SnapshotFile> OrganizationFiles(ArchiveSettings data)
    {
        var file = new OrganizationRepository(data).Load();
        if (file.Present) yield return new(OrganizationRepository.Relative, file.Revision);
    }
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        WriteIndented = true
    };

    // manifest 경로를 파일 API에 넘기지 않고 실제 디렉터리에서 찾은 목록과 대조한다.
    internal static SnapshotFile[] Inspect(ArchiveSettings data, bool snapshot = false, bool notesOnly = false)
    {
        if (snapshot)
        {
            RequireDirectory(data.Root);
            foreach (var child in Directory.EnumerateFileSystemEntries(data.Root))
                if (Path.GetFileName(child) is not ("vault" or "trash" or "blog" or "organization" or Manifest))
                    throw ArchiveError.Invalid();

            var vault = Path.Join(data.Root, "vault");
            RequireDirectory(vault);
            if (Directory.EnumerateFileSystemEntries(vault).Any(p => Path.GetFileName(p) is not ("notes" or "jasbyte-images")))
                throw ArchiveError.Invalid();
            RequireDirectory(data.Notes);
            if (Directory.EnumerateFileSystemEntries(data.Notes)
                .Any(p => !p.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || !Exists(p)))
                throw ArchiveError.Invalid();
        }
        var images = new ImageRepository(data);
        var imageFiles = images.Ids().Select(id => new SnapshotFile(
            $"vault/jasbyte-images/{id:D}.png", Frontmatter.Revision(images.Get(id))));
        return new MarkdownRepository(data).Files()
            .Select(f => new SnapshotFile(Path.GetRelativePath(data.Root, f.Path).Replace('\\', '/'),
                Frontmatter.Revision(Read(f.Path))))
            .Concat(imageFiles)
            .Concat(notesOnly ? [] : OrganizationFiles(data))
            .Concat(notesOnly ? [] : new BlogFiles(data).Inspect(snapshot))
            .OrderBy(f => f.Path, StringComparer.Ordinal).ToArray();
    }

    internal static void Copy(ArchiveSettings source, ArchiveSettings target, SnapshotFile[] inventory,
        CancellationToken token, bool notesOnly = false)
    {
        foreach (var (path, trashId) in new MarkdownRepository(source).Files())
        {
            token.ThrowIfCancellationRequested();
            var directory = trashId.HasValue ? EnsureChild(target.Trash, trashId.Value.ToString("D")) : target.Notes;
            CreateFile(Path.Join(directory, Path.GetFileName(path)), Read(path));
        }
        var images = new ImageRepository(source);
        var output = new ImageRepository(target);
        foreach (var id in images.Ids())
        {
            token.ThrowIfCancellationRequested();
            output.Save(id, images.Get(id), token);
        }
        if (!notesOnly)
        {
            new BlogFiles(source).CopyTo(target, token);
            var organization = new OrganizationRepository(source).Load();
            if (organization.Present)
            {
                EnsureChild(target.Root, "organization");
                CreateFile(Path.Join(target.Root, OrganizationRepository.Relative), organization.Bytes);
            }
        }
        if (!inventory.SequenceEqual(Inspect(source, notesOnly: notesOnly)) ||
            !inventory.SequenceEqual(Inspect(target, notesOnly: notesOnly)))
            throw ArchiveError.Conflict("SNAPSHOT_CHANGED");
    }

    private static ArchiveSettings Stage(string parent)
    {
        var name = $".partial-{Guid.NewGuid():N}";
        var path = Path.Join(parent, name);
        if (Exists(path, directory: true)) throw ArchiveError.Conflict();
        var data = new ArchiveSettings(EnsureChild(parent, name));
        EnsureChild(data.Root, "vault");
        EnsureChild(Path.Join(data.Root, "vault"), "notes");
        EnsureChild(data.Root, "trash");
        return data;
    }

    public static object Create(ArchiveSettings source, CancellationToken token)
    {
        var parent = EnsureChild(source.Root, "backups");
        var files = Inspect(source);
        var checkedSource = new ArchiveService(source).Rebuild();
        var stage = Stage(parent);
        Copy(source, stage, files, token);
        var notes = files.Count(f => f.Path.StartsWith("vault/notes/", StringComparison.Ordinal));
        var trash = files.Count(f => f.Path.StartsWith("trash/", StringComparison.Ordinal));
        var inventory = new MarkdownRepository(stage).Scan();
        var known = new KnownNotes(source).Load();
        var missing = KnownNotes.Compare(known, inventory).Missing;
        var images = NoteImages.Find(stage, inventory);
        if (KnownNotes.Revision(known) != checkedSource.MissingRevision ||
            !missing.SequenceEqual(known.Missing) || images.Length != checkedSource.MissingImages!.Length)
            throw ArchiveError.Conflict("SNAPSHOT_CHANGED");
        var review = missing.Length != 0 || images.Length != 0 || inventory.Issues.Count != 0;
        var reviewCounts = new { missing_notes = missing.Length, missing_images = images.Length,
            document_issues = inventory.Issues.Count };
        var present = files.Any(f => f.Path == OrganizationRepository.Relative);
        var schema = present ? new OrganizationRepository(stage).Load().State.SchemaVersion : 0;
        var snapshot = new VersionedSnapshot(Guid.NewGuid(), DateTimeOffset.UtcNow, notes, trash, review, files,
            schema == 2 ? 3 : 2, present, schema);
        CreateFile(Path.Join(stage.Root, Manifest), JsonSerializer.SerializeToUtf8Bytes(snapshot, Options));
        var destination = Path.Join(parent, snapshot.Id.ToString());
        RequireDirectory(stage.Root);
        if (!files.SequenceEqual(Inspect(source)) || !files.SequenceEqual(Inspect(stage, snapshot:true)))
            throw ArchiveError.Conflict("SNAPSHOT_CHANGED");
        token.ThrowIfCancellationRequested();
        Directory.Move(stage.Root, destination);
        return new { snapshot.Id, snapshot.CreatedAt, snapshot.Documents, snapshot.Trash, snapshot.NeedsReview, snapshot.OrganizationPresent, review_counts = reviewCounts };
    }

    private static string NewDestination(ArchiveSettings source, string destination)
    {
        var full = ExternalPath(destination);
        if (Overlap(source.Root, full) || Exists(full, directory: true))
            throw ArchiveError.Conflict("RESTORE_CONFLICT");
        return full;
    }

    public static (int Notes, int Trash, int Images) RescueNotes(ArchiveSettings source, string destination)
    {
        var full = NewDestination(source, destination);
        var state = new KnownNotes(source).Load();
        var files = Inspect(source, notesOnly: true);
        void Check(ArchiveSettings data)
        {
            var inventory = new MarkdownRepository(data).Scan();
            if (inventory.Issues.Count > 0 || KnownNotes.Compare(state, inventory).Missing.Length > 0 ||
                NoteImages.Find(data, inventory).Length > 0)
                throw new ArchiveError(409, "NOTES_INCOMPLETE", "노트와 이미지 누락 또는 손상을 먼저 확인하세요.");
        }
        Check(source);
        var stage = Stage(Path.GetDirectoryName(full)!);
        Copy(source, stage, files, CancellationToken.None, notesOnly: true);
        Check(stage);
        if (!files.SequenceEqual(Inspect(source, notesOnly: true)) ||
            !files.SequenceEqual(Inspect(stage, notesOnly: true)) ||
            KnownNotes.Revision(state) != KnownNotes.Revision(new KnownNotes(source).Load()))
            throw ArchiveError.Conflict("SNAPSHOT_CHANGED");
        Directory.Move(stage.Root, NewDestination(source, full));
        var notes = files.Count(f => f.Path.StartsWith("vault/notes/", StringComparison.Ordinal));
        var trash = files.Count(f => f.Path.StartsWith("trash/", StringComparison.Ordinal));
        return (notes, trash, files.Length - notes - trash);
    }

    public static Snapshot Restore(ArchiveSettings source, Guid id, string destination)
    {
        var full = NewDestination(source, destination);

        var snapshot = new ArchiveSettings(Path.Join(source.Backups, id.ToString("D")));
        var manifestBytes = Read(Path.Join(snapshot.Root, Manifest));
        var organization = new OrganizationRepository(snapshot).Load();
        var manifest = ParseManifest(manifestBytes, organization.Present ? organization.State.SchemaVersion : 0);
        var files = Inspect(snapshot, snapshot: true);
        if (organization.Present && !files.Contains(new SnapshotFile(OrganizationRepository.Relative, organization.Revision)))
            throw ArchiveError.Invalid();
        if (manifest.Id != id || manifest.NeedsReview || !files.SequenceEqual(manifest.Files) ||
            manifest.Documents != files.Count(f => f.Path.StartsWith("vault/notes/", StringComparison.Ordinal)) ||
            manifest.Trash != files.Count(f => f.Path.StartsWith("trash/", StringComparison.Ordinal)))
            throw ArchiveError.Invalid();

        // Older manifests could mark a copy complete even when a referenced PNG was absent.
        var inventory = new MarkdownRepository(snapshot).Scan();
        if (inventory.Issues.Count != 0 || NoteImages.Find(snapshot, inventory).Length != 0)
            throw ArchiveError.Invalid();

        var stage = Stage(Path.GetDirectoryName(full)!);
        Copy(snapshot, stage, files, CancellationToken.None);
        return FinishRestore(snapshot, manifestBytes, manifest, stage, full);
    }

    internal static Snapshot FinishRestore(ArchiveSettings snapshot, byte[] manifestBytes, Snapshot manifest,
        ArchiveSettings stage, string full)
    {
        var files = manifest.Files;
        stage.Initialize();
        var result = new ArchiveService(stage).Rebuild();
        if (result.Issues.Count != 0 || result.MissingImages is not { Length: 0 } || result.Count != manifest.Documents ||
            !files.SequenceEqual(Inspect(stage)) || !files.SequenceEqual(Inspect(snapshot, snapshot:true)) ||
            !Read(Path.Join(snapshot.Root, Manifest)).AsSpan().SequenceEqual(manifestBytes)) throw ArchiveError.Invalid();
        RequireDirectory(stage.Root);
        if (Exists(full, directory: true)) throw ArchiveError.Conflict("RESTORE_CONFLICT");
        Directory.Move(stage.Root, full);
        return manifest;
    }
}
