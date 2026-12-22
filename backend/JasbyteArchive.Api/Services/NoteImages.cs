using System.Text.RegularExpressions;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace JasbyteArchive.Api.Services;

internal sealed record ImageSource(Guid NoteId, bool InTrash);
internal sealed record MissingImage(Guid ImageId, ImageSource[] Sources);

internal static class NoteImages
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePipeTables().Build();
    private static readonly Regex LocalImage = new(
        @"\A\.\./jasbyte-images/(?<id>[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12})\.png\z",
        RegexOptions.NonBacktracking);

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
        // Four spaces can continue a list item or start a code block, depending on its parent.
        MarkdownDocument document;
        try { document = Markdown.Parse(body, Pipeline); }
        catch (ArgumentException)
        {
            throw new ArchiveError(503, "IMAGE_CHECK_FAILED", "문서의 Markdown 구조를 확인할 수 없어 이미지 검사를 중단했습니다.");
        }

        foreach (var link in document.Descendants<LinkInline>())
        {
            if (!link.IsImage || link.Url is null) continue;
            var match = LocalImage.Match(link.Url);
            if (match.Success) yield return Guid.Parse(match.Groups["id"].Value);
        }
    }
}
