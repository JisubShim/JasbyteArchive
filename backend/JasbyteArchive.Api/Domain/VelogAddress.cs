using System.Text.RegularExpressions;

namespace JasbyteArchive.Api.Domain;

internal static class VelogAddress
{
    private const string Prefix = "https://velog.io/";
    private static ArchiveError Invalid() => new(422, "INVALID_VELOG_URL",
        "Velog 글 주소를 입력하세요. 예시 https://velog.io/@author/post");

    public static string Normalize(string raw)
    {
        if (raw.Length > 2048 || raw.Any(c => char.IsControl(c) || c == '\\') ||
            !raw.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) throw Invalid();
        var suffix = raw[Prefix.Length..].Split(['?', '#'], 2)[0];
        if (suffix.EndsWith('/')) suffix = suffix[..^1];
        var parts = suffix.Split('/');
        if (parts.Length != 2) throw Invalid();
        var author = Decode(parts[0]);
        var slug = Decode(parts[1]);
        if (author.Length < 2 || author[0] != '@' || author[1..].Contains('@') || slug.Contains('@'))
            throw Invalid();
        return Prefix + author + "/" + slug;
    }

    private static string Decode(string part)
    {
        // Invalid UTF-8 and double escapes leave percent signs after a single URI decode.
        string value = Uri.UnescapeDataString(part);
        if (value is "" or "." or ".." ||
            Regex.IsMatch(value, @"[%/\\?#:\s\p{C}]", RegexOptions.NonBacktracking)) throw Invalid();
        return value;
    }
}
