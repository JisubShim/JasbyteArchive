using System.Text;
using System.Text.RegularExpressions;
using JasbyteArchive.Api.Domain;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace JasbyteArchive.Api.Services;

internal sealed record Mention(Guid Target, int Start, int Length, string Label, LinkInline Node);

internal static class NoteLinks
{
    private const string Prefix = "#jasbyte-note-";
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePipeTables().Build();
    private static readonly Regex Inline = new(
        @"\A\[(?<text>(?:\\[^\r\n]|[^\[\]\\\r\n])+)\]\(#jasbyte-note-(?<id>[0-9a-f-]{36})\)\z",
        RegexOptions.NonBacktracking);

    public static List<Mention> Read(string body)
    {
        if (!body.Contains(Prefix, StringComparison.Ordinal)) return [];
        MarkdownDocument doc;
        try { doc = Markdown.Parse(body, Pipeline); }
        catch (ArgumentException)
        {
            throw new ArchiveError(422, "INVALID_MARKDOWN", "본문 링크를 확인할 수 없습니다. Markdown 구조를 확인하세요.");
        }

        var links = new List<Mention>();
        foreach (var link in doc.Descendants<LinkInline>())
        {
            if (link.IsImage || link.Url?.StartsWith(Prefix, StringComparison.Ordinal) != true ||
                link.Reference != null || Nested(link)) continue;
            var span = link.Span;
            if (span.Start < 0 || span.End >= body.Length || span.End < span.Start) continue;
            var match = Inline.Match(body.Substring(span.Start, span.Length));
            if (!match.Success || !Guid.TryParseExact(match.Groups["id"].Value, "D", out var id) ||
                id == Guid.Empty || link.Url != Prefix + id.ToString("D")) continue;
            var label = Regex.Replace(match.Groups["text"].Value, @"\\([!-\/:-@\[-\x60{-~])", "$1");
            if (!string.IsNullOrWhiteSpace(label)) links.Add(new(id, span.Start, span.Length, label, link));
        }
        return links.OrderBy(link => link.Start).ToList();
    }

    private static bool Nested(LinkInline link)
    {
        for (var parent = link.Parent; parent != null; parent = parent.Parent)
            if (parent is LinkInline) return true;
        return false;
    }

    // Do not derive a filename from an internal fragment. Never rewrite the stored body.
    public static string TitleSource(string body)
    {
        var links = Read(body);
        if (links.Count == 0) return body;
        var text = new StringBuilder();
        var start = 0;
        foreach (var link in links)
        {
            text.Append(body, start, link.Start - start).Append(link.Label);
            start = link.Start + link.Length;
        }
        return text.Append(body, start, body.Length - start).ToString();
    }
}
