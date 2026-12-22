using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;

namespace JasbyteArchive.Api.Services;

internal sealed record Meaning(string Kind, string Direction);
internal sealed record RelationPeer(Guid Id, string Title, string Revision, string Status,
    Guid? FolderId, Meaning[] Meanings);
internal sealed record RelationPage(string State, string Revision, int SchemaVersion, string DocumentRevision,
    RelationPeer[] Items, int Total, int Page, int Limit);

internal static class Relations
{
    private const int Size = 20;

    public static Entry Active(Inventory inventory, Guid id) =>
        inventory.Entries.TryGetValue(id, out var item) && !item.InTrash && item.Note.Fields.Status != "archived"
            ? item : throw ArchiveError.Missing();

    public static RelationPage Read(Inventory inventory, OrganizationView tree, Entry current,
        int page = 1, Guid? peer = null)
    {
        var state = tree.File.State;
        var id = current.Note.Id;
        var groups = new Dictionary<Guid, List<Meaning>>();
        if (peer is Guid other)
        {
            if (other == id) throw ArchiveError.Invalid();
            Active(inventory, id);
            Active(inventory, other);
            groups.Add(other, []);
        }
        foreach (var edge in state.Relations ?? [])
        {
            var outgoing = edge.SourceId == id;
            if (!outgoing && edge.TargetId != id) continue;
            var key = outgoing ? edge.TargetId : edge.SourceId;
            if (peer != null && peer != key) continue;
            if (!inventory.Entries.TryGetValue(key, out var entry) || entry.InTrash) continue;
            var symmetric = edge.Kind == "compares";
            if (entry.Note.Fields.Status == "archived" && (!outgoing || symmetric)) continue;
            if (!groups.TryGetValue(key, out var values)) groups.Add(key, values = []);
            values.Add(new(edge.Kind, symmetric ? "both" : outgoing ? "out" : "in"));
        }

        page = Math.Min(page, Math.Max(1, (groups.Count + Size - 1) / Size));
        var items = groups.Keys.OrderBy(key => inventory.Entries[key].Note.Fields.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(key => key).Skip((page - 1) * Size).Take(Size).Select(key =>
            {
                var target = inventory.Entries[key];
                return new RelationPeer(key, target.Note.Fields.Title, target.Revision,
                    target.Note.Fields.Status, tree.Summary(key).FolderId, groups[key].ToArray());
            }).ToArray();
        return new("ready", tree.File.Revision, state.SchemaVersion, current.Revision, items, groups.Count, page, Size);
    }
}
