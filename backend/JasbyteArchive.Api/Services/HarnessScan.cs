using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using JasbyteArchive.Api.Repositories;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace JasbyteArchive.Api.Services;

internal sealed record HarnessNode(int Id, int Root, string Path, string Kind, string Status)
{
    public bool Incomplete { get; set; }
    public string? SkillLocation { get; set; }
}
internal sealed record HarnessCandidate(int Root, string Path, string Basis, bool Present);
internal sealed record HarnessEdge(int From, int To, string Reason, int Line, HarnessCandidate[]? Candidates = null);
internal sealed record HarnessBudget(int Files, int FileLimit, int Probes, int ProbeLimit, int SkippedReferences);
internal sealed record HarnessReport(List<HarnessNode> Nodes, List<HarnessEdge> Edges, bool Partial,
    int Unprocessed, string[] Reasons, ConventionReport Convention, HarnessBudget Budget, HarnessComparison? Comparison,
    HistoryState? Archive = null, string? ConnectionTicket = null, Dictionary<int, HarnessCaption>? Captions = null,
    HarnessWorkflow? Workflow = null, HarnessFile[]? Documents = null);

internal sealed partial class HarnessScan(HarnessRoot[] roots, CancellationToken cancellation)
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePipeTables().Build();
    private static readonly Regex Import = new(@"(?:^|\s)@([^\s]+\.md)\b", RegexOptions.NonBacktracking);
    private static readonly Regex Segment = new(@"\A[\p{L}\p{N}_-][\p{L}\p{N}_. -]{0,119}\z", RegexOptions.NonBacktracking);
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly List<HarnessNode> nodes = [new(0, -1, "Codex", "tool", "entry"), new(1, -1, "Claude Code", "tool", "entry")];
    private readonly List<HarnessEdge> edges = [];
    private readonly HashSet<(int From, int To, string Reason)> connections = [];
    private readonly Dictionary<string, int> known = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> absent = new(StringComparer.OrdinalIgnoreCase);
    private ConventionRoot[] bindings = [];
    private readonly HashSet<string> reasons = [];
    private readonly PriorityQueue<(HarnessNode Source, string Body, int Depth), (int Rank, int Order)> pending = new();
    private int bytesLeft = 2 * 1024 * 1024;
    private int entries;
    private int probes;
    private int notices;
    private int skippedReferences;
    private const int FileLimit = 256, DeclarationLimit = 158, ProbeLimit = 512;
    private int FileCount => nodes.Count - 2 - notices + declaredOnly.Count;

    private bool TimeUp()
    {
        cancellation.ThrowIfCancellationRequested();
        if (clock.ElapsedMilliseconds < 4000) return false;
        reasons.Add("분석 시간 4초");
        return true;
    }

    private bool Room(int from, bool file = false, bool node = false, string? key = null)
    {
        string? cause = node && FileCount >= FileLimit &&
            (key is null || !declaredOnly.Contains(key)) ? $"파일 항목 {FileLimit}개"
            : edges.Count + declaredEdges >= 1600 ? "연결 1,600개"
            : file && probes >= ProbeLimit ? $"파일 확인 {ProbeLimit}회" : null;
        if (cause is null && !TimeUp()) return true;
        if (cause is not null) reasons.Add(cause);
        nodes[from].Incomplete = true;
        return false;
    }

    internal HarnessReport Read(HarnessChoice? choice = null)
    {
        cancellation.ThrowIfCancellationRequested();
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
        }
        var convention = ReadConvention(choice);
        bindings = convention.Roots ?? [];
        for (int i = 0; i < roots.Length; i++)
        {
            Discover(i, ".agents/skills", 0);
            Discover(i, ".claude/skills", 1);
            Discover(i, ".claude/rules", 1, rules: true);
        }

        // Running out of node slots need not prevent connecting two known files.
        while (pending.Count != 0 && Room(pending.Peek().Source.Id))
        {
            var (source, body, depth) = pending.Dequeue();
            try
            {
                var document = Markdown.Parse(body, Pipeline);
                foreach (var item in document.Descendants<Inline>())
                {
                    if (!Room(source.Id)) break;
                    if (item is LinkInline { IsImage: false, Url: string url })
                        Reference(source, url, "문서 링크", item.Line + 1, depth);
                    else if (item is CodeInline code)
                        InlinePath(source, code.Content, item.Line + 1, depth);
                    else if (item is LiteralInline literal && source.Kind is "instruction" or "rule")
                        foreach (Match match in Import.Matches(literal.Content.ToString()))
                        {
                            if (!Room(source.Id)) break;
                            Reference(source, match.Groups[1].Value, "가져오기 표기", item.Line + 1, depth);
                        }
                }
            }
            catch (ArgumentException) { source.Incomplete = true; reasons.Add("문서 형식"); }
        }
        var workflow = ReadWorkflow(convention);
        foreach (var work in pending.UnorderedItems) work.Element.Source.Incomplete = true;
        foreach (var root in roots) root.Check();
        cancellation.ThrowIfCancellationRequested();
        var partial = reasons.Count != 0;
        var comparison = HarnessComparison.Create(convention, nodes, edges, partial);
        return new(nodes, edges, partial, pending.Count, reasons.ToArray(), convention,
            new(FileCount, FileLimit, probes, ProbeLimit, skippedReferences), comparison, Captions: Captions(convention), Workflow: workflow);
    }

    private void Discover(int root, string directory, int tool, bool rules = false, int depth = 0)
    {
        if (!Room(tool, file: true, node: true)) return;
        try
        {
            foreach (var name in roots[root].Entries(directory))
            {
                if (++entries > 512) { reasons.Add("폴더 항목 512개"); nodes[tool].Incomplete = true; break; }
                if (!Room(tool, file: true, node: true)) break;
                if (rules ? !Valid(name) : !SafeName(name)) continue;
                string child = directory + "/" + name;
                if (!rules) Visit(root, child + "/SKILL.md", tool, "스킬 폴더", optional: true);
                else if (name.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                    Visit(root, child, tool, "조건부 규칙 후보", optional: true);
                else if (!name.Contains('.'))
                {
                    if (depth < 3) Discover(root, child, tool, true, depth + 1);
                    else { reasons.Add("규칙 폴더 깊이 3단계"); nodes[tool].Incomplete = true; }
                }
            }
        }
        catch (FileNotFoundException) { }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException)
        {
            reasons.Add("폴더 접근 제한");
            Add(root, directory, "scope", "unknown", tool, "폴더 확인 불가", 0);
        }
    }

    private static bool SafeName(string part) => Segment.IsMatch(part) && !part.EndsWith('.') && !part.EndsWith(' ');

    private static bool Valid(string part) => SafeName(part) &&
        !part.Equals("CLAUDE.local.md", StringComparison.OrdinalIgnoreCase) &&
        part.ToLowerInvariant() is not ("node_modules" or "bin" or "obj" or "dist" or "build" or "vault" or "logs" or "backups");

    private static bool Allowed(string path)
    {
        var parts = path.Split('/');
        if (parts.Length > 10 || parts.Skip(1).Any(part => !Valid(part))) return false;
        if (parts.Length == 1) return Valid(path);
        return parts[0].ToLowerInvariant() is "docs" or "specs" or "rules" or "skills" or "scripts" or "tests" or "tools" or "plans" or "verification" ||
            path.StartsWith(".agents/skills/") || path.StartsWith(".claude/skills/") ||
            path.StartsWith(".claude/rules/") || path == ".claude/CLAUDE.md";
    }

    // This is a small allowlist of invocation shapes, not a shell parser.
    // Never retain command arguments or treat an entire sentence as a file.
    private void InlinePath(HarnessNode source, string text, int line, int depth)
    {
        if (text.Length > 500 || text.IndexOfAny(['\r', '\n', '|', '&', ';', '>', '<', '$']) >= 0) return;
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return;
        // A bare Windows command with arguments may come from PATH. Require a path separator.
        if (words.Length > 1 && words[0].EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) &&
            words[0].IndexOfAny(['/', '\\']) < 0) return;
        var start = words[0].ToLowerInvariant() switch
        {
            "node" => words.ElementAtOrDefault(1) == "--test" ? 2 : 1,
            "pwsh" or "powershell" => string.Equals(words.ElementAtOrDefault(1), "-File", StringComparison.OrdinalIgnoreCase) ? 2 : 1,
            "bash" or "sh" or "python" or "python3" => 1,
            _ => 0
        };
        if (start >= words.Length) return;
        var path = words[start];
        if (words.Length > 1 && (path.StartsWith('-') || path.EndsWith(".md", StringComparison.OrdinalIgnoreCase))) return;
        Reference(source, path, words.Length > 1 ? "명령 대상" : "경로 표기", line, depth, inline: true);
    }

    private void Reference(HarnessNode source, string text, string reason, int line, int depth, bool inline = false)
    {
        if (text.Length > 300 || text.Contains("://")) return;
        string relative = text.Split('#')[0].Replace('\\', '/');
        var extension = Path.GetExtension(relative).ToLowerInvariant();
        if (extension is not (".md" or ".ps1" or ".sh" or ".cmd" or ".bat" or ".py" or ".js" or ".mjs")) return;
        // Decode spaces in links only. Encoded separators and traversal stay invalid.
        if (reason == "문서 링크") relative = relative.Replace("%20", " ");
        int colon = relative.IndexOf(':');
        if (reason == "경로 표기" && colon > 1)
        {
            var binding = bindings.FirstOrDefault(b => b.Alias == relative[..colon]);
            var target = relative[(colon + 1)..];
            if (binding == null || !Allowed(target))
                Notice(source, "범위 밖", "outside", reason, line);
            else if (binding.Root is not int index)
                Notice(source, "폴더 미연결", "unbound", "별칭 경로 · " + binding.Alias, line);
            else
                Visit(index, target, source.Id, "별칭 경로 · " + binding.Alias, line, depth + 1);
            return;
        }
        var parts = relative.Split('/');
        if (!relative.StartsWith('/') && parts.All(p => p is ".." or "." or ".agents" or ".claude" || Valid(p)))
        {
            var folder = Path.GetDirectoryName(Path.Join(roots[source.Root].PathName, source.Path))!;
            string full = Path.GetFullPath(relative, folder);
            // Explicit links and parent traversal are never repaired by looking elsewhere.
            if (!inline || parts.Contains("..") || (extension == ".md" && parts[0] == "."))
            {
                for (int index = 0; index < roots.Length; index++)
                {
                    var root = roots[index].PathName;
                    if (!HarnessRoot.Inside(full, root)) continue;
                    string path = Path.GetRelativePath(root, full).Replace('\\', '/');
                    if (Allowed(path))
                    {
                        Visit(index, path, source.Id, reason, line, depth + 1);
                        return;
                    }
                }
            }
            else
            {
                var local = Path.GetRelativePath(roots[source.Root].PathName, full).Replace('\\', '/');
                var plain = Path.GetRelativePath(roots[source.Root].PathName,
                    Path.GetFullPath(relative, roots[source.Root].PathName)).Replace('\\', '/');
                if (Allowed(plain) || Allowed(local))
                {
                    ResolveHint(source, local, plain, reason, line, depth + 1);
                    return;
                }
            }
        }
        Notice(source, "범위 밖", "outside", reason, line);
    }

    private void ResolveHint(HarnessNode source, string local, string plain, string reason, int line, int depth)
    {
        List<(int Root, string Path)> candidates = [];
        if (Allowed(local)) candidates.Add((source.Root, local));
        if (Allowed(plain))
            for (int i = 0; i < roots.Length; i++)
                if (i != source.Root || !local.Equals(plain, StringComparison.OrdinalIgnoreCase)) candidates.Add((i, plain));

        var checkedPaths = new List<HarnessCandidate>(candidates.Count);
        foreach (var candidate in candidates)
        {
            string key = candidate.Root + ":" + candidate.Path;
            bool exists = false;
            if (known.TryGetValue(key, out var id))
            {
                if (nodes[id].Status is "blocked" or "unknown" or "limit")
                {
                    Notice(source, "확인 제한", nodes[id].Status, reason, line);
                    return;
                }
                exists = nodes[id].Status != "missing";
            }
            else if (!absent.Contains(key))
            {
                if (!Room(source.Id, file: true)) { skippedReferences++; return; }
                probes++;
                try
                {
                    exists = roots[candidate.Root].ContainsFile(candidate.Path);
                    if (!exists) absent.Add(key);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    reasons.Add("경로 접근 제한");
                    Notice(source, "접근 제한", "blocked", reason, line);
                    return;
                }
            }
            var basis = candidate.Root != source.Root ? "다른 루트" : candidate.Path == local ? "문서 기준" : "루트 기준";
            checkedPaths.Add(new(candidate.Root, candidate.Path, basis, exists));
        }
        var hits = checkedPaths.Where(c => c.Present).ToArray();
        if (hits is [var hit])
            Visit(hit.Root, hit.Path, source.Id, reason + " · " + hit.Basis, line, depth);
        else if (hits.Length > 1)
            Notice(source, plain, "ambiguous", reason, line, hits);
        else Notice(source, plain, "review", reason, line, checkedPaths.ToArray());
    }

    private void Notice(HarnessNode source, string label, string state, string reason, int line,
        HarnessCandidate[]? candidates = null)
    {
        var key = state + ":" + source.Root + ":" + label;
        if (known.TryGetValue(key, out int id)) Connect(source.Id, id, reason, line, candidates);
        else if (notices >= 64)
        {
            reasons.Add("판정 안내 64개");
            source.Incomplete = true;
        }
        else if (Room(source.Id))
        {
            notices++;
            known[key] = Add(source.Root, label, "scope", state, source.Id, reason, line, candidates).Id;
        }
    }

    private HarnessNode? Visit(int root, string path, int from, string reason, int line = 0, int depth = 0, bool optional = false)
    {
        string key = root + ":" + path;
        if (known.TryGetValue(key, out var id))
        {
            Connect(from, id, reason, line);
            return nodes[id];
        }
        if (!Room(from, file: true, node: true, key: key))
        {
            if (!optional) skippedReferences++;
            return null;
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
            if (depth > 6) { reasons.Add("참조 깊이 6단계"); status = "limit"; }
            else
            {
                body = roots[root].Read(path, kind == "check", bytesLeft);
                bytesLeft -= Encoding.UTF8.GetByteCount(body);
                status = kind == "check" ? "unverified" : string.IsNullOrWhiteSpace(body) ? "empty" : "found";
            }
        }
        catch (FileNotFoundException) { if (optional) return null; status = "missing"; }
        catch (InvalidDataException) { status = "limit"; reasons.Add("본문 형식 또는 크기 제한"); }
        catch (UnauthorizedAccessException) { status = "blocked"; reasons.Add("접근 차단"); }
        catch (Exception error) when (error is IOException or DecoderFallbackException)
        { status = "unknown"; reasons.Add("읽기 오류"); }
        var node = Add(root, path, kind, status, from, reason, line);
        declaredOnly.Remove(key);
        known.Add(key, node.Id);
        if (status == "found")
        {
            if (HarnessCaption.Markdown(body!) is { } role) documentCaptions[key] = role;
            if (kind == "skill") node.SkillLocation = path.Split('/') switch
            {
                [".agents", "skills", _, _] => "Codex 설치 위치",
                [".claude", "skills", _, _] => "Claude Code 설치 위치",
                _ => "참조 원본"
            };
            int rank = kind switch
            {
                "instruction" or "skill" => 0,
                "rule" => 1,
                _ when path.StartsWith("docs/", StringComparison.OrdinalIgnoreCase) => 5,
                _ when !path.Contains('/') => 2,
                _ when Path.GetFileName(path).Equals("spec.md", StringComparison.OrdinalIgnoreCase) => 3,
                _ => 4
            };
            pending.Enqueue((node, body!, depth), (rank, node.Id));
        }
        return node;
    }

    private HarnessNode Add(int root, string path, string kind, string status, int from, string reason, int line,
        HarnessCandidate[]? candidates = null)
    {
        var node = new HarnessNode(nodes.Count, root, path, kind, status);
        nodes.Add(node);
        Connect(from, node.Id, reason, line, candidates);
        return node;
    }

    private void Connect(int from, int to, string reason, int line, HarnessCandidate[]? candidates = null)
    {
        if (from != to && connections.Add((from, to, reason)))
            edges.Add(new(from, to, reason, line, candidates));
    }
}
