using JasbyteArchive.Api;
using JasbyteArchive.Api.Domain;
using Microsoft.AspNetCore.Builder;

namespace JasbyteArchive.Launcher;

internal static class DesktopHost
{
    internal static string PrepareData(string? configured, string profile)
    {
        try
        {
            if (configured is null)
            {
                var documents = Path.Join(profile, "Documents");
                var path = ArchiveSettings.ExternalPath(Path.Join(documents, "JasbyteArchiveData"));
                configured = ArchiveSettings.EnsureChild(Path.GetDirectoryName(path)!, Path.GetFileName(path));
            }

            var settings = new ArchiveSettings(configured);
            settings.Initialize();
            return settings.Root;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw ArchiveError.Storage();
        }
    }

    internal static WebApplication CreateServer()
    {
        LocalServer.ValidateSettings(Environment.GetEnvironmentVariable);
        var data = PrepareData(Environment.GetEnvironmentVariable("ARCHIVE_DATA_DIR"),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        return LocalServer.Create(ServerMode.Built, AppContext.BaseDirectory, dataDirectory: data);
    }

    internal static void Run(string name, Func<WebApplication> createServer, Action<EventWaitHandle> runTray)
    {
        using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, name, out var first);
        if (!first)
        {
            signal.Set();
            return;
        }

        var server = createServer();
        try
        {
            server.StartAsync().GetAwaiter().GetResult();
            try { runTray(signal); }
            finally { server.StopAsync().GetAwaiter().GetResult(); }
        }
        finally { server.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
    }
}
