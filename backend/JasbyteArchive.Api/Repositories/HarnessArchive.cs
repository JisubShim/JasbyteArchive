using System.Security.Cryptography;
using System.Text.Json;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Services;

namespace JasbyteArchive.Api.Repositories;

internal interface IHarnessProtection
{
    byte[] Protect(byte[] bytes, byte[] scope);
    byte[] Unprotect(byte[] bytes, byte[] scope);
}

internal sealed record HistoryState(string Status, bool Enabled = false, int Days = 90,
    long[]? Times = null, string? Ticket = null, bool Due = false,
    HarnessTotals? Current = null, HarnessPoint[]? Trend = null);
internal sealed record HistoryFrame(long Time, string Stamp, HarnessReport Report);
internal sealed record HistoryResult(HistoryState State, HistoryFrame[]? Pair = null);

internal sealed class HarnessArchive(string data, IHarnessProtection protection)
{
    private sealed record Book(int Version, Guid Revision, bool Enabled, int Days, List<HistoryFrame> Frames);
    private const int MaxBytes = 16 * 1024 * 1024;
    private static string Digest(object value) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    private static string Scope(HarnessRoot[] roots, ConventionReport c) => Digest(new
    {
        Roots = roots.Select(r => new { Path = r.PathName.ToUpperInvariant(), r.Identity.Volume, r.Identity.File }),
        c.Selected, c.ProjectId, Roles = c.Roots?.OrderBy(r => r.Role, StringComparer.Ordinal)
    });

    // The same graph can have different scan IDs, ordering or source lines.
    private static string Stamp(HarnessReport report)
    {
        var c = report.Convention;
        var items = c.Items ?? [];
        var nodes = report.Nodes.ToDictionary(n => n.Id, n => Digest(new
        {
            n.Root, Path = n.Path.ToUpperInvariant(), n.Kind, n.Status, n.SkillLocation
        }));
        var declared = items.ToDictionary(n => n.Index, n => Digest(new
        {
            n.Kind, n.Id, n.Alias, n.Root, Path = n.Path?.ToUpperInvariant(), n.Status
        }));
        var relations = (c.Links ?? []).Select(e => Digest(new { From = declared[e.From], e.Field, To = declared[e.To] })).ToArray();
        var edges = report.Edges.Select(e => Digest(new { From = nodes[e.From], e.Reason, To = nodes[e.To] })).ToArray();
        var facts = nodes.Values.Concat(declared.Values).Concat(edges).Concat(relations).ToList();
        if (report.Comparison is { } comparison)
        {
            void Add(IEnumerable<HarnessDifference> rows, Func<int,string> left, Func<int,string> right)
            {
                foreach (var row in rows)
                    facts.Add(Digest(new { D = row.Declaration is int d ? left(d) : null,
                        A = row.Discovery is int a ? right(a) : null, row.State, row.Reason }));
            }
            Add(comparison.Files, i => declared[i], i => nodes[i]);
            Add(comparison.Relations, i => relations[i], i => edges[i]);
        }
        return Digest(facts.Order(StringComparer.Ordinal));
    }

    private static ArchiveError Stale() => new(409, "HISTORY_CHANGED", "분석이나 보관 내역이 바뀌었어요. 다시 읽어 주세요.");

