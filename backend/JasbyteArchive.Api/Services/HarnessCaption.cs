namespace JasbyteArchive.Api.Services;

// Opt-in display text. Never fall back to a heading, a command or an arbitrary paragraph.
internal sealed record HarnessCaption(string Title, string Description, string Source)
{
    private static HarnessCaption? Parse(ReadOnlySpan<char> text, string source)
    {
        int divider = text.IndexOf('|');
        if (divider < 1 || text.Length > 270) return null;
        var title = text[..divider].Trim().ToString();
        var description = text[(divider + 1)..].Trim().ToString();
        return Safe(title, 60) && Safe(description, 200) ? new(title, description, source) : null;
    }

    internal static bool Safe(string value, int limit) =>
        value.Length > 0 && value.Length <= limit && value.All(c =>
            char.IsLetterOrDigit(c) || " .,!?'()-_·“”‘’".Contains(c));

    public static HarnessCaption? Yaml(ReadOnlySpan<char> tail)
    {
        const string prefix = "# 역할: ";
        if (tail.IsEmpty || tail[0] is not (' ' or '\t')) return null;
        int end = tail.IndexOfAny('\r', '\n');
        var line = (end < 0 ? tail : tail[..end]).TrimStart();
        return line.StartsWith(prefix) ? Parse(line[prefix.Length..], "yaml") : null;
    }

    public static HarnessCaption? Markdown(string body)
    {
        const string prefix = "> 역할: ";
        using var reader = new StringReader(body);
        var heading = reader.ReadLine();
        if (heading == "---")
        {
            // A skill can start with frontmatter. Its contents are never display text.
            for (int i = 0; i < 32; i++)
            {
                var line = reader.ReadLine();
                if (line == null) return null;
                if (line != "---") continue;
                heading = reader.ReadLine();
                if (heading == "") heading = reader.ReadLine();
                break;
            }
        }
        if (heading?.StartsWith("# ", StringComparison.Ordinal) != true) return null;
        var role = reader.ReadLine();
        return role?.StartsWith(prefix, StringComparison.Ordinal) == true
            ? Parse(role.AsSpan(prefix.Length), "markdown") : null;
    }
}
