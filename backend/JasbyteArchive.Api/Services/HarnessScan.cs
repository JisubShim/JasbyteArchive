using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using JasbyteArchive.Api.Repositories;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace JasbyteArchive.Api.Services;

internal sealed record HarnessNode(int Id, int Root, string Path, string Kind, string Status);
internal sealed record HarnessEdge(int From, int To, string Reason, int Line);
internal sealed record HarnessReport(List<HarnessNode> Nodes, List<HarnessEdge> Edges, bool Partial);

internal sealed class HarnessScan(HarnessRoot[] roots, CancellationToken cancellation)
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePipeTables().Build();
    private static readonly Regex Import = new(@"(?:^|\s)@([^\s]+\.md)\b", RegexOptions.NonBacktracking);
    private static readonly Regex Segment = new(@"\A[\p{L}\p{N}_-][\p{L}\p{N}_. -]{0,119}\z", RegexOptions.NonBacktracking);
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly List<HarnessNode> nodes = [new(0, -1, "Codex", "tool", "entry"), new(1, -1, "Claude Code", "tool", "entry")];
    private readonly List<HarnessEdge> edges = [];
    private readonly Dictionary<string, int> known = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<(HarnessNode Source, string Body, int Depth)> pending = [];
    private int bytesLeft = 2 * 1024 * 1024;
    private int entries;
    private int probes;
    private bool partial;

    private bool Full()
    {
        cancellation.ThrowIfCancellationRequested();
        if (nodes.Count < 160 && edges.Count < 400 && probes < 512 && clock.ElapsedMilliseconds < 4000) return false;
        partial = true;
        return true;
    }

    internal HarnessReport Read()
    {
        foreach (var root in roots) root.Check();
        for (int i = 0; i < roots.Length; i++)
        {
            var preferred = Visit(i, "AGENTS.override.md", 0, "우선 지침 후보", optional: true);
            Visit(i, "AGENTS.md", 0, preferred?.Status switch
            {
                "found" => "우선 지침 뒤 대체 후보",
                "unknown" or "limit" or "blocked" => "우선순위 미확인",
                _ => "프로젝트 지침 후보"
            }, optional: true);
            Visit(i, "CLAUDE.md", 1, "프로젝트 지침 후보", optional: true);
            Visit(i, ".claude/CLAUDE.md", 1, "프로젝트 지침 후보", optional: true);
            Discover(i, ".agents/skills", 0);
            Discover(i, ".claude/skills", 1);
            Discover(i, ".claude/rules", 1, rules: true);
        }
        while (!Full() && pending.TryDequeue(out var work))
        {
            try
            {
                var document = Markdown.Parse(work.Body, Pipeline);
                foreach (var item in document.Descendants<Inline>())
                {
                    if (Full()) break;
                    if (item is LinkInline { IsImage: false, Url: string url })
                        Reference(work.Source, url, "문서 링크", item.Line + 1, work.Depth);
                    else if (item is CodeInline code)
                        Reference(work.Source, code.Content, "경로 표기", item.Line + 1, work.Depth);
                    else if (item is LiteralInline literal && work.Source.Kind is "instruction" or "rule")
                        foreach (Match match in Import.Matches(literal.Content.ToString()))
                        {
                            if (Full()) break;
                            Reference(work.Source, match.Groups[1].Value, "가져오기 표기", item.Line + 1, work.Depth);
                        }
                }
            }
            catch (ArgumentException) { partial = true; }
        }
        foreach (var root in roots) root.Check();
        return new(nodes, edges, partial);
    }

    private void Discover(int root, string directory, int tool, bool rules = false, int depth = 0)
    {
        if (Full()) return;
        try
        {
            foreach (var name in roots[root].Entries(directory))
            {
                if (++entries > 512 || Full()) { partial = true; break; }
                if (rules ? !Valid(name) : !SafeName(name)) continue;
                string child = directory + "/" + name;
                if (!rules) Visit(root, child + "/SKILL.md", tool, "스킬 폴더", optional: true);
                else if (name.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                    Visit(root, child, tool, "조건부 규칙 후보", optional: true);
                else if (depth < 3 && !name.Contains('.')) Discover(root, child, tool, true, depth + 1);
            }
        }
        catch (FileNotFoundException) { }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException)
        {
            partial = true;
            Add(root, directory, "scope", "unknown", tool, "폴더 확인 불가", 0);
        }
    }

    private static bool SafeName(string part) => Segment.IsMatch(part) && !part.EndsWith('.') && !part.EndsWith(' ');

    private static bool Valid(string part) => SafeName(part) &&
        !part.Equals("CLAUDE.local.md", StringComparison.OrdinalIgnoreCase) &&
        part.ToLowerInvariant() is not ("node_modules" or "bin" or "obj" or "dist" or "build" or "vault" or "logs" or "backups");

    private void Reference(HarnessNode source, string text, string reason, int line, int depth)
    {
        if (text.Length > 300 || text.Contains("://")) return;
        string relative = text.Split('#')[0].Replace('\\', '/');
        if (Path.GetExtension(relative).ToLowerInvariant() is not (".md" or ".ps1" or ".sh" or ".cmd" or ".bat" or ".py" or ".js" or ".mjs")) return;
        if (!relative.StartsWith('/') && relative.Split('/').All(p => p is ".." or "." or ".agents" or ".claude" || Valid(p)))
        {
            var folder = Path.GetDirectoryName(Path.Join(roots[source.Root].PathName, source.Path))!;
            string full = Path.GetFullPath(relative, folder);
            for (int index = 0; index < roots.Length; index++)
            {
                var root = roots[index].PathName;
                if (!HarnessRoot.Inside(full, root)) continue;
                string path = Path.GetRelativePath(root, full).Replace('\\', '/');
                var parts = path.Split('/');
                var area = parts[0].ToLowerInvariant();
                if (parts.Length > 10 || (parts.Length > 1 &&
                    area is not ("docs" or "specs" or "rules" or "skills" or "scripts" or "tests" or "tools" or "plans" or "verification") &&
                    !path.StartsWith(".agents/skills/") && !path.StartsWith(".claude/skills/") &&
                    !path.StartsWith(".claude/rules/") && path != ".claude/CLAUDE.md")) break;
                if (parts.Skip(1).Any(part => !Valid(part))) break;
                Visit(index, path, source.Id, reason, line, depth + 1);
                return;
            }
        }
        // Do not echo rejected paths, including names outside the selected project.
        Add(source.Root, "범위 밖", "scope", "outside", source.Id, reason, line);
    }

    private HarnessNode? Visit(int root, string path, int from, string reason, int line = 0, int depth = 0, bool optional = false)
    {
        if (Full()) return null;
        string key = root + ":" + path;
        if (known.TryGetValue(key, out var id))
        {
            Connect(from, id, reason, line);
            return nodes[id];
        }
        probes++;
        string kind = Path.GetFileName(path).ToLowerInvariant() switch
        {
            "agents.md" or "agents.override.md" or "claude.md" => "instruction",
            "skill.md" => "skill",
            _ when !path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) => "check",
            _ when path.StartsWith(".claude/rules/") || path.StartsWith("rules/") => "rule",
            _ when path.StartsWith("specs/") || path.Contains("spec", StringComparison.OrdinalIgnoreCase) => "spec",
            _ => "document"
        };
        string status;
        string? body = null;
        try
        {
            if (depth > 6) throw new InvalidDataException();
            body = roots[root].Read(path, kind == "check", bytesLeft);
            bytesLeft -= Encoding.UTF8.GetByteCount(body);
            status = kind == "check" ? "unverified" : string.IsNullOrWhiteSpace(body) ? "empty" : "found";
        }
        catch (FileNotFoundException) { if (optional) return null; status = "missing"; }
        catch (InvalidDataException) { status = "limit"; partial = true; }
        catch (UnauthorizedAccessException) { status = "blocked"; partial = true; }
        catch (Exception error) when (error is IOException or DecoderFallbackException)
        { status = "unknown"; partial = true; }
        var node = Add(root, path, kind, status, from, reason, line);
        known.Add(key, node.Id);
        if (status == "found") pending.Enqueue((node, body!, depth));
        return node;
    }

    private HarnessNode Add(int root, string path, string kind, string status, int from, string reason, int line)
    {
        var node = new HarnessNode(nodes.Count, root, path, kind, status);
        nodes.Add(node);
        Connect(from, node.Id, reason, line);
        return node;
    }

    private void Connect(int from, int to, string reason, int line)
    {
        if (!edges.Any(e => e.From == from && e.To == to && e.Reason == reason))
            edges.Add(new(from, to, reason, line));
    }
}
