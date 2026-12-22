using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using Microsoft.Data.Sqlite;

namespace JasbyteArchive.Api.Services;

internal sealed record IndexStatus(string IndexState, int? Count, List<Issue> Issues, string? MissingRevision = null,
    MissingImage[]? MissingImages = null);
internal sealed record Related(Guid Id, string State, string? Title);
internal sealed record DocumentView(Guid Id, string Title, string Category, string[] Tags, string Type,
    string Status, string AiPolicy, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid[] RelatedIds,
    string Revision, string? Body, Related[]? RelatedDocuments, string? IndexState,
    OrganizationSummary? Organization = null, Connections? Connections = null, object? Relations = null);

internal sealed record Listing(int Page, int Limit, string? Category, string? Tag,
    string? Status, string? Type, string Sort, OrganizationFilter? Organization = null);

internal sealed class ArchiveService(ArchiveSettings settings)
{
    private readonly MarkdownRepository files = new(settings);
    private readonly SqliteIndex index = new(settings);

    private readonly KnownNotes known = new(settings);

    public IndexStatus Rebuild() => Rebuild(Scan(), known.Load(), null);

    public IndexStatus Acknowledge(Guid id, string revision)
    {
        var current = known.Load();
        var inventory = Scan();
        var observed = KnownNotes.Compare(current, inventory);
        if (inventory.Issues.Count != 0 || !current.Missing.Contains(id) ||
            revision != KnownNotes.Revision(current) || revision != KnownNotes.Revision(observed))
            throw ArchiveError.Conflict("MISSING_CHANGED");
        return Rebuild(inventory, current, id);
    }

    private IndexStatus Rebuild(Inventory inventory, NoteState current, Guid? acknowledged)
    {
        // Refuse a future schema even on an explicit rebuild.
        index.LinksReady();
        index.MarkDirty();
        var next = KnownNotes.Compare(current, inventory);
        if (acknowledged is Guid id)
            next = next with { Known = next.Known.Except([id]).ToArray(), Missing = next.Missing.Except([id]).ToArray() };
        var images = NoteImages.Find(settings, inventory);
        // Keep the warning until the derived index accepts the confirmation.
        // On migration the opposite order preserves IDs from the old index.
        var state = acknowledged.HasValue ? next : known.Store(current, next);
        foreach (var missing in state.Missing)
            inventory.Issues.Add(new("MISSING", missing, ""));
        index.Rebuild(inventory, images);
        if (acknowledged.HasValue) state = known.Store(current, next);
        index.MarkReady();
        return new("ready", inventory.Entries.Values.Count(e => !e.InTrash), inventory.Issues, KnownNotes.Revision(state), images);
    }

    public IndexStatus Status()
    {
        if (index.Dirty) return new("dirty", null, []);
        if (!index.LinksReady()) return Rebuild();
        var state = known.Load();
        if (state.Generation == Guid.Empty) return Rebuild();
        var (count, issues, images) = index.Status();
        return new("ready", count, issues, KnownNotes.Revision(state), images);
    }

    private void RequireReady()
    {
        if (index.Dirty) throw ArchiveError.Dirty();
        if (!index.LinksReady()) Rebuild();
    }

