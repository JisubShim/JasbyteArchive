using System.Text.RegularExpressions;
using JasbyteArchive.Api.Domain;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace JasbyteArchive.Api.Services;

internal sealed record Picture(int OccurrenceId, int Start, int End, string Url, string Alt,
    string Width, bool Center, bool Html, bool Allowed);

internal static class ImportPictures
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePipeTables().Build();
    private const RegexOptions Flags = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex Block = new(
        """\G\s*(?<item>(?:<p(?:\s+align\s*=\s*(?:"center"|'center'))?\s*>\s*<img\b[^<>]*>\s*</p\s*>|<img\b[^<>]*>))(?=\s|$)""",
        Flags, TimeSpan.FromMilliseconds(200));
    private static readonly Regex Attribute = new(
        """\G\s+(src|alt|width)\s*=\s*(?:"([^"]*)"|'([^']*)')""", Flags, TimeSpan.FromMilliseconds(200));

    public static bool Allowed(string url)
    {
        const string prefix = "https://velog.velcdn.com/images/";
        if (url.Length > 2048 || !url.StartsWith(prefix, StringComparison.Ordinal)) return false;
        foreach (var segment in url[prefix.Length..].Split('/'))
        {
            if (segment is "" or "." or "..") return false;
            for (int i = 0; i < segment.Length; i++)
            {
                char c = segment[i];
                if (char.IsAsciiLetterOrDigit(c) || "-._~@".Contains(c)) continue;
                if (c != '%' || i+2 >= segment.Length || !Uri.IsHexDigit(segment[i+1]) ||
                    !Uri.IsHexDigit(segment[i+2])) return false;
                i += 2;
            }
            if (Uri.UnescapeDataString(segment).Any(c => !(char.IsLetterOrDigit(c) || "-_~@ ".Contains(c) || c == '.'))
                || segment.Contains("%2e", StringComparison.OrdinalIgnoreCase)) return false;
        }
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.AbsoluteUri == url;
    }

    public static Picture[] Read(string body)
    {
        if (Fields.Utf8.GetByteCount(body) > 256 * 1024) throw ArchiveError.Large();
        var result = new List<Picture>();
        var doc = Markdown.Parse(body, Pipeline);
        foreach (var link in doc.Descendants<LinkInline>())
        {
            if (!link.IsImage || link.Url is not string url || link.Reference != null ||
                link.Title?.StartsWith("jasbyte-image-v1 ", StringComparison.Ordinal) == true) continue;
            var nested = false;
            for (var p = link.Parent; p != null; p = p.Parent) if (p is LinkInline) nested = true;
            if (nested || !Remote(url)) continue;
            var s = link.Span;
            var raw = body.Substring(s.Start, s.Length);
            int dest = raw.IndexOf("](", StringComparison.Ordinal);
            if (!raw.StartsWith("![") || dest < 2 || !raw.AsSpan(dest+2).TrimStart().TrimStart('<').StartsWith(url)) continue;
            result.Add(new(0, s.Start, s.End+1, url, raw[2..dest], "auto", false, false, Allowed(url)));
        }
        foreach (var html in doc.OfType<HtmlBlock>())
        {
            var span = html.Span;
            var raw = body.Substring(span.Start, span.Length).TrimEnd();
            var pictures = new List<Picture>();
            int cursor = 0;
            while (cursor < raw.Length)
            {
                var match = Block.Match(raw, cursor);
                if (!match.Success) break;
                var item = match.Groups["item"];
                var picture = Parse(item.Value, span.Start + item.Index);
                if (picture == null) break;
                pictures.Add(picture);
                cursor += match.Length;
            }
            if (cursor == raw.Length) result.AddRange(pictures);
        }
        return result.OrderBy(p => p.Start).Select((p,i) => p with { OccurrenceId = i+1 }).ToArray();
    }

    private static bool Remote(string url) => url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    private static Picture? Parse(string item, int start)
    {
        var begin = item.IndexOf("<img", StringComparison.OrdinalIgnoreCase);
        var attrs = item[(begin+4)..item.IndexOf('>',begin)].TrimEnd();
        if (attrs.EndsWith('/')) attrs = attrs[..^1].TrimEnd();
        var fields = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        for (var pos = 0; pos < attrs.Length;)
        {
            var part = Attribute.Match(attrs,pos);
            if (!part.Success || !fields.TryAdd(part.Groups[1].Value,
                part.Groups[2].Success ? part.Groups[2].Value : part.Groups[3].Value)) return null;
            pos += part.Length;
        }
        if (!fields.TryGetValue("src",out var src) || !Remote(src) || src.Any(char.IsWhiteSpace)) return null;
        string width = "auto";
        if (fields.TryGetValue("width",out var value))
        {
            if (!Regex.IsMatch(value, @"\A[1-9][0-9]{0,3}(?:px|%)?\z",Flags)) return null;
            var number = int.Parse(value.TrimEnd('%','p','P','x','X'), System.Globalization.CultureInfo.InvariantCulture);
            bool percent = value.EndsWith('%');
            if (number > (percent ? 100 : 8192)) return null;
            width = number + (percent ? "%" : "px");
        }
        var alt = fields.GetValueOrDefault("alt","");
        if (alt.Contains('\n') || alt.Contains('\r')) return null;
        return new(0,start,start+item.Length,src,alt,width,
            item[..begin].Contains("align",StringComparison.OrdinalIgnoreCase),true,Allowed(src));
    }
}
