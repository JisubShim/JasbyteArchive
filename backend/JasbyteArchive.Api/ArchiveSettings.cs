using System.Runtime.InteropServices;
using JasbyteArchive.Api.Domain;
using Microsoft.Win32.SafeHandles;

namespace JasbyteArchive.Api;

internal sealed class ArchiveSettings
{
    public string Root { get; }
    internal bool OrganizationObserved { get; set; }
    public string Notes => Path.Join(Root, "vault", "notes");
    public string Images => Path.Join(Root, "vault", "jasbyte-images");
    public string Trash => Path.Join(Root, "trash");
    public string Index => Path.Join(Root, "index");
    public string Backups => Path.Join(Root, "backups");

    public ArchiveSettings(string? path)
    {
        Root = ExternalPath(path);
        RequireDirectory(Root);
    }

    public static string DataPath(string? configured, string profile, bool createDefault = false)
    {
        if (configured != null) return ExternalPath(configured);
        var path = ExternalPath(Path.Join(profile, "Documents", "JasbyteArchiveData"));
        return createDefault ? EnsureChild(Path.GetDirectoryName(path)!, Path.GetFileName(path)) : path;
    }

    public static string ExternalPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
            path.StartsWith(@"\\") || path.StartsWith("//") || path.Contains('\0'))
            throw ArchiveError.Storage();

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (Path.GetPathRoot(full) == full ||
            (OperatingSystem.IsWindows() && (full[2..].Contains(':') ||
             new DriveInfo(Path.GetPathRoot(full)!).DriveType == DriveType.Network)))
            throw ArchiveError.Storage();

        var backend = new DirectoryInfo(AppContext.BaseDirectory);
        while (backend is not null && !File.Exists(Path.Join(backend.FullName, "JasbyteArchive.slnx")))
            backend = backend.Parent;
        if (backend?.Parent is null || Overlap(backend.Parent.FullName, full))
            throw ArchiveError.Storage();
        return full;
    }

    public static bool Overlap(string a, string b)
    {
        a += Path.DirectorySeparatorChar;
        b += Path.DirectorySeparatorChar;
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase) ||
               b.StartsWith(a, StringComparison.OrdinalIgnoreCase);
    }

    public void Initialize()
    {
        RequireDirectory(Root);
        if (Exists(Index, directory: true) && Exists(Path.Join(Index, "archive.sqlite3")))
        {
            // 이전에 존재하던 원본 폴더가 사라지면 빈 저장소로 재색인하지 않는다.
            RequireDirectory(Notes);
            RequireDirectory(Trash);
        }
        EnsureChild(Root, "vault");
        EnsureChild(Path.Join(Root, "vault"), "notes");
        EnsureChild(Root, "trash");
        EnsureChild(Root, "index");
    }

    public static string EnsureChild(string parent, string name)
    {
        RequireDirectory(parent);
        var path = Path.Join(parent, name);
        if (!Exists(path, directory: true)) Directory.CreateDirectory(path);
        RequireDirectory(path);
        return path;
    }

    public static void RequireDirectory(string path)
    {
        var directory = new DirectoryInfo(path);
        for (var part = directory; part != null; part = part.Parent)
        {
            if (!part.Exists || part.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                part.Name.EndsWith(' ') || part.Name.EndsWith('.'))
                throw ArchiveError.Storage();
        }
    }

    public static bool Exists(string path, bool directory = false)
    {
        RequireDirectory(Path.GetDirectoryName(path)!);
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }

        if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0 ||
            attributes.HasFlag(FileAttributes.Directory) != directory)
            throw ArchiveError.Storage();
        if (!directory && OperatingSystem.IsWindows()) CheckLinkCount(path);
        return true;
    }

    // Windows 하드 링크에는 ReparsePoint 속성이 없다.
    [StructLayout(LayoutKind.Sequential)]
    private struct FileStandardInfo
    {
        public long AllocationSize;
        public long EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending;
        public byte Directory;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass,
        out FileStandardInfo info, uint size);

    private static void CheckLinkCount(string path)
    {
        const int fileStandardInfo = 1;
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (!GetFileInformationByHandleEx(handle, fileStandardInfo, out var info,
                (uint)Marshal.SizeOf<FileStandardInfo>()) || info.NumberOfLinks != 1)
            throw ArchiveError.Storage();
    }

    public static byte[] Read(string path)
    {
        if (!Exists(path)) throw ArchiveError.Storage();
        return File.ReadAllBytes(path);
    }

    public static void CreateFile(string path, byte[] bytes)
    {
        if (Exists(path)) throw ArchiveError.Conflict();
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }
}