    private Inventory Scan()
    {
        try { return files.Scan(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArchiveError)
        {
            index.MarkDirty();
            throw;
        }
    }

    public object Recent(Guid[] ids)
    {
        var entries = Scan().Entries;
        var view = OrganizationView.Read(settings);
        var items = ids.Where(id => entries.TryGetValue(id, out var entry) && !entry.InTrash &&
                entry.Note.Fields.Status != "archived")
            .Select(id =>
            {
                var note = entries[id].Note;
                return new { id, note.Fields.Title, note.Fields.Category, note.UpdatedAt, organization = view?.Summary(id) };
            }).ToArray();
        return new { items };
    }

    public object Find(SearchQuery query, bool summaries = false)
    {
        RequireReady();
        var view = OrganizationView.Read(settings, query.Filters.Organization);
        return Search.Run(Filter(index.List(includeBody: !summaries), query.Filters, view), query, view, summaries);
    }

    private static IEnumerable<Entry> Filter(IEnumerable<Entry> entries, Listing query, OrganizationView? view) =>
        entries.Where(e => (view == null || view.Includes(e.Note.Id)) &&
            (query.Status == null ? e.Note.Fields.Status != "archived" : e.Note.Fields.Status == query.Status) &&
            (query.Category == null || e.Note.Fields.Category == query.Category) &&
            (query.Type == null || e.Note.Fields.Type == query.Type) &&
            (query.Tag == null || e.Note.Fields.Tags.Contains(query.Tag)));

    public object List(Listing query, bool trash)
    {
        RequireReady();
        var view = trash ? null : OrganizationView.Read(settings, query.Organization);
        IEnumerable<Entry> entries = trash
            ? Scan().Entries.Values.Where(e => e.InTrash)
            : Filter(index.List(), query, view);

        var sorted = query.Sort == "title"
            ? entries.OrderBy(e => e.Note.Fields.Title, StringComparer.OrdinalIgnoreCase)
            : entries.OrderByDescending(e => e.Note.UpdatedAt);
        var all = sorted.ThenBy(e => e.Note.Id).ToArray();
        var offset = Math.Min(all.Length, (long)(query.Page - 1) * query.Limit);
        return new
        {
            items = all.Skip((int)offset).Take(query.Limit).Select(e => View(e) with { Organization = view?.Summary(e.Note.Id) }).ToArray(),
            total = all.Length, query.Page, query.Limit
        };
    }

    public byte[] Export(Guid id, string revision)
    {
        var entry = Scan().Find(id);
        if (entry.Revision != revision) throw ArchiveError.Conflict();
        return files.Original(entry);
    }

    public DocumentView Detail(Guid id)
    {
        var inventory = Scan();
        var entry = inventory.Find(id);
        var ready = !index.Dirty;
        if (ready)
        {
            try
            {
                if (!index.LinksReady()) Rebuild(inventory, known.Load(), null);
            }
            catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException or ArchiveError)
            {
                ready = false;
            }
        }
        var tree = OrganizationView.Read(settings);
        return View(entry, inventory, ready ? "ready" : "dirty") with
        {
            Connections = new ConnectionReader(index, inventory).First(entry.Note, ready),
            Organization = tree?.Summary(id),
            Relations = tree == null ? new { state = "unavailable" } : Services.Relations.Read(inventory, tree, entry)
        };
    }

    public BacklinkPage Backlinks(Guid id, string revision, int page)
    {
        RequireReady();
        var inventory = Scan();
        if (inventory.Find(id).Revision != revision) throw ArchiveError.Conflict();
        return new ConnectionReader(index, inventory).Page(id, page);
    }

    private static DocumentView View(Entry entry, Inventory? inventory = null, string? state = null)
    {
        var note = entry.Note;
        var f = note.Fields;
        Related[]? links = inventory == null ? null : f.RelatedIds.Select(id =>
        {
            if (!inventory.Entries.TryGetValue(id, out var target) || target.InTrash)
                return new Related(id, "unavailable", null);
            var other = target.Note.Fields;
            return new Related(id, other.Status == "archived" ? "archived" : "available", other.Title);
        }).ToArray();
        return new(note.Id, f.Title, f.Category, f.Tags, f.Type, f.Status, f.AiPolicy,
            note.CreatedAt, note.UpdatedAt, f.RelatedIds, entry.Revision,
            inventory == null ? null : f.Body, links, state);
    }

    private Entry Current(Inventory inventory, Guid id, string? revision)
    {
        var name = index.Filename(id);
        if (inventory.Issues.Any(i => i.Id == id && i.Code == "DUPLICATE_ID"))
            throw ArchiveError.Conflict("DUPLICATE_ID");
        if (name != null && !inventory.Entries.ContainsKey(id))
            throw ArchiveError.Conflict();
        var current = inventory.Find(id);
        if (current.Filename != name || current.Revision != revision)
            throw ArchiveError.Conflict();
        return current;
    }

