namespace JasbyteArchive.Api.Services;

// Both indexes refer to the same response. Files point to items/nodes, relations to links/edges.
internal sealed record HarnessDifference(int? Declaration, int? Discovery, string State, string? Reason);
internal sealed record HarnessComparison(List<HarnessDifference> Files, List<HarnessDifference> Relations)
{
    private static string? Field(HarnessNode source, HarnessNode target, HarnessEdge edge)
    {
        if (source.Kind == "tool" && target.Kind == "instruction") return "instructions";
        if (source.Kind is "skill" or "spec" && target.Kind == "check" &&
            edge.Reason.StartsWith("명령 대상 · ", StringComparison.Ordinal)) return "checks";
        if (source.Kind == "spec" && edge.Reason == "문서 링크" && source.Root == target.Root &&
            Path.GetFileName(source.Path).Equals("spec.md", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(Path.GetDirectoryName(source.Path), Path.GetDirectoryName(target.Path),
                StringComparison.OrdinalIgnoreCase))
            return Path.GetFileName(target.Path).ToLowerInvariant() switch
            {
                "plan.md" => "plan", "tasks.md" => "tasks", _ => null
            };
        // Installed skills, general references and imports do not prove use or a requirement.
        return null;
    }

    internal static HarnessComparison? Create(ConventionReport data, List<HarnessNode> nodes,
        List<HarnessEdge> edges, bool partial)
    {
        if (data is not { Status: "valid", Items: { } items, Links: { } links }) return null;
        var files = new List<HarnessDifference>();
        var relations = new List<HarnessDifference>();
        var mapping = new int?[items.Count];
        var issues = new string?[items.Count];
        var owners = new Dictionary<int, int>();
        var paths = nodes.Where(n => n.Kind is not ("tool" or "scope"))
            .ToDictionary(n => n.Root + ":" + n.Path, StringComparer.OrdinalIgnoreCase);
        var declared = items.Where(i => i.Path != null && i.Root != null)
            .ToLookup(i => i.Root + ":" + i.Path, StringComparer.OrdinalIgnoreCase);
        string? gap = items.Any(i => i.Status == "unbound") ? "폴더 미연결" :
            partial ? "부분 분석" : null;

        static string? Problem(HarnessNode node) => node.Status switch
        {
            "entry" or "found" or "empty" or "unverified" => null,
            "missing" => "파일 누락", "blocked" => "접근 차단", "limit" => "한도 초과",
            "ambiguous" or "review" => "참조 불명확", "outside" => "범위 밖", _ => "읽기 미확인"
        };
        HarnessDifference Decide(int? declaration, int? discovery, string? issue)
        {
            bool both = declaration.HasValue && discovery.HasValue;
            if (!both) issue ??= gap;
            return new(declaration, discovery, issue != null ? "pending" :
                both ? "matched" : declaration.HasValue ? "declared" : "discovered", issue);
        }

        foreach (var item in items)
        {
            if (item.Kind == "agent")
            {
                mapping[item.Index] = item.Id == "codex" ? 0 : 1;
                continue;
            }
            string key = item.Root + ":" + item.Path;
            var issue = item.Status switch
            {
                "unbound" => "폴더 미연결", "blocked" => "접근 차단", "missing" => "파일 누락",
                "present" => null, _ => "확인 불가"
            };
            var found = paths.GetValueOrDefault(key);
            if (declared[key].Count() > 1)
            {
                issue = "같은 경로에 여러 선언";
                found = null;
            }
            if (found != null)
            {
                owners[found.Id] = item.Index;
                issue ??= Problem(found);
                if (issue == null) mapping[item.Index] = found.Id;
            }
            issues[item.Index] = issue;
            files.Add(Decide(item.Index, found?.Id, issue));
        }
        string? Ambiguity(HarnessNode n) => declared[n.Root + ":" + n.Path].Count() > 1 ?
            "같은 경로에 여러 선언" : null;
        foreach (var node in paths.Values)
            if (!owners.ContainsKey(node.Id))
                files.Add(Decide(null, node.Id, Problem(node) ?? Ambiguity(node)));

        var byRelation = edges.Select((edge, index) => (edge, index)).ToLookup(x =>
            (x.edge.From, x.edge.To, Field(nodes[x.edge.From], nodes[x.edge.To], x.edge)));
        // Inline hints can resolve at either root or beside the referring document.
        // A different unresolved example in that document says nothing about this relation.
        var uncertain = edges.Where(e => nodes[e.To].Status is "ambiguous" or "review")
            .ToLookup(e => e.From, e => nodes[e.To].Path);
        bool CouldReferTo(int from, ConventionItem target)
        {
            if (target.Path == null) return false;
            var source = nodes[from];
            var slash = source.Path.LastIndexOf('/');
            return uncertain[from].Any(hint => target.Path.Equals(hint, StringComparison.OrdinalIgnoreCase) ||
                (target.Root == source.Root && slash >= 0 &&
                 target.Path.Equals(source.Path[..(slash + 1)] + hint, StringComparison.OrdinalIgnoreCase)));
        }
        var paired = new HashSet<int>();
        var ambiguous = new HashSet<int>();
        for (int index = 0; index < links.Length; index++)
        {
            var link = links[index];
            string? issue = issues[link.From] ?? issues[link.To];
            int? match = null;
            if (mapping[link.From] is int from && mapping[link.To] is int to)
            {
                var candidates = byRelation[(from, to, link.Field)];
                if (candidates.Count() == 1)
                {
                    match = candidates.First().index;
                    paired.Add(match.Value);
                }
                else if (candidates.Any())
                {
                    issue = "여러 자동 근거";
                    foreach (var candidate in candidates) ambiguous.Add(candidate.index);
                }
            }
            if (match == null && issue == null && mapping[link.From] is int source &&
                CouldReferTo(source, items[link.To])) issue = "대상 경로 불명확";
            relations.Add(Decide(index, match, issue));
        }
        string? Issue(HarnessNode node) => Problem(node) ?? Ambiguity(node) ??
            (owners.TryGetValue(node.Id, out var owner) ? issues[owner] : null);
        for (int index = 0; index < edges.Count; index++)
        {
            if (paired.Contains(index)) continue;
            var edge = edges[index];
            // Report an unresolved target even when its parent has several declared identities.
            relations.Add(Decide(null, index, ambiguous.Contains(index) ? "여러 자동 근거" :
                Issue(nodes[edge.To]) ?? Issue(nodes[edge.From])));
        }
        return new(files, relations);
    }
}
