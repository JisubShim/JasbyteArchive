using System.Text;
using System.Text.Json.Serialization;

namespace JasbyteArchive.Api.Domain;

internal sealed record Folder(Guid Id, Guid? ParentId, string Name, int Order);
internal sealed record Placement(Guid DocumentId, Guid FolderId);

internal sealed record Relation(Guid SourceId, string Kind, Guid TargetId)
{
    public Relation Canonical()
    {
        if (SourceId == Guid.Empty || TargetId == Guid.Empty || SourceId == TargetId ||
            Kind is not ("applies" or "solves" or "compares" or "depends_on" or "verifies" or "derived_from"))
            throw ArchiveError.Invalid();
        return Kind == "compares" && SourceId.CompareTo(TargetId) > 0
            ? new(TargetId, Kind, SourceId) : this;
    }
}

internal sealed record Organization(int SchemaVersion, Guid Generation, Folder[] Folders,
    Placement[] Placements, Guid[] Favorites)
{
    public static Organization Empty => new(1, Guid.Empty, [], [], []);

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Relation[]? Relations { get; init; }

    public Organization SetRelation(Relation input, bool present)
    {
        var key = input.Canonical();
        var current = Relations ?? [];
        if (current.Contains(key) == present) return this;
        return this with
        {
            SchemaVersion = 2,
            Relations = present ? [.. current, key] : current.Where(item => item != key).ToArray()
        };
    }

    private static string NameOf(string name)
    {
        if (name is null || name.Any(char.IsControl)) throw ArchiveError.Invalid();
        var clean = name.Trim().Normalize(NormalizationForm.FormC);
        if (clean is "" or "." or ".." || clean.EnumerateRunes().Count() > 60 ||
            clean.IndexOfAny(['/', '\\']) >= 0) throw ArchiveError.Invalid();
        return clean;
    }

    public void Validate()
    {
        if (SchemaVersion is not (1 or 2) || (SchemaVersion == 2) != (Relations != null) ||
            Relations is { } items && (items.Any(r => r is null || r.Canonical() != r) ||
                items.Distinct().Count() != items.Length)) throw ArchiveError.Invalid();
        if (Generation == Guid.Empty || Folders.Length > 500 ||
            Folders.Any(f => f is null || f.Id == Guid.Empty || f.Name != NameOf(f.Name)) ||
            Folders.DistinctBy(f => f.Id).Count() != Folders.Length) throw ArchiveError.Invalid();

        var tree = Folders.ToDictionary(f => f.Id);
        foreach (var siblings in Folders.GroupBy(f => f.ParentId))
        {
            if (siblings.DistinctBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Count() != siblings.Count())
                throw ArchiveError.Conflict("FOLDER_NAME_TAKEN");
            if (!siblings.Select(f => f.Order).Order().SequenceEqual(Enumerable.Range(0, siblings.Count())))
                throw ArchiveError.Invalid();
        }
        foreach (var folder in Folders)
        {
            var seen = new HashSet<Guid>();
            for (Folder? p = folder; p != null;)
            {
                if (!seen.Add(p.Id)) throw ArchiveError.Conflict("FOLDER_CYCLE");
                if (seen.Count > 8) throw ArchiveError.Invalid();
                if (p.ParentId is not Guid id) break;
                if (!tree.TryGetValue(id, out p)) throw ArchiveError.Invalid();
            }
        }
        if (Placements.Any(p => p is null || p.DocumentId == Guid.Empty || !tree.ContainsKey(p.FolderId)) ||
            Placements.DistinctBy(p => p.DocumentId).Count() != Placements.Length ||
            Favorites.Contains(Guid.Empty) || Favorites.Distinct().Count() != Favorites.Length)
            throw ArchiveError.Invalid();
    }

    public Folder Find(Guid id) => Folders.FirstOrDefault(f => f.Id == id) ?? throw ArchiveError.Missing();

    private Folder[] Without(Folder removed) => Folders.Where(f => f.Id != removed.Id)
        .Select(f => f.ParentId == removed.ParentId && f.Order > removed.Order
            ? f with { Order = f.Order - 1 } : f).ToArray();

    public Organization SaveFolder(Guid id, string name, Guid? parent, bool create)
    {
        if (parent is Guid key) Find(key);
        var old = create ? null : Find(id);
        var clean = NameOf(name);
        if (old != null && old.ParentId == parent)
            return old.Name == clean ? this : this with
            {
                Folders = Folders.Select(f => f.Id == id ? f with { Name = clean } : f).ToArray()
            };
        var rest = old is null ? Folders : Without(old);
        var added = new Folder(id, parent, clean, rest.Count(f => f.ParentId == parent));
        return this with { Folders = [..rest, added] };
    }

    public Organization Delete(Guid id)
    {
        var folder = Find(id);
        if (Folders.Any(f => f.ParentId == id) || Placements.Any(p => p.FolderId == id))
            throw ArchiveError.Conflict("FOLDER_NOT_EMPTY");
        return this with { Folders = Without(folder) };
    }

    public Organization Place(Guid document, Guid? folder)
    {
        if (Placements.FirstOrDefault(p => p.DocumentId == document)?.FolderId == folder) return this;
        var rest = Placements.Where(p => p.DocumentId != document).ToList();
        if (folder is Guid id) rest.Add(new(document, Find(id).Id));
        return this with { Placements = rest.ToArray() };
    }

    public Organization Star(Guid document, bool value) =>
        Favorites.Contains(document) == value ? this : this with
        {
            Favorites = value ? [.. Favorites, document] : Favorites.Where(id => id != document).ToArray()
        };
}
