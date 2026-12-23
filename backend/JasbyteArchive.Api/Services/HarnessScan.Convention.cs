using JasbyteArchive.Api.Domain;

namespace JasbyteArchive.Api.Services;

internal sealed record HarnessChoice(int Candidate, int? Source = null, int? Documentation = null,
    string? SourceAlias = null, string? DocumentationAlias = null);

internal sealed record ConventionRoot(string Alias, string Role, int? Root);
internal sealed record ConventionItem(int Index, string Kind, string? Id, string? Alias, string? Path,
    int? Root, string Status, long Line);
internal sealed record ConventionLink(int From, int To, string Field, long Line);
internal sealed record ConventionReport(string Status, List<int> Candidates, int? Selected = null,
    HarnessDiagnostic? Error = null, string? ProjectId = null, ConventionRoot[]? Roots = null,
    List<ConventionItem>? Items = null, ConventionLink[]? Links = null, int Unprocessed = 0);

internal sealed partial class HarnessScan
{
    private readonly HashSet<string> declaredOnly = new(StringComparer.OrdinalIgnoreCase);
    private int declaredEdges;
    private readonly Dictionary<int, HarnessCaption> captions = [];
    private readonly Dictionary<string, HarnessCaption> documentCaptions = new(StringComparer.OrdinalIgnoreCase);

    private Dictionary<int, HarnessCaption>? Captions(ConventionReport convention)
    {
        foreach (var item in convention.Items ?? [])
            if (item.Status == "present" && documentCaptions.TryGetValue(item.Root + ":" + item.Path, out var role))
                captions.TryAdd(item.Index, role);
        return captions.Count == 0 ? null : captions;
    }

    internal ConventionReport ReadConvention(HarnessChoice? choice)
    {
        var candidates = new List<int>();
        for (int i = 0; i < roots.Length; i++)
        {
            if (TimeUp()) return new("unreadable", candidates);
            probes++;
            try
            {
                if (roots[i].ContainsFile("harness.yaml")) candidates.Add(i);
            }
            catch (Exception error) when (error is UnauthorizedAccessException or IOException)
            {
                // An inaccessible candidate must not make the other file win by default.
                candidates.Add(i);
            }
        }
        if (choice is { } request && !candidates.Contains(request.Candidate))
            return new(candidates.Count == 0 ? "absent" : "conflict", candidates, request.Candidate);
        if (candidates.Count == 0) return new("absent", candidates);
        if (choice == null && candidates.Count > 1) return new("conflict", candidates);
        int selected = choice?.Candidate ?? candidates[0];
        if (TimeUp()) return new("unreadable", candidates, selected);
        HarnessParseResult parsed;
        try
        {
            probes++;
            var bytes = roots[selected].ReadConvention(bytesLeft);
            bytesLeft -= bytes.Length;
            parsed = HarnessConvention.Parse(bytes);
        }
        catch (InvalidDataException)
        {
            return new("limit", candidates, selected, new HarnessInputError("limit", default).Diagnostic);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException)
        {
            return new("unreadable", candidates, selected);
        }
        if (parsed.Error is { } diagnostic) return new(diagnostic.Code, candidates, selected, diagnostic);

        var model = parsed.Declaration!;
        if (choice?.SourceAlias != null &&
            (model.Roots.GetValueOrDefault(choice.SourceAlias) != "source" ||
             model.Roots.GetValueOrDefault(choice.DocumentationAlias!) != "documentation"))
            choice = null;
        if (model.Roots.Count == 0 && (choice?.Source != null || choice?.Documentation != null))
            throw ArchiveError.Invalid();
        var bindings = model.Roots.Select(pair => new ConventionRoot(pair.Key, pair.Value,
            pair.Value == "source" ? choice?.Source : choice?.Documentation)).OrderBy(b => b.Role).ToArray();

        var indexes = new Dictionary<HarnessKey, int>();
        var items = new List<ConventionItem>();
        var checkedFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int unprocessed = 0;
        foreach (var entry in model.Entries.Values.OrderBy(e => e.Line).ThenBy(e => e.Key.Kind)
                     .ThenBy(e => e.Key.Id, StringComparer.Ordinal))
        {
            cancellation.ThrowIfCancellationRequested();
            var key = entry.Key;
            indexes.Add(key, items.Count);
            var path = entry.Path;
            int? root = path == null ? null : path.Alias == null ? selected :
                bindings.Single(b => b.Alias == path.Alias).Root;
            string status = path == null ? "declared" : root == null ? "unbound" :
                CheckTarget(root.Value, path.Relative, checkedFiles);
            if (status == "unknown") unprocessed++;
            // File-only keys contain paths. Use local indexes for links, never serialize those keys.
            var id = key.Kind is HarnessKind.Instruction or HarnessKind.Plan or HarnessKind.Tasks ? null : key.Id;
            if (status != "blocked" && entry.Caption != null) captions.Add(items.Count, entry.Caption);
            items.Add(new(items.Count, key.Kind.ToString().ToLowerInvariant(), id, path?.Alias,
                path != null && Allowed(path.Relative) && status != "blocked" ? path.Relative : null,
                root, status, entry.Line));
        }
        var links = model.Relations.Select(edge =>
            new ConventionLink(indexes[edge.From], indexes[edge.To], edge.Field, edge.Line)).ToArray();
        declaredEdges = links.Length;
        return new("valid", candidates, selected, null, model.ProjectId, bindings, items, links, unprocessed);
    }

    private string CheckTarget(int root, string path, Dictionary<string, string> checkedFiles)
    {
        if (!Allowed(path)) return "blocked";
        var key = root + ":" + path;
        if (checkedFiles.TryGetValue(key, out var status)) return status;
        // Reserve room for independent discovery even with a very large declaration.
        if (!known.ContainsKey(key) && FileCount >= DeclarationLimit)
        {
            reasons.Add($"선언 확인 단계 파일 항목 {DeclarationLimit}개");
            return "unknown";
        }
        if (!Room(0, file: true, node: !known.ContainsKey(key))) return "unknown";
        if (!known.ContainsKey(key)) declaredOnly.Add(key);
        probes++;
        try { status = roots[root].ContainsFile(path) ? "present" : "missing"; }
        catch (UnauthorizedAccessException) { status = "blocked"; }
        catch (IOException) { status = "unknown"; reasons.Add("선언 대상 확인 불가"); }
        checkedFiles.Add(key, status);
        return status;
    }
}
