using System.Text;
using System.Text.RegularExpressions;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;

namespace JasbyteArchive.Api.Services;

internal sealed record ImageSource(Guid NoteId, bool InTrash);
internal sealed record MissingImage(Guid ImageId, ImageSource[] Sources);

internal static class NoteImages
{
    private const string Local = @"\.\./jasbyte-images/(?<id>[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12})\.png";
    private const string Target = @"(?:<" + Local + @">|" + Local + @")(?:\s+(?:""[^""]*""|'[^']*'|\([^)]*\)))?";
    private static readonly Regex Image = Pattern(
        @"!\[(?<alt>(?:\\.|[^\[\]\\]|\[[^\[\]]*\])*)\](?:\(\s*" + Target + @"\s*\)|\[(?<ref>[^\]]*)\])?");
    private static readonly Regex Definition = Pattern(@"^ {0,3}\[(?<ref>[^\]\n]+)\]:\s*" + Target + @"\s*$");
    private static readonly Regex Fence = Pattern(@"^ {0,3}(?:> ?)*(?<f>`{3,}|~{3,})");
    private static readonly Regex Code = new(@"(?<!`)(`+)(?!`)[\s\S]*?(?<!`)\1(?!`)",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));

    private static Regex Pattern(string pattern) => new(pattern, RegexOptions.NonBacktracking);

    public static MissingImage[] Find(ArchiveSettings settings, Inventory inventory)
    {
        var available = new ImageRepository(settings).Ids().ToHashSet();
        var missing = new Dictionary<Guid, List<ImageSource>>();
        foreach (var entry in inventory.Entries.Values)
        {
            foreach (var id in References(entry.Note.Fields.Body).Distinct())
            {
                if (available.Contains(id)) continue;
                if (!missing.TryGetValue(id, out var sources)) missing.Add(id, sources = []);
                sources.Add(new(entry.Note.Id, entry.InTrash));
            }
        }
        return missing.Select(pair => new MissingImage(pair.Key, pair.Value.ToArray())).ToArray();
    }

    private static IEnumerable<Guid> References(string body)
    {
        if (!body.Contains("../jasbyte-images/", StringComparison.Ordinal) || !body.Contains("![")) yield break;
        var labels = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var prose = new StringBuilder();
        string? fence = null;
        using var reader = new StringReader(body);
        while (reader.ReadLine() is { } line)
        {
            var marker = Fence.Match(line);
            if (marker.Success)
            {
                var run = marker.Groups["f"].Value;
                if (fence == null) fence = run;
                else if (run.StartsWith(fence, StringComparison.Ordinal) && line[marker.Length..].Trim().Length == 0)
                    fence = null;
                prose.AppendLine();
                continue;
            }
            if (fence != null || line.StartsWith("    ", StringComparison.Ordinal) || line.StartsWith('\t')) continue;
            var definition = Definition.Match(line);
            if (definition.Success)
                labels.TryAdd(definition.Groups["ref"].Value.Trim(), Guid.Parse(definition.Groups["id"].Value));
            else prose.AppendLine(line);
        }

        string text;
        try { text = Code.Replace(prose.ToString(), " "); }
        catch (RegexMatchTimeoutException) { throw ArchiveError.Storage(); }
        foreach (Match match in Image.Matches(text))
        {
            var start = match.Index;
            while (start > 0 && text[start - 1] == '\\') start--;
            if ((match.Index - start) % 2 != 0) continue;
            if (match.Groups["id"].Success) yield return Guid.Parse(match.Groups["id"].Value);
            else
            {
                if (text.AsSpan(match.Index + match.Length).StartsWith("(")) continue;
                var label = match.Groups["ref"].Value.Trim();
                if (labels.TryGetValue(label.Length == 0 ? match.Groups["alt"].Value.Trim() : label, out var id))
                    yield return id;
            }
        }
    }
}