    internal HistoryResult Access(HarnessRoot[] roots, HarnessReport report, DateTimeOffset now, Action check,
        string? action = null, string? ticket = null, long? from = null, long? to = null)
    {
        var c = report.Convention;
        var totals = HarnessDiagnosis.Current(report);
        if (report.Partial || report.Nodes.Any(n => n.Incomplete) || c.Status is not ("absent" or "valid") ||
            c.Roots?.Any(r => r.Root == null) == true ||
            c.Items?.Any(i => i.Status is "unknown" or "unbound" || i.Id == null && i.Path == null) == true)
        {
            if (action != null) throw Stale();
            return new(new("held", Current: totals));
        }
        string scope = Scope(roots, c);
        string stamp = Stamp(report);
        try
        {
            using var mutex = new Mutex(false, "JasbyteArchive-History-" + scope);
            try { if (!mutex.WaitOne(2000)) throw new IOException(); }
            catch (AbandonedMutexException) { /* We now own it. Validate the last atomic version below. */ }
            try
            {
                check();
                var root = new ArchiveSettings(data).Root;
                var directory = Path.Join(root, "harness-history");
                var path = Path.Join(directory, scope + ".bin");
                var entropy = Convert.FromHexString(scope);
                var exists = ArchiveSettings.Exists(directory, directory:true) && ArchiveSettings.Exists(path);
                var book = exists ? Read(path, entropy) : new Book(1, Guid.Empty, false, 90, []);
                var cutoff = now.AddDays(-book.Days).ToUnixTimeMilliseconds();
                var expired = book.Frames.RemoveAll(f => f.Time <= cutoff) > 0;
                string Ticket() => Digest(new { scope, stamp, book.Revision });
                bool Due() => expired || book.Enabled && book.Frames.LastOrDefault()?.Stamp != stamp;
                HistoryState State() => new("ready", book.Enabled, book.Days,
                    book.Frames.Select(f => f.Time).ToArray(), Ticket(), Due(), totals,
                    HarnessDiagnosis.Trend(book.Frames.Select(f => (f.Time, f.Report))).ToArray());
                if (action == null) return new(State());
                if (ticket != Ticket()) throw Stale();
                if (action == "compare")
                {
                    var pair = book.Frames.Where(f => f.Time == from || f.Time == to).ToArray();
                    if (pair.Length != 2 || from >= to) throw ArchiveError.Invalid();
                    return new(State(), pair);
                }
                if (action == "clear")
                {
                    if (!exists) throw Stale();
                    check();
                    File.Delete(path);
                    book = new(1, Guid.Empty, false, 90, []);
                    expired = false;
                    return new(State());
                }
                if (action == "sync")
                {
                    if (!Due()) return new(State());
                }
                else if (action == "off" && exists) book = book with { Enabled = false };
                else if (action is "30" or "90" or "365")
                {
                    int days = int.Parse(action, System.Globalization.CultureInfo.InvariantCulture);
                    book = book with { Enabled = true, Days = days };
                    book.Frames.RemoveAll(f => f.Time <= now.AddDays(-days).ToUnixTimeMilliseconds());
                }
                else throw ArchiveError.Invalid();
                if (book.Enabled && book.Frames.LastOrDefault()?.Stamp != stamp)
                {
                    long time = now.ToUnixTimeMilliseconds();
                    if (book.Frames.LastOrDefault()?.Time >= time) throw Stale();
                    // Candidate locations describe a live probe, not historical graph edges.
                    book.Frames.Add(new(time, stamp, report with
                    {
                        Archive = null, Captions = null, Workflow = null,
                        Edges = report.Edges.Select(e => e.Candidates == null ? e : e with { Candidates = null }).ToList()
                    }));
                }
                book = book with { Revision = Guid.NewGuid() };
                while (book.Frames.Count > 30) book.Frames.RemoveAt(0);
                Write(root, path, entropy, book, exists, check);
                expired = false;
                return new(State());
            }
            finally { mutex.ReleaseMutex(); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException
            or JsonException or InvalidDataException or ArchiveError { Code: "STORAGE_UNAVAILABLE" })
        {
            if (action == null) return new(new("unavailable", Current: totals));
            throw new ArchiveError(503, "HISTORY_UNAVAILABLE", "이력 보관 파일과 접근 권한을 확인하세요. 기존 기록을 바꾸지 않았어요.");
        }
    }

    private Book Read(string path, byte[] entropy)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is <= 0 or > MaxBytes) throw new InvalidDataException();
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        var book = JsonSerializer.Deserialize<Book>(protection.Unprotect(bytes, entropy));
        if (book is not { Version: 1, Days: 30 or 90 or 365, Frames.Count: <= 30 } || book.Revision == Guid.Empty)
            throw new InvalidDataException();
        return book;
    }

    private void Write(string root, string path, byte[] entropy, Book book, bool exists, Action check)
    {
        var bytes = protection.Protect(JsonSerializer.SerializeToUtf8Bytes(book), entropy);
        if (bytes.Length > MaxBytes)
            throw new ArchiveError(409, "HISTORY_LIMIT", "보관 용량 16 MiB를 초과했어요. 기간을 줄인 뒤 다시 시도하세요.");
        var directory = ArchiveSettings.EnsureChild(root, "harness-history");
        string temp = Path.Join(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            ArchiveSettings.CreateFile(temp, bytes);
            check();
            if (ArchiveSettings.Exists(path) != exists) throw Stale();
            File.Move(temp, path, overwrite:exists);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
