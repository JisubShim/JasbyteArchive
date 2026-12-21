using Microsoft.Extensions.FileProviders;

namespace JasbyteArchive.Api;

internal static class StaticUi
{
    private const string BuildHelp = "UI 빌드를 확인하세요. npm.cmd run build --workspace frontend";

    internal static string FindRoot(string baseDirectory)
    {
        var backend = new DirectoryInfo(baseDirectory);
        while (backend is not null && !File.Exists(Path.Join(backend.FullName, "JasbyteArchive.slnx")))
            backend = backend.Parent;
        if (backend?.Parent is null)
            throw new InvalidOperationException(BuildHelp);

        var frontend = new DirectoryInfo(Path.Join(backend.Parent.FullName, "frontend"));
        RejectLink(frontend);
        var dist = new DirectoryInfo(Path.Join(frontend.FullName, "dist"));
        CheckDirectory(dist);
        if (!File.Exists(Path.Join(dist.FullName, "index.html")))
            throw new InvalidOperationException(BuildHelp);
        return dist.FullName;
    }

    private static void RejectLink(FileSystemInfo entry)
    {
        if (!entry.Exists || entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidOperationException(BuildHelp);
    }

    private static void CheckDirectory(DirectoryInfo directory)
    {
        RejectLink(directory);
        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            if (entry is DirectoryInfo child)
                CheckDirectory(child);
            else
                RejectLink(entry);
        }
    }

    private static bool IsSafeFile(string path, string frontend)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            return false;
        for (var parent = file.Directory; parent is not null; parent = parent.Parent)
        {
            if (!parent.Exists || parent.Attributes.HasFlag(FileAttributes.ReparsePoint))
                return false;
            if (parent.FullName == frontend)
                return true;
        }
        return false;
    }

    internal static void Mount(WebApplication app, string dist)
    {
        var frontend = Directory.GetParent(dist)!.FullName;
        var files = new PhysicalFileProvider(dist);
        app.Lifetime.ApplicationStopped.Register(files.Dispose);
        app.UseWhen(context => !context.Request.Path.StartsWithSegments("/api"), ui =>
        {
            ui.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
            ui.Use(async (context, next) =>
            {
                // 빌드 확인 후에 추가된 링크도 정적 파일로 제공하지 않는다.
                var file = files.GetFileInfo(context.Request.Path.Value ?? "");
                if (file.PhysicalPath is not string path || !IsSafeFile(path, frontend))
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }
                await next(context);
            });
            ui.UseStaticFiles(new StaticFileOptions { FileProvider = files });
        });
    }
}
