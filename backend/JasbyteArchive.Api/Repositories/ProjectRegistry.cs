using System.Security.Cryptography;
using System.Text.Json;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Services;

namespace JasbyteArchive.Api.Repositories;

internal sealed record RegisteredFolder(string PathName, uint Volume, ulong File)
{
    internal HarnessRoot Open(string data)
    {
        var root = HarnessRoot.Select(PathName, data);
        if (root.Identity != (Volume, File)) throw new IOException();
        return root;
    }
}

internal sealed record ProjectScope(RegisteredFolder[] Folders, HarnessChoice? Choice, string? ProjectId)
{
    internal static ProjectScope? From(HarnessRoot[] roots, ConventionReport report)
    {
        if (report.Status is not ("valid" or "absent") ||
            report.Status == "absent" && report.Selected != null ||
            report.Roots?.Any(r => r.Root == null) == true) return null;
        var source = report.Roots?.SingleOrDefault(r => r.Role == "source");
        var docs = report.Roots?.SingleOrDefault(r => r.Role == "documentation");
        HarnessChoice? choice = report.Selected is int candidate
            ? new(candidate, source?.Root, docs?.Root, source?.Alias, docs?.Alias) : null;
        return new(roots.Select(r => new RegisteredFolder(r.PathName, r.Identity.Volume, r.Identity.File)).ToArray(),
            choice, report.ProjectId);
    }

    internal string Ticket(Guid sessionProject) => Convert.ToHexStringLower(
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { sessionProject, Choice, ProjectId, Folders })));

    internal HarnessRoot[] Restore(string data, CancellationToken token)
    {
        var roots = Folders.Select(f => f.Open(data)).ToArray();
        var current = From(roots, new HarnessScan(roots, token).ReadConvention(Choice));
        if (current == null || current.Choice != Choice || current.ProjectId != ProjectId) throw new IOException();
        foreach (var root in roots) root.Check();
        return roots;
    }
}

internal sealed record RegisteredProject(Guid Id, ProjectScope Scope, bool Auto, Guid[]? Knowledge = null)
{
    internal const int MaxNotes = 200;
    internal bool ValidLinks => Knowledge == null || Knowledge.Length <= MaxNotes &&
        !Knowledge.Contains(Guid.Empty) && Knowledge.Distinct().Count() == Knowledge.Length;
}
internal sealed record ProjectBook(int Version, Guid Revision, List<RegisteredProject> Entries,
    bool Remember = true, Guid? Last = null);

internal sealed class ProjectRegistry(string data, IHarnessProtection protection)
{
    private const int Limit = 1024 * 1024;
    private const string Folder = "project-connections";

    internal static ArchiveError Conflict() =>
        new(409, "REGISTRATION_CHANGED", "연결이나 등록 설정이 바뀌었어요. 목록을 다시 확인하세요.");

    // Keep the transaction synchronous. Named mutex ownership is thread-specific.
    internal IResult Access(byte[] secret, Func<ProjectBook, Action<ProjectBook, Action>, IResult> action)
    {
        var key = Convert.ToHexStringLower(SHA256.HashData(secret));
        try
        {
            using var mutex = new Mutex(false, "JasbyteArchive-Connections-" + key);
            try { if (!mutex.WaitOne(2000)) throw Conflict(); }
            catch (AbandonedMutexException) { /* Validate the last complete file. */ }
            try
            {
                var root = new ArchiveSettings(data).Root;
                var dir = Path.Join(root, Folder);
                var path = Path.Join(dir, key + ".bin");
                var exists = ArchiveSettings.Exists(dir, directory:true) && ArchiveSettings.Exists(path);
                var book = exists ? Read(path, secret) : new ProjectBook(1, Guid.Empty, []);
                void Save(ProjectBook next, Action check)
                {
                    var bytes = protection.Protect(JsonSerializer.SerializeToUtf8Bytes(next), secret);
                    if (bytes.Length > Limit) throw new InvalidDataException();
                    var temp = Path.Join(ArchiveSettings.EnsureChild(root, Folder), Guid.NewGuid().ToString("N") + ".tmp");
                    try
                    {
                        ArchiveSettings.CreateFile(temp, bytes);
                        check();
                        if (ArchiveSettings.Exists(path) != exists) throw Conflict();
                        File.Move(temp, path, overwrite:exists);
                    }
                    finally { if (File.Exists(temp)) File.Delete(temp); }
                }
                return action(book, Save);
            }
            finally { mutex.ReleaseMutex(); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException
            or JsonException or InvalidDataException or ArchiveError { Code: "STORAGE_UNAVAILABLE" })
        {
            throw new ArchiveError(503, "REGISTRY_UNAVAILABLE", "프로젝트 등록 파일과 Windows 계정 권한을 확인하세요. 임시 연결은 계속 사용할 수 있어요.");
        }
    }

    private ProjectBook Read(string path, byte[] secret)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is <= 0 or > Limit) throw new InvalidDataException();
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        var book = JsonSerializer.Deserialize<ProjectBook>(protection.Unprotect(bytes, secret));
        if (book is not { Version: 1, Entries.Count: <= 12 } || book.Revision == Guid.Empty ||
            book.Entries.Any(e => e is not { Scope.Folders.Length: 1 or 2, ValidLinks: true } || e.Id == Guid.Empty ||
                e.Scope.Folders.Any(f => f == null || string.IsNullOrWhiteSpace(f.PathName))) ||
            book.Entries.Select(e => e.Id).Distinct().Count() != book.Entries.Count)
            throw new InvalidDataException();
        return book;
    }
}
