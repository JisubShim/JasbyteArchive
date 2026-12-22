using System.Text;
using JasbyteArchive.Api.Services;

namespace JasbyteArchive.Api.Domain;

internal sealed class ArchiveError(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;

    public static ArchiveError Invalid() => new(422, "INVALID_INPUT", "문서 형식과 입력값을 확인하세요.");
    public static ArchiveError Missing() => new(404, "NOT_FOUND", "문서를 찾을 수 없습니다.");
    public static ArchiveError Conflict(string code = "REVISION_CONFLICT") =>
        new(409, code, "원본이 변경되었거나 충돌했습니다. 재색인 후 다시 확인하세요.");
    public static ArchiveError Storage() =>
        new(503, "STORAGE_UNAVAILABLE", "데이터 폴더와 접근 권한을 확인하세요.");
    public static ArchiveError Dirty() =>
        new(503, "INDEX_DIRTY", "색인을 다시 생성하세요.");
    public static ArchiveError Large() =>
        new(413, "BODY_TOO_LARGE", "본문은 UTF-8 기준 256 KiB까지 저장할 수 있습니다.");
}

internal sealed record Fields(string Title, string Category, string[] Tags, string Type,
    string Status, string AiPolicy, Guid[] RelatedIds, string Body)
{
    public static readonly string[] Categories = ["Inbox", "Computer Science", "Programming",
        "Game Development", "Game Design", "Projects", "Reading Notes", "Ideas"];
    public static readonly string[] Types = ["knowledge", "troubleshooting", "devlog", "design",
        "decision", "idea", "reading"];
    public static readonly string[] States = ["inbox", "draft", "reviewed", "archived"];
    public static readonly UTF8Encoding Utf8 = new(false, true);

    public static Guid Id(string? value) =>
        Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty && value!.Length == 36
            ? id : throw ArchiveError.Invalid();

    public Fields Validate(Guid id, bool generatingTitle = false)
    {
        if (Utf8.GetByteCount(Body) > 256 * 1024)
            throw ArchiveError.Large();

        var title = Title.Trim();
        if (generatingTitle && title.Length == 0)
        {
            using var lines = new StringReader(NoteLinks.TitleSource(Body));
            while (lines.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                title = string.Concat(line.Trim().EnumerateRunes().Take(200)).TrimEnd();
                break;
            }
        }

        var tags = Tags.Select(t => t.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        if (title.EnumerateRunes().Count() is < 1 or > 200 ||
            !Categories.Contains(Category) || !Types.Contains(Type) || !States.Contains(Status) ||
            AiPolicy is not ("local_only" or "allow_external") ||
            tags.Length > 20 || tags.Any(t => t.EnumerateRunes().Count() is < 1 or > 40) ||
            RelatedIds.Contains(id) || RelatedIds.Distinct().Count() != RelatedIds.Length)
            throw ArchiveError.Invalid();

        return this with { Title = title, Tags = tags };
    }
}

internal sealed record Note(Guid Id, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Fields Fields);
internal sealed record Entry(Note Note, string Filename, string Revision, bool InTrash);
internal sealed record Issue(string Code, Guid? Id, string Filename);

internal sealed class Inventory
{
    public Dictionary<Guid, Entry> Entries { get; } = [];
    public List<Issue> Issues { get; } = [];

    public Entry Find(Guid id, bool trash = false)
    {
        if (Issues.Any(i => i.Id == id && i.Code == "DUPLICATE_ID"))
            throw ArchiveError.Conflict("DUPLICATE_ID");
        if (!Entries.TryGetValue(id, out var entry) || entry.InTrash != trash)
            throw ArchiveError.Missing();
        return entry;
    }
}
