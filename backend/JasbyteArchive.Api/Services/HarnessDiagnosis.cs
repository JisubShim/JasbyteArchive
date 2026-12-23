namespace JasbyteArchive.Api.Services;

internal sealed record HarnessAlignment(int Pending, int Declared, int Discovered, int Covered, int Specs);
internal sealed record HarnessTotals(int Missing, HarnessAlignment? Alignment);
internal sealed record HarnessPoint(long Time, HarnessTotals Totals, int? NewMissing, int? Recovered);

// Paths stay inside this calculation. Only counts go into the archive summary.
internal static class HarnessDiagnosis
{
    private sealed class Files
    {
        public readonly HashSet<string> Missing = new(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Present = new(StringComparer.OrdinalIgnoreCase);

        public Files(HarnessReport report)
        {
            foreach (var node in report.Nodes)
                if (node.Kind is not ("tool" or "scope")) Add(node.Root, node.Path, node.Status);
            foreach (var item in report.Convention.Items ?? [])
                if (item.Root is int root && item.Path != null) Add(root, item.Path, item.Status);
        }

        private void Add(int root, string path, string status)
        {
            if (status == "missing") Missing.Add(root + ":" + path);
            if (status is "present" or "found" or "empty" or "unverified") Present.Add(root + ":" + path);
        }
    }

    private static HarnessAlignment? Alignment(HarnessReport report)
    {
        if (report.Comparison is not { } comparison ||
            report.Convention is not { Items: { } items, Links: { } links }) return null;
        int pending = 0, declared = 0, discovered = 0;
        foreach (var row in comparison.Files.Concat(comparison.Relations))
        {
            switch (row.State)
            {
                case "pending": pending++; break;
                case "declared": declared++; break;
                case "discovered": discovered++; break;
            }
        }
        var targets = links.Where(l => l.Field == "checks").ToLookup(l => l.From, l => items[l.To]);
        var specs = items.Where(i => i.Kind == "specification").ToArray();
        int covered = specs.Count(i => i.Status == "present" && targets.Contains(i.Index) &&
            targets[i.Index].All(t => t.Kind == "check" && t.Status == "present"));
        return new(pending, declared, discovered, covered, specs.Length);
    }

    internal static HarnessTotals Current(HarnessReport report) => new(new Files(report).Missing.Count, Alignment(report));

    internal static IEnumerable<HarnessPoint> Trend(IEnumerable<(long Time, HarnessReport Report)> observations)
    {
        Files? previous = null;
        foreach (var (time, report) in observations)
        {
            var files = new Files(report);
            yield return new(time, new(files.Missing.Count, Alignment(report)),
                previous == null ? null : files.Missing.Count(k => !previous.Missing.Contains(k)),
                previous?.Missing.Count(k => files.Present.Contains(k) && !files.Missing.Contains(k)));
            previous = files;
        }
    }
}
