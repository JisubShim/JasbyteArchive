using JasbyteArchive.Api;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;

namespace JasbyteArchive.Launcher;

internal sealed class WindowsHarnessProtection : IHarnessProtection
{
    public byte[] Protect(byte[] bytes, byte[] scope) =>
        ProtectedData.Protect(bytes, scope, DataProtectionScope.CurrentUser);
    public byte[] Unprotect(byte[] bytes, byte[] scope) =>
        ProtectedData.Unprotect(bytes, scope, DataProtectionScope.CurrentUser);
}

internal static class DesktopHost
{
    internal static string PrepareData(string? configured, string profile)
    {
        try
        {
            var path = ArchiveSettings.DataPath(configured, profile, createDefault: true);
            var settings = new ArchiveSettings(path);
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
        var app = LocalServer.Create(ServerMode.Built, AppContext.BaseDirectory, dataDirectory: data,
            pickProject: PickProjectAsync, protection: new WindowsHarnessProtection());
        McpPipe.Attach(app, McpConsent.ReviewAsync);
        return app;
    }

    private static Task<string?> PickProjectAsync()
    {
        var result = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                using var dialog = new FolderBrowserDialog
                {
                    Description = "Jasbyte Archive · 지침, 스킬, 참조 문서와 검사 경로를 읽을 로컬 프로젝트 선택",
                    UseDescriptionForTitle = true, ShowNewFolderButton = false,
                    AddToRecent = false
                };
                result.SetResult(dialog.ShowDialog() == DialogResult.OK ? dialog.SelectedPath : null);
            }
            catch (Exception error) { result.SetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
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
