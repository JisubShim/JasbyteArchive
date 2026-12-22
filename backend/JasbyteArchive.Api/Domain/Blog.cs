using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace JasbyteArchive.Api.Domain;

internal sealed record SourceRef(Guid Id, string Revision);
internal sealed record SourceState(Guid Id, string State, string? Title = null, string? Revision = null);
internal sealed record CandidateFile(int Format, Guid[] Ids);
internal sealed record Draft(int Format, Guid Id, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DraftInput Content);
internal sealed record SavedDraft(Draft Draft, string Revision);

internal sealed record DraftInput(string Title, string Summary, string Project, string Slug,
    string[] Tags, SourceRef[] Sources, string Body)
{
    internal static readonly JsonSerializerOptions Strict = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        MaxDepth = 10
    };

    public static void CheckSources(SourceRef[] sources)
    {
        if (sources.Length is < 1 or > 20 ||
            sources.Any(s => s is null || s.Id == Guid.Empty || !ValidHash(s.Revision)) ||
            sources.DistinctBy(s => s.Id).Count() != sources.Length)
            throw new ArchiveError(422, "INVALID_SOURCES", "서로 다른 출처를 1~20개 선택하세요.");
    }

    public static bool ValidHash(string value) => Regex.IsMatch(value, @"\A[0-9a-f]{64}\z");

    public DraftInput Normalize()
    {
        CheckSources(Sources);
        if (Fields.Utf8.GetByteCount(Body) > 256 * 1024) throw ArchiveError.Large();
        if (Slug.Length > 64 || Slug.Length != 0 && !Regex.IsMatch(Slug, @"\A[a-z0-9]+(?:-[a-z0-9]+)*\z"))
            throw new ArchiveError(422, "INVALID_SLUG", "글 주소 이름은 영문 소문자와 숫자를 하이픈 하나로 이어 64자 이내로 입력하세요.");
        if (Tags.Any(t => t == null)) throw ArchiveError.Invalid();
        var tags = Tags.Select(t => t.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        if (Title.EnumerateRunes().Count() > 200 || Summary.EnumerateRunes().Count() > 500 ||
            Project.EnumerateRunes().Count() > 100 || tags.Length > 20 ||
            tags.Any(t => t.EnumerateRunes().Count() is < 1 or > 40 || t.Any(char.IsControl)) ||
            Title.Any(char.IsControl) || Project.Any(char.IsControl) || Body.Contains('\0'))
            throw new ArchiveError(422, "INVALID_DRAFT", "제목 200자, 요약 500자, 프로젝트 100자, 태그 20개(각 40자)와 제어 문자를 확인하세요.");
        return this with { Tags = tags };
    }
}
