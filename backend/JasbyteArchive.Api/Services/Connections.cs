using System.Text;
using System.Text.RegularExpressions;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using Markdig.Syntax.Inlines;
using Microsoft.Data.Sqlite;

namespace JasbyteArchive.Api.Services;

internal sealed record Outgoing(Guid Id, string State, string? Title, bool Manual, int[] Occurrences);
internal sealed record Backlink(Guid Id, string Title, string Revision, bool Manual,
    int MentionCount, int? FirstOrdinal, string? Excerpt);
internal sealed record BacklinkPage(Backlink[] Items, int Total, int Page, int Limit);
internal sealed record Connections(string State, Outgoing[] Outgoing, BacklinkPage? Backlinks);

internal sealed class ConnectionReader(SqliteIndex index, Inventory inventory)
{
    private const int PageSize = 20;

    private Outgoing[] Targets(Note source)
    {
        var mentions = NoteLinks.Read(source.Fields.Body)
            .Select((m, ordinal) => (m.Target, ordinal)).ToLookup(m => m.Target, m => m.ordinal);
        var manual = source.Fields.RelatedIds.ToHashSet();
        return source.Fields.RelatedIds.Union(mentions.Select(m => m.Key)).Select(id =>
        {
            var fields = id != source.Id && inventory.Entries.TryGetValue(id, out var target) && !target.InTrash
                ? target.Note.Fields : null;
            var state = fields == null ? "unavailable" : fields.Status == "archived" ? "archived" : "available";
            return new Outgoing(id, state, fields?.Title, manual.Contains(id), mentions[id].ToArray());
        }).ToArray();
    }

    public Connections First(Note note, bool ready)
    {
        Outgoing[] targets = [];
        try
        {
            targets = Targets(note);
            if (!ready) return new("reindex_required", targets, null);
            return new("ready", targets, Page(note.Id, 1));
        }
        catch (ArchiveError e) when (e.Code == "INDEX_DIRTY")
        {
            return new("reindex_required", targets, null);
        }
        catch (Exception e) when (e is ArchiveError or SqliteException or IOException or
            UnauthorizedAccessException or FormatException)
        {
            return new("unavailable", targets, null);
        }
    }

    public BacklinkPage Page(Guid target, int page)
    {
        var candidates = index.Sources(target, inventory);
        var sources = inventory.Entries.Values.Where(e => candidates.Contains(e.Note.Id) && e.Note.Id != target &&
            !e.InTrash && e.Note.Fields.Status != "archived")
            .OrderByDescending(e => e.Note.UpdatedAt).ThenBy(e => e.Note.Id).ToArray();
        var offset = (int)Math.Min(sources.Length, (long)(page - 1) * PageSize);
        var items = sources.Skip(offset).Take(PageSize).Select(source =>
        {
            var fields = source.Note.Fields;
            var manual = fields.RelatedIds.Contains(target);
            var mentions = NoteLinks.Read(fields.Body);
            var first = mentions.FindIndex(m => m.Target == target);
            if (!manual && first < 0) throw ArchiveError.Dirty();
            return new Backlink(source.Note.Id, fields.Title, source.Revision, manual,
                mentions.Count(m => m.Target == target), first < 0 ? null : first,
                first < 0 ? null : Context(mentions[first]));
        }).ToArray();
        return new(items, sources.Length, page, PageSize);
    }

    // Include only prose and the selected link. Other destinations, alt text and code stay private.
    private static string? Context(Mention hit)
    {
        var block = hit.Node.Parent;
        if (block == null) return null;
        while (block.Parent != null) block = block.Parent;
        var text = new StringBuilder();
        var start = -1;
        void Append(ContainerInline container)
        {
            foreach (var inline in container)
            {
                if (inline == hit.Node)
                {
                    start = text.Length;
                    text.Append(hit.Label);
                }
                else if (inline is LiteralInline literal) text.Append(literal.Content.ToString());
                else if (inline is EmphasisInline emphasis) Append(emphasis);
                else text.Append(' ');
            }
        }
        Append(block);
        if (start < 0) return null;
        var raw = text.ToString();
        if (Regex.IsMatch(raw, @"#jasbyte-note-|[/\\]|://|\b[0-9a-fA-F-]{36}\b")) return null;
        var left = string.Concat(raw[..start].EnumerateRunes().TakeLast(48));
        return string.Concat((left + raw[start..]).EnumerateRunes().Take(120)).Trim();
    }
}
