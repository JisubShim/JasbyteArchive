using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;

namespace JasbyteArchive.Api.Services;

internal sealed record KnowledgeRequest(Guid Version, string Action, Guid? Note = null, string Query = "", int Offset = 0)
{
    private const int PageSize = 20;

    internal void Validate()
    {
        if (Version == Guid.Empty || Action is not ("list" or "link" or "unlink") ||
            (Action == "list") != (Note == null) || Note == Guid.Empty || Query.Length > 200 ||
            Query.Any(char.IsControl) || Offset < 0 || Offset % PageSize != 0)
            throw ArchiveError.Invalid();
    }

    private static bool Active(Entry entry) => !entry.InTrash &&
        entry.Note.Fields.Status is "inbox" or "draft" or "reviewed";

    internal Guid[] Change(RegisteredProject registration, Inventory inventory)
    {
        Guid[] links = registration.Knowledge ?? [];
        if (Note is not Guid id) return links;
        if (Action == "unlink")
        {
            if (!links.Contains(id)) throw ProjectRegistry.Conflict();
            return links.Where(item => item != id).ToArray();
        }
        if (!Active(inventory.Find(id))) throw ArchiveError.Missing();
        if (links.Contains(id)) throw ProjectRegistry.Conflict();
        if (links.Length >= RegisteredProject.MaxNotes)
            throw new ArchiveError(409, "LINK_LIMIT", $"프로젝트별로 기록 {RegisteredProject.MaxNotes}개까지 연결할 수 있어요.");
        return [id, .. links];
    }

    internal object Page(Inventory inventory, Guid[] links, Guid version)
    {
        var ids = links.ToHashSet();
        var query = Query.Trim();
        bool Matches(Fields fields) => fields.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            fields.Tags.Any(tag => tag.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
            fields.Body.Contains(query, StringComparison.OrdinalIgnoreCase);
        object Summary(Guid id)
        {
            if (!inventory.Entries.TryGetValue(id, out var entry) || !Active(entry)) return new { id };
            var fields = entry.Note.Fields;
            return new { id, fields.Title, fields.Type, fields.AiPolicy, entry.Note.UpdatedAt };
        }
        var candidates = inventory.Entries.Values
            .Where(e => Active(e) && !ids.Contains(e.Note.Id) && Matches(e.Note.Fields))
            .OrderByDescending(e => e.Note.UpdatedAt).ThenBy(e => e.Note.Id).ToArray();
        int offset = Offset < candidates.Length ? Offset : 0;
        return new
        {
            version, linked = links.Select(Summary).ToArray(), offset, total = candidates.Length,
            candidates = candidates.Skip(offset).Take(PageSize).Select(e => Summary(e.Note.Id)).ToArray()
        };
    }
}
