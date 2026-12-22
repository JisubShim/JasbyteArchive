using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;

namespace JasbyteArchive.Api.Services;

internal sealed class BlogService(ArchiveSettings settings)
{
    internal ArchiveSettings Settings => settings;
    private readonly BlogFiles files = new(settings);
    private readonly SqliteIndex index = new(settings);
    private Inventory? notes;
    private Dictionary<Guid, Entry>? indexed;

    internal SourceState Source(Guid id, string? revision = null)
    {
        notes ??= new MarkdownRepository(settings).Scan();
        if (notes.Issues.Any(i => i.Id == id)) return new(id, "invalid");
        if (!notes.Entries.TryGetValue(id, out var entry) || entry.InTrash) return new(id, "missing");
        var title = entry.Note.Fields.Title;
        if (entry.Note.Fields.Status == "archived") return new(id, "archived", title);
        if (index.Dirty || !index.Present) return new(id, "reindex", title);
        indexed ??= index.List().ToDictionary(e => e.Note.Id);
        if (!indexed.TryGetValue(id, out var saved) || saved.Filename != entry.Filename || saved.Revision != entry.Revision)
            return new(id, "reindex", title);
        var state = revision == null || revision == entry.Revision ? "active" : "changed";
        return new(id, state, title, entry.Revision);
    }

    public SourceState[] States(SourceRef[] refs) => refs.Select(s => Source(s.Id, s.Revision)).ToArray();

    public object Candidates()
    {
        var (ids, revision) = files.ReadCandidates();
        return new { items = ids.Select(id => Source(id)).ToArray(), revision };
    }

    public object Select(Guid id, bool selected, string expected, CancellationToken token)
    {
        var (ids, revision) = files.ReadCandidates();
        if (revision != expected) throw ArchiveError.Conflict();
        if (selected && Source(id).State != "active") throw SourceConflict();
        if (ids.Contains(id) != selected)
            files.SetCandidates(selected ? [.. ids, id] : ids.Where(i => i != id).ToArray(), revision, token);
        return Candidates();
    }

    public object List() => files.All().Select(s => s.Draft).OrderByDescending(d => d.UpdatedAt)
        .Select(d => new { d.Id, d.Content.Title, d.UpdatedAt, sources = States(d.Content.Sources) }).ToArray();

    public object Detail(SavedDraft saved) => new
    {
        saved.Draft.Id, saved.Draft.UpdatedAt, saved.Revision, saved.Draft.Content,
        source_states = States(saved.Draft.Content.Sources)
    };

    public SavedDraft Current(Guid id, string? revision = null)
    {
        var saved = files.Get(id);
        if (revision != null && saved.Revision != revision)
            throw new ArchiveError(409, "REVISION_CONFLICT", "다른 창에서 원고를 수정했습니다. 저장본을 비교하세요.");
        return saved;
    }

    private static ArchiveError SourceConflict() =>
        new(409, "SOURCE_CONFLICT", "출처가 변경됐습니다. 현재 기록과 재색인 상태를 확인하세요.");

    public object Create(Guid id, SourceRef[] sources, CancellationToken token)
    {
        if (id == Guid.Empty) throw ArchiveError.Invalid();
        DraftInput.CheckSources(sources);
        var existing = files.All().FirstOrDefault(s => s.Draft.Id == id);
        if (existing != null)
        {
            if (!existing.Draft.Content.Sources.SequenceEqual(sources)) throw ArchiveError.Conflict();
            return Detail(existing);
        }
        if (States(sources).Any(s => s.State != "active")) throw SourceConflict();
        var now = DateTimeOffset.UtcNow;
        var input = new DraftInput("", "", "", "", [], sources, "", []);
        return Detail(files.Save(new(1, id, now, now, input), null, token));
    }

    public object Upload(Guid id, string expected, Guid imageId, byte[] bytes, CancellationToken token)
    {
        Current(id, expected);
        return files.Upload(id, imageId, bytes, token);
    }

    public byte[] Image(Guid id, Guid imageId)
    {
        Current(id);
        return files.Image(id, imageId);
    }

    public void VerifySelected(Draft draft, List<Guid> ids) =>
        files.VerifyImages(draft.Id, draft.Content.Images.Where(i => ids.Contains(i.Id)).ToArray());

    public bool SlugTaken(Guid id, string slug) => slug != "" &&
        files.All().Any(s => s.Draft.Id != id && s.Draft.Content.Slug == slug);

    public object Update(Guid id, DraftInput input, string expected, CancellationToken token)
    {
        var draft = Current(id, expected).Draft;
        // Older clients may send empty defaults for fields hidden in the Velog editor.
        var previous = draft.Content;
        input = input with {
            Summary = previous.Summary.Length == 0 ? input.Summary : previous.Summary,
            Project = previous.Project.Length == 0 ? input.Project : previous.Project,
            Slug = previous.Slug.Length == 0 ? input.Slug : previous.Slug,
            Cover = previous.Cover ?? input.Cover
        };
        var normalized = input.Normalize();
        files.VerifyImages(id, input.Images);
        foreach (System.Text.RegularExpressions.Match reference in System.Text.RegularExpressions.Regex.Matches(input.Body,
            @"\.\./assets/([0-9a-fA-F-]{36})/([0-9a-fA-F-]{36})\.png"))
        {
            if (reference.Groups[1].Value != id.ToString("D") ||
                !input.Images.Any(i => i.Id.ToString("D") == reference.Groups[2].Value))
                throw new ArchiveError(422, "UNKNOWN_IMAGE", "현재 원고의 이미지 사본만 사용할 수 있습니다.");
        }
        if (previous.Slug != input.Slug && SlugTaken(id, input.Slug)) throw new ArchiveError(409, "SLUG_TAKEN", "다른 원고가 사용 중인 글 주소 이름입니다.");
        if (States(input.Sources.Except(draft.Content.Sources).ToArray()).Any(s => s.State != "active"))
            throw SourceConflict();
        return Detail(files.Save(draft with { Content = normalized, UpdatedAt = DateTimeOffset.UtcNow }, expected, token));
    }
}
