using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace JasbyteArchive.Api.Repositories;

// Only the desktop picker supplies root names. Reference text never goes directly to a file API.
internal sealed partial record HarnessRoot(string PathName, (uint Volume, ulong File) Identity)
{
    internal static HarnessRoot Select(string selected, string data)
    {
        if (!OperatingSystem.IsWindows() || selected.Length < 4 || !char.IsAsciiLetter(selected[0]) ||
            !selected.StartsWith(selected[0] + @":\", StringComparison.Ordinal) ||
            new DriveInfo(selected[..3]).DriveType != DriveType.Fixed)
            throw new IOException();
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(selected));
        var archive = Path.TrimEndingDirectorySeparator(Path.GetFullPath(data));
        if (path.Length <= 3 || Inside(path, archive) || Inside(archive, path) ||
            path.Equals(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), StringComparison.OrdinalIgnoreCase))
            throw new IOException();
        using var chain = new Chain();
        var info = chain.Open(path, true, out _);
        return new(path, (info.Volume, info.Index));
    }

    internal static bool Inside(string path, string root) =>
        path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    internal void Check()
    {
        using var chain = new Chain();
        var info = chain.Open(PathName, true, out _);
        if ((info.Volume, info.Index) != Identity) throw new IOException();
    }

    internal IEnumerable<string> Entries(string relative)
    {
        var path = Resolve(relative);
        using var chain = new Chain();
        chain.Open(path, true, out _, this);
        foreach (var entry in Directory.EnumerateFileSystemEntries(path))
            yield return Path.GetFileName(entry);
    }

    // Check possible roots without reading or parsing candidate contents.
    internal bool ContainsFile(string relative)
    {
        using var chain = new Chain();
        try { chain.Open(Resolve(relative), false, out _, this); return true; }
        catch (FileNotFoundException) { return false; }
    }

    internal string Read(string relative, bool script, int remaining)
    {
        var bytes = ReadBytes(relative, script, Math.Min(remaining, 256 * 1024));
        var text = new UTF8Encoding(false, true).GetString(bytes);
        if (text.Contains('\0')) throw new InvalidDataException();
        return text.TrimStart('\uFEFF');
    }

    internal byte[] ReadConvention(int remaining) =>
        ReadBytes("harness.yaml", false, Math.Min(remaining, 64 * 1024));

    internal byte[] ReadWorkflow(int remaining) =>
        ReadBytes("harness.workflow.yaml", false, Math.Min(remaining, 64 * 1024));

    private byte[] ReadBytes(string relative, bool script, int maximum)
    {
        using var chain = new Chain();
        var info = chain.Open(Resolve(relative), false, out var handle, this);
        if (script) return [];
        if (info.SizeHigh != 0 || info.SizeLow > maximum) throw new InvalidDataException();
        var bytes = new byte[info.SizeLow];
        using var stream = new FileStream(handle, FileAccess.Read);
        stream.ReadExactly(bytes);
        return bytes;
    }

    private string Resolve(string relative)
    {
        var path = Path.GetFullPath(relative, PathName);
        if (!Inside(path, PathName) || relative.Contains(':') || Path.IsPathRooted(relative))
            throw new IOException();
        return path;
    }

    // Pin every component against renames while opening the next. Inspect the actual
    // non-following handle, including link count, before reading from that same handle.
    private sealed class Chain : IDisposable
    {
        private readonly List<SafeFileHandle> held = [];

        internal FileInfoNative Open(string path, bool directory, out SafeFileHandle handle, HarnessRoot? root = null)
        {
            var current = path[..3];
            handle = null!;
            FileInfoNative info = default;
            foreach (var segment in path[3..].Split('\\'))
            {
                if (segment.Length == 0 || segment.EndsWith('.') || segment.EndsWith(' ')) throw new IOException();
                current = Path.Join(current, segment);
                bool folder = directory || current.Length != path.Length;
                const uint openReparsePoint = 0x00200000, backupSemantics = 0x02000000, genericRead = 0x80000000;
                handle = CreateFileW(@"\\?\" + current, folder ? 0u : genericRead,
                    FileShare.Read, IntPtr.Zero, FileMode.Open, openReparsePoint | backupSemantics, IntPtr.Zero);
                if (handle.IsInvalid)
                {
                    var error = Marshal.GetLastWin32Error();
                    handle.Dispose();
                    if (error is 2 or 3) throw new FileNotFoundException();
                    throw new IOException();
                }
                held.Add(handle);
                if (!GetFileInformationByHandle(handle, out info) ||
                    (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.Device)) != 0 ||
                    info.Attributes.HasFlag(FileAttributes.Directory) != folder || (!folder && info.Links != 1))
                    throw new UnauthorizedAccessException();
                if (root is not null && current.Length == root.PathName.Length && (info.Volume, info.Index) != root.Identity)
                    throw new IOException();
            }
            return info;
        }

        public void Dispose()
        {
            foreach (var handle in held) handle.Dispose();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfoNative
    {
        internal FileAttributes Attributes;
        internal System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
        internal uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        internal readonly ulong Index => ((ulong)IndexHigh << 32) | IndexLow;
    }

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, FileShare share, IntPtr security,
        FileMode mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInfoNative info);
}
