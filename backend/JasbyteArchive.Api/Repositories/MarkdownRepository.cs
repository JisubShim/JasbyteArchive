using System.Text;
using System.Text.RegularExpressions;
using JasbyteArchive.Api.Domain;
using static JasbyteArchive.Api.ArchiveSettings;

namespace JasbyteArchive.Api.Repositories;

internal sealed class MarkdownRepository(ArchiveSettings settings)
{
    private static readonly Regex Reserved = new(
        @"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³])\s*(\.|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string NameKey(string name) => name.Normalize(NormalizationForm.FormC).ToUpperInvariant();

    private static string FilenameStem(Note note)
    {
        var title = note.Fields.Title.Normalize();
        var safe = new string(title.Select(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c) ? '_' : c).ToArray())
            .Trim().TrimEnd('.', ' ');
        return safe.Length is 0 or > 180 || Encoding.UTF8.GetByteCount(safe) > 220 || Reserved.IsMatch(safe)
            ? note.Id.ToString("D") : safe;
    }

    internal IEnumerable<(string Path, Guid? TrashId)> Files()
    {
        RequireDirectory(settings.Notes);
        foreach (var file in new DirectoryInfo(settings.Notes).EnumerateFileSystemInfos())
        {
            RejectLink(file);
            if (file is FileInfo && file.Extension.Equals(".md", StringComparison.OrdinalIgnoreCase))
                yield return (file.FullName, null);
        }

        RequireDirectory(settings.Trash);
        foreach (var folder in new DirectoryInfo(settings.Trash).EnumerateFileSystemInfos())
        {
            RejectLink(folder);
            if (folder is not DirectoryInfo dir || !Guid.TryParseExact(dir.Name, "D", out var id) ||
                dir.Name != id.ToString("D")) throw ArchiveError.Storage();
            RequireDirectory(dir.FullName);
            foreach (var file in dir.EnumerateFileSystemInfos())
            {
                RejectLink(file);
                if (file is not FileInfo || !file.Extension.Equals(".md", StringComparison.OrdinalIgnoreCase))
                    throw ArchiveError.Storage();
                yield return (file.FullName, id);
            }
        }
    }

    private static void RejectLink(FileSystemInfo file)
    {
        if ((file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            throw ArchiveError.Storage();
    }

    public Inventory Scan()
    {
        using var measurement = ArchiveMetrics.StartScan();
        var result = new Inventory();
        var seen = new HashSet<Guid>();
        foreach (var (path, trashId) in Files())
        {
            var filename = Path.GetFileName(path);
            var bytes = Read(path);
            Note? note = null;
            Guid? id;
            try
            {
                note = Frontmatter.Read(bytes);
                id = note.Id;
            }
            catch (ArchiveError error) when (error.Status is 413 or 422)
            {
                id = Frontmatter.FindId(bytes);
                result.Issues.Add(new("INVALID_DOCUMENT", id, filename));
            }

            if (id is null) continue;
            if (!seen.Add(id.Value))
            {
                if (result.Entries.Remove(id.Value, out var previous))
                    result.Issues.Add(new("DUPLICATE_ID", id, previous.Filename));
                result.Issues.Add(new("DUPLICATE_ID", id, filename));
                continue;
            }
            if (note is null) continue;
            if (trashId.HasValue && trashId != note.Id)
            {
                result.Issues.Add(new("TRASH_ID_MISMATCH", id, filename));
                continue;
            }
            result.Entries.Add(note.Id, new(note, filename, Frontmatter.Revision(bytes), trashId.HasValue));
        }
        return result;
    }

    public byte[] Original(Entry entry)
    {
        RequireDirectory(settings.Notes);
        return Verify(Path.Join(settings.Notes, entry.Filename), entry);
    }

    private static byte[] Verify(string path, Entry original)
    {
        if (!Exists(path)) throw ArchiveError.Conflict();
        var current = Read(path);
        if (Frontmatter.Revision(current) != original.Revision ||
            Frontmatter.Read(current).Id != original.Note.Id) throw ArchiveError.Conflict();
        return current;
    }

    private HashSet<string> Occupied()
    {
        RequireDirectory(settings.Notes);
        return Directory.EnumerateFileSystemEntries(settings.Notes)
            .Select(p => NameKey(Path.GetFileName(p))).ToHashSet();
    }

    public Entry Save(Note note, Entry? previous, CancellationToken cancellation)
    {
        var bytes = Frontmatter.Write(note);
        var revision = Frontmatter.Revision(bytes);
        var temp = Path.Join(settings.Notes, $".{Guid.NewGuid():N}.tmp");
        bool ownsTemp = false;
        RequireDirectory(settings.Notes);
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsTemp = true;
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            var checkedBytes = Read(temp);
            if (!bytes.AsSpan().SequenceEqual(checkedBytes) || Frontmatter.Read(checkedBytes).Id != note.Id)
                throw ArchiveError.Storage();

            if (previous is not null)
            {
                var target = Path.Join(settings.Notes, previous.Filename);
                Verify(target, previous);
                cancellation.ThrowIfCancellationRequested();
                File.Replace(temp, target, null);
                ownsTemp = false;
                return new(note, previous.Filename, revision, false);
            }

            var stem = FilenameStem(note);
            var names = Occupied();
            for (int number = 1; ; number++)
            {
                var name = number == 1 ? $"{stem}.md" : $"{stem} ({number}).md";
                if (names.Contains(NameKey(name))) continue;
                var target = Path.Join(settings.Notes, name);
                if (Exists(target)) continue;
                cancellation.ThrowIfCancellationRequested();
                try { File.Move(temp, target); }
                catch (IOException) when (File.Exists(target)) { continue; }
                ownsTemp = false;
                return new(note, name, revision, false);
            }
        }
        finally
        {
            if (ownsTemp && Exists(temp)) File.Delete(temp);
        }
    }

    public Entry Move(Entry entry, CancellationToken cancellation)
    {
        var folder = EnsureChild(settings.Trash, entry.Note.Id.ToString("D"));
        var trash = Path.Join(folder, entry.Filename);
        var active = Path.Join(settings.Notes, entry.Filename);
        var restoring = entry.InTrash;
        if (restoring ? Occupied().Contains(NameKey(entry.Filename)) : Directory.EnumerateFileSystemEntries(folder).Any())
            throw ArchiveError.Conflict("RESTORE_CONFLICT");

        var source = restoring ? trash : active;
        var target = restoring ? active : trash;
        if (Exists(target)) throw ArchiveError.Conflict("RESTORE_CONFLICT");
        Verify(source, entry);
        cancellation.ThrowIfCancellationRequested();
        try { File.Move(source, target); }
        catch (IOException) when (File.Exists(target)) { throw ArchiveError.Conflict("RESTORE_CONFLICT"); }
        return entry with { InTrash = !restoring };
    }
}
