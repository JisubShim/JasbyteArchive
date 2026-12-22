using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;

namespace JasbyteArchive.Api.Services;

internal sealed record OrganizationSummary(string Revision, bool Favorite, Guid? FolderId);
internal sealed record OrganizationFilter(Guid? Folder, bool Unplaced, bool Descendants, bool Favorite);

internal sealed class OrganizationView
{
    private readonly Dictionary<Guid, Guid> locations;
    private readonly HashSet<Guid> stars;
    private readonly HashSet<Guid>? scope;
    private readonly string revision;
    private readonly OrganizationFilter? filter;

    public OrganizationView(OrganizationFile file, OrganizationFilter? filter = null)
    {
        this.filter = filter;
        revision = file.Revision;
        locations = file.State.Placements.ToDictionary(p => p.DocumentId, p => p.FolderId);
        stars = file.State.Favorites.ToHashSet();
        if (filter?.Folder is not Guid folder) return;
        file.State.Find(folder);
        scope = [folder];
        if (!filter.Descendants) return;
        var children = file.State.Folders.ToLookup(f => f.ParentId);
        var pending = new Queue<Guid>();
        pending.Enqueue(folder);
        while (pending.TryDequeue(out var parent))
            foreach (var child in children[parent])
                if (scope.Add(child.Id)) pending.Enqueue(child.Id);
    }

    public OrganizationSummary Summary(Guid id) =>
        new(revision, stars.Contains(id), locations.TryGetValue(id, out var folder) ? folder : null);

    public bool Includes(Guid id)
    {
        if (filter is null) return true;
        if (filter.Favorite && !stars.Contains(id)) return false;
        if (filter.Unplaced) return !locations.ContainsKey(id);
        return scope is null || (locations.TryGetValue(id, out var folder) && scope.Contains(folder));
    }

    public static OrganizationView? Read(ArchiveSettings settings, OrganizationFilter? filter = null)
    {
        try { return new(new OrganizationRepository(settings).Load(), filter); }
        catch (ArchiveError e) when (filter is null && e.Code == "ORGANIZATION_UNAVAILABLE")
        {
            // A broken tree must not block unrestricted document access.
            return null;
        }
    }
}

internal sealed class OrganizationService(ArchiveSettings settings)
{
    private readonly OrganizationRepository repository = new(settings);

    public object Tree()
    {
        var file = repository.Load();
        return new { file.Present, file.Revision, file.State.Folders };
    }

    public object Folder(string revision, Guid? id, string? name, Guid? parent, CancellationToken token)
    {
        var key = id ?? Guid.NewGuid();
        var file = repository.Change(revision, state => name == null
            ? state.Delete(key)
            : state.SaveFolder(key, name, parent, id == null), token);
        return new { id = key, file.Revision };
    }

    public object Assign(Guid id, string revision, string documentRevision,
        Func<Organization, Organization> change, CancellationToken token)
    {
        var file = repository.Change(revision, state =>
        {
            var inventory = new MarkdownRepository(settings).Scan();
            if (!inventory.Entries.TryGetValue(id, out var entry) || entry.InTrash ||
                entry.Note.Fields.Status == "archived") throw ArchiveError.Missing();
            if (entry.Revision != documentRevision) throw ArchiveError.Conflict("DOCUMENT_CHANGED");
            return change(state);
        }, token);
        return new OrganizationView(file).Summary(id);
    }
}
