using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using JasbyteArchive.Api.Domain;

namespace JasbyteArchive.Api.Services;

internal sealed record Blocker(string Location, string Reason);
internal sealed record PublicLink(string Host, string Url);
internal sealed record PublicImage(int Number, string Alt, List<string> Uses);
internal sealed record ImagePlacement(int Number, int Start, int End, bool Center, string Width);
internal sealed record PublicDraft(string Title, string Body, string[] Tags, List<PublicImage> Images,
    List<PublicLink> Links, List<ImagePlacement> Placements);

// A conservative review of the supported Markdown subset. Never fetch URLs or interpret HTML.
internal sealed class ReviewContent(Draft draft, bool export = false)
{
    private readonly DraftInput input = draft.Content;
    public List<Blocker> Issues { get; } = [];
    public List<Guid> ImageIds { get; } = [];
    private readonly List<PublicImage> images = [];
    private readonly List<PublicLink> links = [];
    private readonly List<(string Where, string Target)> anchors = [];
    private static Regex Pattern(string pattern) => new(pattern,
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
    private static readonly Regex Internal = Pattern(
        @"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}|\b[0-9a-f]{32,}\b|" +
        @"#jasbyte-note-|(?:file|obsidian|vscode):|\[\[|\.\.[/\\]|(?:^|[^a-z])[a-z]:[/\\]|\\\\|(?:^|[\s(])(?:~/|/(?:users|home|tmp|var|etc|mnt|root|opt|private|appdata)/)|" +
        @"(?:vault|jasbyte-images|assets|trash|notes|blog/drafts|api/v1)[/\\]|(?:ai_policy|related_ids|created_at|updated_at)\s*:");
    private static readonly Regex Secret = Pattern(
        @"-----BEGIN [A-Z ]*PRIVATE KEY|(?:github_pat_|gh[pousr]_|sk-[a-z0-9_-]{8}|AKIA[A-Z0-9]{16})|" +
        @"(?:api[_ -]?key|secret|token|password|passwd|authorization|jasbyte_session|csrf_token|access[_-]?key)[""'\s]*[:=]\s*\S|bearer\s+\S+");
    private static readonly Regex Html = Pattern(@"<(?:!|\?|/?[a-z](?:[a-z0-9-]*)(?:\s|/?>|$))|\b(?:javascript|data|vbscript|blob)\s*:");
    private static readonly Regex Image = new(
        """!\[[^\]\n]*\]\(\.\./assets/([0-9a-fA-F-]{36})/([0-9a-fA-F-]{36})\.png(?: "jasbyte-image-v1 (center|default) (auto|[1-9][0-9]{0,3}(?:px|%))")?\)""",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex InlineCode = Pattern(@"(`+)[^`]+(`+)");
    private static readonly Regex InlineLink = Pattern(@"\[([^\[\]]*)\]\(([^()\s]+)\)");
    private static readonly Regex Url = Pattern(@"[a-z][a-z0-9+.-]*://[^\s<>""()]+");
    private static readonly Regex Unsupported = Pattern(@"!\[|\]\s*[\[(]|\]\s*:|(?:^|\s)//\S|(?:mailto|tel):|\\[^\s]");
    private static readonly Regex Heading = Pattern(@"^ {0,3}#{1,6}(?:\s|$)");
    private static readonly Regex Fence = Pattern(@"^ {0,3}(`{3,}|~{3,})");

    public void Block(string where, string reason)
    {
        if (Issues.Count < 64) Issues.Add(new(where, reason));
    }

    private void Inspect(string text, string where, bool code = false)
    {
        var decoded = WebUtility.HtmlDecode(Uri.UnescapeDataString(text));
        if (decoded.Any(c => char.IsControl(c) && c is not ('\t' or '\r' or '\n')))
            Block(where, "제어 문자를 제거하세요.");
        if (Internal.IsMatch(decoded)) Block(where, "내부 ID, 경로 또는 노트 참조를 제거하세요.");
        if (Secret.IsMatch(decoded)) Block(where, "자격 증명이나 비밀 값으로 보이는 내용을 확인하세요.");
        if (!code && Html.IsMatch(decoded)) Block(where, "HTML 또는 위험한 주소를 제거하세요.");
        if (!code && Unsupported.IsMatch(decoded)) Block(where, "지원하지 않는 이미지·링크입니다. 원고 사본이나 HTTPS 링크로 바꾸세요.");
        foreach (Match match in Url.Matches(text)) CheckLink(match.Value, where);
        if (text != decoded && decoded.Contains("://") && !text.Contains("://"))
            Block(where, "인코딩된 주소 대신 실제 HTTPS 주소를 입력하세요.");
    }

    private void CheckLink(string target, string where)
    {
        if (target.StartsWith('#')) { anchors.Add((where, target)); return; }
        if (!Uri.TryCreate(target, UriKind.Absolute, out var url) || url.Scheme != "https" ||
            !target.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            url.UserInfo != "" || url.IsLoopback || url.HostNameType != UriHostNameType.Dns ||
            !url.Host.Contains('.') || url.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
            target.Contains('\\') || target.Any(char.IsControl))
        {
            Block(where, "외부 HTTPS 주소를 사용하고 URL에서 인증 정보를 제거하세요.");
            return;
        }
        var link = new PublicLink(url.IdnHost, url.AbsoluteUri);
        if (links.Count >= 1000) Block(where, "검토할 링크가 너무 많습니다.");
        else if (!links.Contains(link)) links.Add(link);
    }

    private int AddImage(Guid id, string where)
    {
        var index = ImageIds.IndexOf(id);
        if (index >= 0) { images[index].Uses.Add(where); return index + 1; }
        var asset = input.Images.FirstOrDefault(i => i.Id == id);
        if (asset == null) { Block(where, "현재 원고에 등록한 이미지만 선택하세요."); return 0; }
        if (string.IsNullOrWhiteSpace(asset.Alt)) Block(where, "이미지 대체 텍스트를 입력하세요.");
        if (asset.Alt.IndexOfAny(['[', ']', '\\', '`', '*', '_', '~']) >= 0)
            Block(where, "이미지 설명의 Markdown 기호를 일반 글자로 바꾸세요.");
        Inspect(asset.Alt, where + " 대체 텍스트");
        ImageIds.Add(id);
        images.Add(new(ImageIds.Count, asset.Alt, [where]));
        return ImageIds.Count;
    }

    public PublicDraft Build()
    {
        if (string.IsNullOrWhiteSpace(input.Title)) Block("제목", "제목을 입력하세요.");
        if (string.IsNullOrWhiteSpace(input.Body)) Block("본문", "본문을 입력하세요.");
        Inspect(input.Title, "제목");
        foreach (var tag in input.Tags) Inspect(tag, "공개 태그");

        var lines = input.Body.ReplaceLineEndings("\n").Split('\n');
        var placements = new List<ImagePlacement>();
        int lineStart = 0;
        string? fence = null;
        int headings = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) lineStart += lines[i - 1].Length + 1;
            var where = $"본문 {i + 1}행";
            var line = lines[i];
            var marker = Fence.Match(line);
            if (fence != null || marker.Success)
            {
                Inspect(line, where, code:true);
                if (fence == null) fence = marker.Groups[1].Value;
                else if (marker.Success && marker.Groups[1].Value.StartsWith(fence, StringComparison.Ordinal)
                    && line[marker.Length..].Trim().Length == 0) fence = null;
                continue;
            }

            if (line.Trim() == "---" && (i == 0 || i + 1 < lines.Length &&
                lines[i+1].TrimStart().StartsWith("id:", StringComparison.OrdinalIgnoreCase)))
                Block(where, "원본 YAML 헤더를 제거하세요.");
            if (Heading.IsMatch(line)) headings++;
            if (line.Contains("[이미지 ") && line.Contains(" 삽입"))
                Block(where, "내보내기용 이미지 표식을 직접 입력하지 마세요.");
            // Mask balanced inline code while looking for actual Markdown image references.
            var code = new Queue<string>();
            var masked = InlineCode.Replace(line, match =>
            {
                if (match.Groups[1].Length != match.Groups[2].Length)
                    Block(where, "인라인 코드 양쪽의 백틱 개수를 맞추세요.");
                Inspect(match.Value, where, code:true);
                code.Enqueue(match.Value);
                return "\0";
            });
            // Index only generated markers, after restoring inline code. C# and JS both count UTF-16 units.
            var clean = new StringBuilder();
            int cursor = 0;
            void AppendTo(int end) => clean.Append(Regex.Replace(masked[cursor..end], "\0", _ => code.Dequeue()));
            foreach (Match match in Image.Matches(masked))
            {
                AppendTo(match.Index);
                cursor = match.Index + match.Length;
                if (match.Value.Contains('\0'))
                {
                    Block(where, "이미지 참조 안의 인라인 코드를 제거하세요.");
                    foreach (var c in match.Value) if (c == '\0') code.Dequeue();
                    continue;
                }
                if (match.Groups[1].Value != draft.Id.ToString("D") ||
                    !Guid.TryParseExact(match.Groups[2].Value, "D", out var id))
                {
                    Block(where, "다른 원고의 이미지를 사용할 수 없습니다.");
                    continue;
                }
                var center = match.Groups[3].Value == "center";
                var width = match.Groups[4].Success ? match.Groups[4].Value : "auto";
                if (width != "auto" && int.Parse(width.TrimEnd('p', 'x', '%'),
                    System.Globalization.CultureInfo.InvariantCulture) > (width.EndsWith('%') ? 100 : 8192))
                    Block(where, "이미지 너비는 1~8192px 또는 1~100%로 입력하세요.");
                var number = AddImage(id, where);
                if (number == 0) continue;
                var layout = center || width != "auto";
                if (!export)
                {
                    var title = layout ? $" \"jasbyte-image-v1 {match.Groups[3].Value} {width}\"" : "";
                    clean.Append($"![이미지 {number}](image-{number}{title})");
                    continue;
                }
                var start = lineStart + clean.Length;
                var style = layout ? $" · {(center ? "가운데" : "기본")} · {width}" : "";
                clean.Append($"[이미지 {number:D2} 삽입{style} — {images[number-1].Alt}]");
                placements.Add(new(number, start, lineStart + clean.Length, center, width));
            }
            AppendTo(masked.Length);
            lines[i] = clean.ToString();
            // Strip only generated image tokens from the check, never user-provided image syntax.
            var remaining = Image.Replace(masked, "").Replace('\0', ' ');
            var visible = InlineLink.Replace(remaining, match =>
            {
                if (match.Index > 0 && remaining[match.Index - 1] == '!') Block(where, "외부 이미지 대신 원고 사본을 사용하세요.");
                var target = match.Groups[2].Value;
                CheckLink(target, where);
                Inspect(target, where);
                return match.Groups[1].Value;
            });
            Inspect(visible, where);
            if (line.TrimEnd().EndsWith(']') && i + 1 < lines.Length &&
                lines[i+1].TrimStart().StartsWith('(')) Block(where, "링크를 한 줄로 작성하세요.");
        }
        if (fence != null) Block("본문", "코드 블록을 닫아 주세요.");
        foreach (var (where, target) in anchors)
            if (!target.StartsWith("#section-", StringComparison.Ordinal) ||
                !int.TryParse(target[9..], out var n) || n < 1 || n > headings || target != $"#section-{n}")
                Block(where, "문서 안에 일치하는 절이 없습니다.");
        return new(input.Title, string.Join('\n', lines), input.Tags, images, links, placements);
    }
}
