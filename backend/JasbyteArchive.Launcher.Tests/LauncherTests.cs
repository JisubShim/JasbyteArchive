using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using JasbyteArchive.Api;
using JasbyteArchive.Api.Domain;
using Microsoft.AspNetCore.Builder;
using Xunit;

namespace JasbyteArchive.Launcher.Tests;

public sealed class LauncherTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("jasbyte-launcher-");
    private readonly string name = @"Local\JasbyteArchive.Tests." + Guid.NewGuid();
    public void Dispose() => root.Delete(true);

    [Fact]
    public void OnlyTheDefaultDataFolderIsCreatedAndReused()
    {
        var documents = root.CreateSubdirectory("Documents");
        var custom = root.CreateSubdirectory("explicit");
        var missing = Path.Join(root.FullName, "missing");
        Assert.Equal(custom.FullName, DesktopHost.PrepareData(custom.FullName, root.FullName));
        foreach (var path in new[] { missing, "relative", "", AppContext.BaseDirectory })
            Assert.Throws<ArchiveError>(() => DesktopHost.PrepareData(path, root.FullName));
        Assert.False(Directory.Exists(missing));
        Assert.Empty(documents.GetFileSystemInfos());

        var path1 = DesktopHost.PrepareData(null, root.FullName);
        Assert.Equal(Path.Join(documents.FullName, "JasbyteArchiveData"), path1);
        var file = Path.Join(path1, "vault", "notes", "example.md");
        File.WriteAllText(file, "synthetic");
        Assert.Equal(path1, DesktopHost.PrepareData(null, root.FullName));
        Assert.Equal("synthetic", File.ReadAllText(file));
    }

    private WebApplication Server(int port)
    {
        var backend = root.CreateSubdirectory("code/backend");
        File.WriteAllText(Path.Join(backend.FullName, "JasbyteArchive.slnx"), "");
        var dist = root.CreateSubdirectory("code/frontend/dist");
        File.WriteAllText(Path.Join(dist.FullName, "index.html"), "launcher test");
        return LocalServer.Create(ServerMode.Built, backend.FullName, port, root.CreateSubdirectory("data").FullName);
    }

    [Fact]
    public void FailureNeverOpensAnUnrelatedServerOrLeavesTheSignalBehind()
    {
        var shown = false;
        using var occupied = new TcpListener(IPAddress.Loopback, 0);
        occupied.Start();
        var port = ((IPEndPoint)occupied.LocalEndpoint).Port;
        Assert.ThrowsAny<IOException>(() => DesktopHost.Run(name, () => Server(port), _ => shown = true));
        Assert.Throws<InvalidOperationException>(() => DesktopHost.Run(name,
            () => LocalServer.Create(ServerMode.Built, root.FullName, 0), _ => shown = true));
        Assert.False(shown);
        Assert.False(EventWaitHandle.TryOpenExisting(name, out _));
        Assert.True(occupied.Server.IsBound);
    }

    [Fact]
    public async Task SecondLaunchReopensTheReadyHostAndTrayQuitReleasesIt()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { ExerciseTray(); done.SetResult(); }
            catch (Exception error) { done.SetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
    }

    private void ExerciseTray()
    {
        var server = Server(0);
        var lifetime = server.Lifetime;
        var opens = 0;
        var port = 0;
        var errors = new List<string>();
        DesktopHost.Run(name, () => server, signal =>
        {
            var url = new Uri(Assert.Single(server.Urls));
            port = url.Port;
            using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = url };
            client.DefaultRequestHeaders.Host = "127.0.0.1:8000";
            void Open()
            {
                opens++;
                if (opens == 1) throw new Win32Exception();
            }

            using var tray = new TrayContext(signal, Open, errors.Add);
            tray.Open.PerformClick();
            Assert.Equal(2, opens);
            DesktopHost.Run(name, () => throw new InvalidOperationException(), _ => Assert.Fail("duplicate tray"));
            using var check = new System.Windows.Forms.Timer { Interval = 50 };
            var ticks = 0;
            check.Tick += (_, _) =>
            {
                if (opens == 3 || ++ticks > 80) tray.Quit.PerformClick();
            };
            check.Start();
            Application.Run(tray);
            Assert.Equal(3, opens);
            Assert.Contains("http://127.0.0.1:8000/", Assert.Single(errors));
            Assert.True(lifetime.ApplicationStarted.IsCancellationRequested);
            Assert.False(lifetime.ApplicationStopped.IsCancellationRequested);
            using var response = client.Send(new HttpRequestMessage(HttpMethod.Get, "/"));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        });
        Assert.True(lifetime.ApplicationStopped.IsCancellationRequested);
        Assert.False(EventWaitHandle.TryOpenExisting(name, out _));
        using var again = new TcpListener(IPAddress.Loopback, port);
        again.Start();
    }
}
