using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;

namespace JasbyteArchive.Api.Services;

internal sealed record McpQuery(string Tool, string Project, Guid Id, string? Query, int Limit, int Offset)
{
    internal static McpQuery Parse(string name, JsonElement args)
    {
        string[] optional = name switch
        {
            "get_project_context" => ["offset"],
            "read_project_document" or "read_document" => ["id", "offset"],
            "search_documents" => ["query", "limit"],
            "get_related_documents" => ["id", "limit"],
            _ => throw ArchiveError.Invalid()
        };
        var keys = new HashSet<string>();
        foreach (var field in args.EnumerateObject())
            if (!keys.Add(field.Name) || field.Name != "project" && !optional.Contains(field.Name))
                throw ArchiveError.Invalid();
        string Text(string key)
        {
            if (!args.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.String ||
                value.GetString() is not { Length: > 0 and <= 255 } text ||
                text.Any(char.IsControl) || string.IsNullOrWhiteSpace(text)) throw ArchiveError.Invalid();
            return text;
        }
        int Number(string key, int min, int max)
        {
            if (!args.TryGetProperty(key, out var value)) return min;
            return value.TryGetInt32(out var number) && number >= min && number <= max ? number : throw ArchiveError.Invalid();
        }
        return new(name, Text("project"), optional.Contains("id") ? Fields.Id(Text("id")) : Guid.Empty,
            optional.Contains("query") ? Text("query").Trim() : null,
            keys.Contains("limit") ? Number("limit", 1, 10) : 5, Number("offset", 0, 262144));
    }

    // Use Unicode scalar offsets so a page never splits an emoji.
    private (string Text, int? Next) Page(string body)
    {
        var runes = body.EnumerateRunes().Skip(Offset).Take(6001).ToArray();
        if (Offset > 0 && runes.Length == 0) throw ArchiveError.Invalid();
        return (string.Concat(runes.Take(6000)), runes.Length > 6000 ? Offset + 6000 : null);
    }

    internal object Context(Guid project, HarnessRoot[] roots, HarnessChoice? choice, CancellationToken token)
    {
        var report = new HarnessScan(roots, token).Read(choice);
        var nodes = report.Nodes.Where(n => n.Status is "found" or "empty" &&
            n.Kind is "instruction" or "skill" or "rule").ToDictionary(n => (n.Root, n.Path));
        var files = HarnessFile.List(project, report).Where(f => nodes.ContainsKey((f.Root, f.Path))).ToArray();
        if (Tool == "get_project_context")
        {
            string? Description(HarnessFile file)
            {
                var item = report.Convention.Items?.FirstOrDefault(i => i.Status == "present" &&
                    i.Root == file.Root && i.Path == file.Path && i.Kind is "instruction" or "skill" or "rule");
                return item == null ? null : report.Captions?.GetValueOrDefault(item.Index)?.Description;
            }
            var items = files.Skip(Offset).Take(25).Select(f => new
            {
                id = f.Key, root = f.Root, path = f.Path, kind = nodes[(f.Root, f.Path)].Kind,
                description = Description(f)
            }).ToArray();
            return new { project = Project, report.Partial, items,
                next_offset = Offset + items.Length < files.Length ? Offset + items.Length : (int?)null };
        }
        var file = files.SingleOrDefault(f => f.Key == Id) ?? throw ArchiveError.Missing();
        var doc = roots[file.Root].OpenDocument(file.Path);
        var page = Page(doc.Body);
        return new { project = Project, Id, file.Root, file.Path, revision = doc.Revision[^64..],
            text = page.Text, next_offset = page.Next };
    }

    // Withhold labels as well as targets. A local link can include a private title.
    private static readonly Regex LocalLink = new(@"\[[^\r\n]*?\]\(#jasbyte-note-[^)\r\n]*\)",
        RegexOptions.NonBacktracking | RegexOptions.IgnoreCase);
    private static string Clean(string text)
    {
        if (!text.Contains("#jasbyte-note-", StringComparison.OrdinalIgnoreCase)) return text;
        var clean = LocalLink.Replace(text, "[내부 링크]");
        return clean.Contains("#jasbyte-note-", StringComparison.OrdinalIgnoreCase) ? "[내부 링크 포함]" : clean;
    }

    internal object Knowledge(ArchiveSettings settings, Guid[] linked)
    {
        if (linked.Length == 0)
        {
            if (Tool == "search_documents") return new { items = Array.Empty<object>() };
            throw ArchiveError.Missing();
        }
        var scope = linked.ToHashSet();
        var inventory = new MarkdownRepository(settings).Scan();
        var allowed = new SqliteIndex(settings).Exportable(inventory)
            .Where(e => scope.Contains(e.Note.Id))
            .OrderByDescending(e => e.Note.UpdatedAt).ThenBy(e => e.Note.Id).ToDictionary(e => e.Note.Id);
        if (Tool == "search_documents")
        {
            var items = new List<object>();
            foreach (var entry in allowed.Values)
            {
                var title = Clean(entry.Note.Fields.Title);
                var body = Clean(entry.Note.Fields.Body);
                var index = body.IndexOf(Query!, StringComparison.OrdinalIgnoreCase);
                if (index < 0 && !title.Contains(Query!, StringComparison.OrdinalIgnoreCase)) continue;
                int start = Math.Max(0, index - 60);
                if (start > 0 && char.IsLowSurrogate(body[start])) start--;
                var excerpt = string.Concat(body.Substring(start, Math.Min(body.Length - start, 600))
                    .EnumerateRunes().Take(300));
                items.Add(new { entry.Note.Id, title, entry.Revision, excerpt });
                if (items.Count == Limit) break;
            }
            return new { items };
        }
        if (!allowed.TryGetValue(Id, out var source)) throw ArchiveError.Missing();
        var fields = source.Note.Fields;
        if (Tool == "read_document")
        {
            var page = Page(Clean(fields.Body));
            return new { Id, title = Clean(fields.Title), source.Revision, text = page.Text, next_offset = page.Next };
        }
        var links = fields.RelatedIds.Concat(NoteLinks.Read(fields.Body).Select(m => m.Target));
        return new { Id, source.Revision, items = links.Distinct().Where(allowed.ContainsKey).Take(Limit)
            .Select(id => new { id, title = Clean(allowed[id].Note.Fields.Title), allowed[id].Revision }).ToArray() };
    }
}