    public (DocumentView Result, bool Replay) Create(Fields input, Guid? attempt, CancellationToken token)
    {
        if (attempt is not Guid key) return (Save(input, null, null, token), false);
        var fields = input.Validate(key, generatingTitle: true);
        var inventory = Scan();
        // The original may already be committed even if its search index is dirty.
        if (inventory.Issues.Any(issue => issue.Id == key))
            throw ArchiveError.Conflict("CREATE_UNAVAILABLE");
        if (inventory.Entries.TryGetValue(key, out var existing))
        {
            if (existing.InTrash) throw ArchiveError.Conflict("CREATE_UNAVAILABLE");
            var original = existing.Note.Fields;
            if (!fields.Tags.SequenceEqual(original.Tags) || !fields.RelatedIds.SequenceEqual(original.RelatedIds) ||
                (fields with { Tags = original.Tags, RelatedIds = original.RelatedIds }) != original)
                throw ArchiveError.Conflict("CREATE_CHANGED");
            var state = index.Dirty || !index.Present ? "dirty" : "ready";
            return (View(existing, inventory, state), true);
        }
        if (known.Load().Known.Contains(key))
            throw ArchiveError.Conflict("CREATE_UNAVAILABLE");
        RequireReady();
        return (SaveChecked(fields, key, null, null, inventory, token), false);
    }

    public DocumentView Save(Fields input, Guid? id, string? revision, CancellationToken cancellation, Guid? plannedId = null)
    {
        var key = id ?? plannedId ?? Guid.NewGuid();
        var fields = input.Validate(key, generatingTitle: id == null);
        RequireReady();
        return SaveChecked(fields, key, id, revision, Scan(), cancellation);
    }

    private DocumentView SaveChecked(Fields fields, Guid key, Guid? id, string? revision, Inventory inventory,
        CancellationToken cancellation)
    {
        var previous = id.HasValue ? Current(inventory, key, revision) : null;
        if (!id.HasValue && (inventory.Entries.ContainsKey(key) || inventory.Issues.Any(i => i.Id == key)))
            throw ArchiveError.Conflict("DUPLICATE_ID");
        var mentions = NoteLinks.Read(fields.Body).Select(m => m.Target);
        var existing = NoteLinks.Read(previous?.Note.Fields.Body ?? "").Select(m => m.Target);
        foreach (var target in mentions.Except(existing))
        {
            if (target == key || !inventory.Entries.TryGetValue(target, out var linked) ||
                linked.InTrash || linked.Note.Fields.Status == "archived")
                throw new ArchiveError(422, "INVALID_INPUT", "새 본문 링크의 문서를 다시 선택하거나 링크를 일반 글자로 바꾸세요.");
        }
        foreach (var target in fields.RelatedIds.Except(previous?.Note.Fields.RelatedIds ?? []))
            if (!inventory.Entries.TryGetValue(target, out var other) || other.InTrash ||
                other.Note.Fields.Status == "archived")
                throw ArchiveError.Invalid();

        var now = DateTimeOffset.UtcNow;
        var note = new Note(key, previous?.Note.CreatedAt ?? now, now, fields);
        var (entry, state) = Commit(inventory, () => files.Save(note, previous, cancellation));
        return View(entry, inventory, state);
    }

    public object Move(Guid id, bool restore, string? revision, CancellationToken cancellation)
    {
        RequireReady();
        var inventory = Scan();
        if (restore && inventory.Issues.Any(i => i.Id == id))
            throw ArchiveError.Conflict("RESTORE_CONFLICT");
        var current = restore ? inventory.Find(id, trash: true) : Current(inventory, id, revision);
        var (_, state) = Commit(inventory, () => files.Move(current, cancellation));
        return new { id, index_state = state };
    }

    private (Entry, string) Commit(Inventory inventory, Func<Entry> write)
    {
        var current = known.Load();
        index.MarkDirty();
        Entry saved;
        try { saved = write(); }
        catch
        {
            index.MarkReady();
            throw;
        }

        // 원본 확정 이후에는 요청 취소나 색인 실패로 저장 실패를 반환하지 않는다.
        try
        {
            inventory.Entries[saved.Note.Id] = saved;
            var state = known.Store(current, KnownNotes.Compare(current, inventory));
            if (current.Generation == Guid.Empty || !current.Missing.SequenceEqual(state.Missing))
            {
                foreach (var missing in state.Missing)
                    inventory.Issues.Add(new("MISSING", missing, ""));
                index.Rebuild(inventory, NoteImages.Find(settings, inventory));
            }
            else index.Update(saved);
            index.MarkReady();
            return (saved, "ready");
        }
        catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException or ArchiveError)
        {
            return (saved, "dirty");
        }
    }
}
