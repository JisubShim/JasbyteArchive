using System.Security.Cryptography;
using System.Text;
using JasbyteArchive.Api.Domain;

namespace JasbyteArchive.Api.Repositories;

internal sealed record HarnessDocument(string Body, string Revision);

internal sealed partial record HarnessRoot
{
    private const int MaximumDocument = 256 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly object SaveLock = new();

    private sealed record Snapshot(HarnessDocument Document, bool Bom, string? Newline);

    private Snapshot Inspect(string path)
    {
        using var chain = new Chain();
        var info = chain.Open(path, false, out var handle, this);
        if (info.SizeHigh != 0 || info.SizeLow > MaximumDocument) throw ArchiveError.Large();
        using var stream = new FileStream(handle, FileAccess.Read);
        var bytes = new byte[info.SizeLow];
        stream.ReadExactly(bytes);
        var bom = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        var body = Utf8.GetString(bytes.AsSpan(bom ? 3 : 0));
        if (body.Contains('\0')) throw ArchiveError.Invalid();
        var revision = $"{info.Volume:X8}{info.Index:X16}{info.Written.dwHighDateTime:X8}{info.Written.dwLowDateTime:X8}" +
            Convert.ToHexString(SHA256.HashData(bytes));
        var endings = body.Contains("\r\n") ? "\r\n" : body.Contains('\r') ? "\r" : "\n";
        var normalized = body.Replace("\r\n", "\n").Replace('\r', '\n');
        return new(new(normalized, revision), bom, normalized.Replace("\n", endings) == body ? endings : null);
    }

    internal HarnessDocument OpenDocument(string relative)
    {
        if (!relative.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) throw ArchiveError.Invalid();
        return Inspect(Resolve(relative)).Document;
    }

    internal void SaveDocument(string relative, string revision, string body, Action check)
    {
        if (!relative.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || body.Contains('\0') ||
            body.Contains('\r') || string.IsNullOrEmpty(revision)) throw ArchiveError.Invalid();
        lock (SaveLock)
        {
            var path = Resolve(relative);
            var directory = Path.GetDirectoryName(path)!;
            using var parents = new Chain();
            parents.Open(directory, true, out _, this);
            var before = Inspect(path);
            if (before.Document.Revision != revision) throw Changed();
            if (before.Newline == null)
                throw new ArchiveError(409, "MIXED_ENDINGS", "줄바꿈 방식이 섞여 있어요. 외부 편집기에서 통일한 뒤 다시 열어 주세요.");
            var bytes = Utf8.GetBytes((before.Bom ? "\uFEFF" : "") + body.Replace("\n", before.Newline));
            if (bytes.Length > MaximumDocument) throw ArchiveError.Large();
            if (body == before.Document.Body) return;

            // Hold the directory chain through the replacement. Never recreate a deleted target.
            var temp = Path.Join(directory, $".jasbyte-{Guid.NewGuid():N}.tmp");
            bool staged = false;
            try
            {
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    staged = true;
                    output.Write(bytes);
                    output.Flush(true);
                }
                check();
                if (Inspect(path).Document.Revision != revision) throw Changed();
                File.Replace(temp, path, null);
                staged = false;
            }
            finally { if (staged) File.Delete(temp); }
        }

        static ArchiveError Changed() => new(409, "DOCUMENT_CHANGED",
            "다른 곳에서 수정한 파일입니다. 입력을 복사하고 원본을 다시 확인하세요.");
    }
}
