using JasbyteArchive.Api;
using Xunit;

namespace JasbyteArchive.Launcher.Tests;

public sealed class ArchiveWindowTests
{
    [Theory]
    [InlineData("http://127.0.0.1:8000/harness/", true, true)]
    [InlineData("https://example.org/", false, true)]
    [InlineData("http://127.0.0.1:8001/", false, true)]
    [InlineData("http://127.0.0.1:8000.example.org/", false, false)]
    [InlineData("http://127.0.0.1.example.org:8000/", false, true)]
    [InlineData("http://127.0.0.1:8000@outside.invalid/", false, false)]
    [InlineData("http://user@127.0.0.1:8000/", false, false)]
    [InlineData("file:///C:/Windows/", false, false)]
    [InlineData("custom://open", false, false)]
    [InlineData("javascript:void(0)", false, false)]
    public void OnlyTheBoundOriginIsInternal(string url, bool local, bool http)
    {
        Assert.Equal(local, ArchiveWindow.Local(new Uri(Program.Home), url));
        Assert.Equal(http, ArchiveWindow.External(url));
    }

    [Fact]
    public void RedistributionNoticesAreEmbedded()
    {
        var resources = typeof(ArchiveWindow).Assembly.GetManifestResourceNames();
        Assert.Contains("WebView2.LICENSE.txt", resources);
        Assert.Contains("WebView2.NOTICE.txt", resources);
    }

    [Fact]
    public async Task ActualViewKeepsInputGuardsExitAndBlocksOtherOrigins()
    {
        var root = Directory.CreateTempSubdirectory("archive-window-");
        var backend = root.CreateSubdirectory("app/backend");
        var dist = root.CreateSubdirectory("app/frontend/dist");
        File.WriteAllText(Path.Join(backend.FullName, "JasbyteArchive.slnx"), "");
        File.WriteAllText(Path.Join(dist.FullName, "index.html"), """
            <!doctype html><title>App</title><input id="draft">
            <script>addEventListener('beforeunload',e=>{ if(draft.value) e.preventDefault() })</script>
            """);
        var token = TestContext.Current.CancellationToken;
        await using var app = LocalServer.Create(ServerMode.Built, backend.FullName, 0,
            root.CreateSubdirectory("data").FullName);
        await app.StartAsync(token);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var origin = new Uri(app.Urls.Single());
                var alerts = new List<string>();
                using var window = new ArchiveWindow(origin, Path.Join(root.FullName, "profile"),
                    _ => Assert.Fail("unexpected browser"), alerts.Add)
                    { StartPosition = FormStartPosition.Manual, Location = new(-8000, -8000), ShowInTaskbar = false };
                Exception? failure = null;
                window.Shown += async (_, _) =>
                {
                    try
                    {
                        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(22));
                        while (window.Page?.DocumentTitle != "App")
                            await Task.Delay(100, timeout.Token);
                        var page = window.Page;
                        Assert.False(page.Settings.AreHostObjectsAllowed);
                        Assert.False(page.Settings.IsWebMessageEnabled);
                        Assert.True(await window.CanQuitAsync(true));
                        var result = await page.ExecuteScriptAsync("draft.value='unsaved'");
                        Assert.Equal("\"unsaved\"", result);
                        window.Close();
                        Assert.False(window.Visible);
                        Assert.False(window.IsDisposed);
                        Assert.False(await window.CanQuitAsync(true));
                        Assert.True(window.Visible);
                        Assert.Single(alerts);
                        Assert.Equal("\"unsaved\"", await page.ExecuteScriptAsync("draft.value"));
                        await page.ExecuteScriptAsync("draft.value=''");
                        var rejected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        page.NavigationStarting += (_, args) =>
                        {
                            if (args.Cancel) rejected.TrySetResult();
                        };
                        page.Navigate("http://127.0.0.1:1/blocked");
                        await rejected.Task.WaitAsync(timeout.Token);
                        Assert.True(ArchiveWindow.Local(origin, page.Source));
                        Assert.True(await window.CanQuitAsync(true));
                        window.WindowState = FormWindowState.Minimized;
                        window.Restore();
                        Assert.Equal(FormWindowState.Normal, window.WindowState);
                    }
                    catch (Exception error) { failure = error; }
                    finally { Application.ExitThread(); }
                };
                window.Restore();
                Application.Run();
                if (failure != null) done.SetException(failure);
                else done.SetResult();
            }
            catch (Exception e) { done.SetException(e); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        try
        {
            thread.Start();
            await done.Task.WaitAsync(TimeSpan.FromSeconds(35), token);
        }
        finally
        {
            await app.StopAsync(CancellationToken.None);
            // WebView2 can release the isolated profile shortly after the UI thread exits.
            for (int i=0; i<30; i++)
            {
                try { root.Delete(true); break; }
                catch (IOException) when (i<29) { await Task.Delay(150, CancellationToken.None); }
                catch (UnauthorizedAccessException) when (i<29) { await Task.Delay(150, CancellationToken.None); }
            }
        }
    }
}
