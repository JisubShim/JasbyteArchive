using System.Globalization;
using System.Text;
using JasbyteArchive.Api.Domain;

namespace JasbyteArchive.Api.Services;

internal sealed record SearchQuery(Listing Filters, string Text, bool TitleOnly);

internal static class Search
{
    // Unicode 17.0 CaseFolding.txt, status C and F. See Unicode/LICENSE.txt.
    private static readonly Dictionary<int, string> Mapping = LoadMapping();

    private static Dictionary<int, string> LoadMapping()
    {
        using var stream = typeof(Search).Assembly.GetManifestResourceStream("CaseFolding.txt")!;
        using var reader = new StreamReader(stream);
        var result = new Dictionary<int, string>();
        while (reader.ReadLine() is { } line)
        {
            var codes = line.Split(' ').Select(s => Convert.ToInt32(s, 16)).ToArray();
            result.Add(codes[0], string.Concat(codes.Skip(1).Select(char.ConvertFromUtf32)));
        }
        return result;
    }

    private static string Fold(string source)
    {
        var result = new StringBuilder(source.Length);
        foreach (var rune in source.Normalize(NormalizationForm.FormKC).EnumerateRunes())
        {
            if (Mapping.TryGetValue(rune.Value, out var folded)) result.Append(folded);
            else if (rune.IsBmp) result.Append((char)rune.Value);
            else result.Append(rune.ToString());
        }
        return result.ToString();
    }

    private static string Excerpt(string body, int offset)
    {
        // Locate the original text after compatibility expansion or composition.
        var start = 0;
        if (offset > 0 && offset != int.MaxValue)
        {
            var elements = StringInfo.GetTextElementEnumerator(body);
            var length = 0;
            while (elements.MoveNext())
            {
                length += Fold(elements.GetTextElement()).Length;
                if (length > offset) { start = elements.ElementIndex; break; }
            }
        }
        var runes = body.EnumerateRunes().ToArray();
        var match = body.AsSpan(0, start).EnumerateRunes();
        var count = 0;
        foreach (var _ in match) count++;
        return string.Concat(runes.Skip(Math.Max(0, count - 36)).Take(120));
    }

    private sealed record Hit(Note Note, string Revision, bool All, int Score, int Offset);

    private static Hit Score(Entry entry, string[] terms, bool titleOnly)
    {
        var note = entry.Note;
        var fields = note.Fields;
        var title = Fold(fields.Title);
        var tags = titleOnly ? [] : fields.Tags.Select(Fold).ToArray();
        var body = titleOnly ? "" : Fold(fields.Body);
        var all = true;
        var score = 0;
        var offset = int.MaxValue;
        foreach (var term in terms)
        {
            var before = score;
            if (title.Contains(term, StringComparison.Ordinal)) score += 5;
            if (tags.Any(t => t.Contains(term, StringComparison.Ordinal))) score += 3;
            var index = body.IndexOf(term, StringComparison.Ordinal);
            if (index >= 0)
            {
                offset = Math.Min(offset, index);
                score++;
            }
            if (score == before) all = false;
        }
        return new(note, entry.Revision, all, score, offset);
    }

    public static object Run(IEnumerable<Entry> entries, SearchQuery query, OrganizationView? view, bool summaries = false)
    {
        var terms = Fold(query.Text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal).ToArray();
        if (terms.Length == 0) throw ArchiveError.Invalid();
        var hits = entries.Select(e => Score(e, terms, query.TitleOnly)).Where(h => h.Score > 0)
            .OrderByDescending(h => h.All).ThenByDescending(h => h.Score)
            .ThenByDescending(h => h.Note.UpdatedAt).ThenBy(h => h.Note.Id).ToArray();
        var (page, limit) = (query.Filters.Page, query.Filters.Limit);
        var offset = Math.Min(hits.Length, (long)(page - 1) * limit);
        var slice = hits.Skip((int)offset).Take(limit);
        if (summaries)
        {
            var titles = slice.Select(hit => new { hit.Note.Id, hit.Note.Fields.Title, hit.Note.Fields.Category,
                hit.Note.UpdatedAt, hit.Revision, organization = view?.Summary(hit.Note.Id) }).ToArray();
            return new { items = titles, total = hits.Length, page, limit };
        }
        var items = slice.Select(hit =>
        {
            var f = hit.Note.Fields;
            return new { hit.Note.Id, f.Title, f.Category, f.Type, f.Status, f.Tags, hit.Note.UpdatedAt,
                hit.Revision, organization = view?.Summary(hit.Note.Id), excerpt = Excerpt(f.Body, hit.Offset) };
        }).ToArray();
        return new { items, total = hits.Length, page, limit };
    }
}
