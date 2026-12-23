using System.Security.Cryptography;
using System.Text;

namespace JasbyteArchive.Api.Services;

// Deterministic within one connection. A key only locates an entry in a fresh, authorized scan.
internal sealed record HarnessFile(Guid Key, int Root, string Path, string Kind)
{
    internal static HarnessFile[] List(Guid project, HarnessReport report)
    {
        Dictionary<string, HarnessFile> files = new(StringComparer.OrdinalIgnoreCase);
        void Add(int root, string path, string kind)
        {
            if (!path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return;
            var identity = $"{root}:{path}";
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{project:N}:{identity}"));
            files.TryAdd(identity, new(new Guid(hash.AsSpan(0, 16)), root, path, kind));
        }

        if (report.Convention.Status == "valid")
            foreach (var item in report.Convention.Items ?? [])
                if (item is { Root: int root, Path: string path, Status: "present" })
                    Add(root, path, item.Kind);
        foreach (var node in report.Nodes)
            if (node.Status is "found" or "empty")
                Add(node.Root, node.Path, node.Kind);
        return files.Values.ToArray();
    }
}
