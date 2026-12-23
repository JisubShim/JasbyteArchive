using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace JasbyteArchive.Launcher;

internal sealed class ArchiveWindow : Form
{
    private readonly Uri home;
    private readonly string profile;
    private readonly Action<string> browser;
    private readonly Action<string> alert;
    private readonly ToolStrip bar = new() { GripStyle = ToolStripGripStyle.Hidden, Padding = new(8, 4, 8, 4) };
    private readonly ToolStripButton back = new("←", null) { ToolTipText = "뒤로", Enabled = false };
    private readonly ToolStripButton forward = new("→", null) { ToolTipText = "앞으로", Enabled = false };
    private readonly Label status = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter };
    private readonly ToolStripButton retry = new("다시 시도") { Visible = false };
    private WebView2? view;
    internal CoreWebView2? Page => view?.CoreWebView2;

    internal ArchiveWindow(Uri home, string profile, Action<string> browser, Action<string> alert)
    {
        this.home = home;
        this.profile = profile;
        this.browser = browser;
        this.alert = alert;
        Text = "Jasbyte Archive";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new(420, 440);
        var bounds = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 820);
        Size = new(Math.Min(1360, bounds.Width - 36), Math.Min(920, bounds.Height - 44));
        BackColor = Color.FromArgb(252, 253, 252);
        bar.BackColor = BackColor;
        bar.ForeColor = Color.FromArgb(18, 92, 80);
        bar.RenderMode = ToolStripRenderMode.System;
        bar.Font = new Font("맑은 고딕", 10);
        back.Click += (_, _) => { if (Page?.CanGoBack == true) Page.GoBack(); };
        forward.Click += (_, _) => { if (Page?.CanGoForward == true) Page.GoForward(); };
        retry.Click += async (_, _) => await StartAsync();
        bar.Items.AddRange(new ToolStripItem[] { back, forward, new ToolStripSeparator() });
        bar.Items.Add("홈", null, (_, _) => Page?.Navigate(home.AbsoluteUri));
        bar.Items.Add("새로고침", null, (_, _) => Page?.Reload());
        bar.Items.Add(retry);
        var more = new ToolStripDropDownButton("더보기") { Alignment = ToolStripItemAlignment.Right };
        more.DropDownItems.Add("브라우저에서 열기", null, (_, _) => Outside(home.AbsoluteUri));
        more.DropDownItems.Add("구성 요소 라이선스", null, (_, _) => Notices());
        bar.Items.Add(more);
        Controls.Add(status);
        Controls.Add(bar);
        Shown += async (_, _) => await StartAsync();
        FormClosing += (_, e) =>
        {
            if (e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            Hide();
        };
    }

    internal void Restore()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        view?.Focus();
    }

    internal static bool Local(Uri origin, string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == origin.Scheme &&
        uri.Host == origin.Host && uri.Port == origin.Port && uri.UserInfo.Length == 0;

    internal static bool External(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" &&
        uri.Host.Length > 0 && uri.UserInfo.Length == 0;

    private void Outside(string url)
    {
        if (!External(url)) return;
        try { browser(url); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or FileNotFoundException)
        { alert("기본 브라우저를 열 수 없습니다."); }
    }

    private async Task StartAsync()
    {
        retry.Visible = false;
        status.Text = "Jasbyte Archive를 여는 중…";
        status.Visible = true;
        back.Enabled = forward.Enabled = false;
        view?.Dispose();
        view = null;
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile);
            if (IsDisposed) return;
            var control = new WebView2 { Dock = DockStyle.Fill, AllowExternalDrop = false, Visible = false };
            view = control;
            Controls.Add(control);
            control.BringToFront();
            await control.EnsureCoreWebView2Async(environment);
            if (IsDisposed || control != view) return;
            var core = control.CoreWebView2;
            Configure(core, environment);
            core.HistoryChanged += (_, _) =>
            {
                back.Enabled = core.CanGoBack;
                forward.Enabled = core.CanGoForward;
            };
            core.NavigationCompleted += (_, args) =>
            {
                if (control != view || IsDisposed) return;
                if (args.IsSuccess)
                {
                    status.Visible = false;
                    control.Visible = true;
                    control.Focus();
                }
                else if (args.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled && !control.Visible)
                    BeginInvoke(() => { if (!IsDisposed && view == control) Unavailable(); });
            };
            core.ProcessFailed += (_, args) =>
            {
                if (args.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited
                    or CoreWebView2ProcessFailedKind.RenderProcessExited)
                    BeginInvoke(() => { if (!IsDisposed && view == control) Unavailable(); });
            };
            core.Navigate(home.AbsoluteUri);
        }
        catch (Exception e) when (e is COMException or WebView2RuntimeNotFoundException or IOException
            or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotSupportedException
            or DllNotFoundException or BadImageFormatException or TypeInitializationException)
        {
            if (!IsDisposed) Unavailable();
        }
    }

    private void Unavailable()
    {
        view?.Dispose();
        view = null;
        back.Enabled = forward.Enabled = false;
        status.Text = "앱 화면을 열 수 없습니다. WebView2 Runtime과 폴더 권한을 확인하세요.\n" +
            "다시 시도하거나 더보기에서 브라우저로 열 수 있습니다.";
        status.Visible = retry.Visible = true;
    }

    private void Configure(CoreWebView2 core, CoreWebView2Environment environment)
    {
        var settings = core.Settings;
        settings.AreHostObjectsAllowed = false;
        settings.IsWebMessageEnabled = false;
        settings.AreDevToolsEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsBuiltInErrorPageEnabled = false;

        core.NavigationStarting += (_, args) => args.Cancel = !Local(home, args.Uri);
        core.FrameNavigationStarting += (_, args) => args.Cancel = true;
        core.LaunchingExternalUriScheme += (_, args) => args.Cancel = true;
        core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
        core.NewWindowRequested += (_, args) =>
        {
            args.Handled = true;
            if (!args.IsUserInitiated || !Local(home, core.Source)) return;
            var url = args.Uri;
            if (Local(home, url)) BeginInvoke(() => { if (core == Page) core.Navigate(url); });
            else if (External(url)) BeginInvoke(() => Outside(url));
        };
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
            CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += (_, args) =>
        {
            var url = args.Request.Uri;
            if (Local(home, url) || url.StartsWith("data:", StringComparison.Ordinal) ||
                url.StartsWith("blob:" + home.AbsoluteUri, StringComparison.Ordinal)) return;
            args.Response = environment.CreateWebResourceResponse(null, 403, "Forbidden", "");
        };
    }

    // Query the same cancellable event the editors use for page changes. No document content crosses the bridge.
    internal async Task<bool> CanQuitAsync(bool update)
    {
        if (view == null || !view.Visible && status.Visible) return true;
        bool clean = false;
        try
        {
            if (Page is { } page && Local(home, page.Source))
                clean = await page.ExecuteScriptAsync("window.dispatchEvent(new Event('beforeunload',{cancelable:true}))")
                    .WaitAsync(TimeSpan.FromSeconds(3)) == "true";
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or TimeoutException) { }
        if (clean) return true;
        Restore();
        if (update)
        {
            alert("저장하지 않은 변경이 있거나 상태를 확인하지 못해 갱신을 중단했습니다. 저장 후 다시 시도하세요.");
            return false;
        }
        return MessageBox.Show(this, "저장하지 않은 내용이 사라질 수 있습니다. 앱을 종료할까요?",
            Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    private void Notices()
    {
        using var dialog = new Form { Text = "Microsoft WebView2", Size = new(680, 500),
            StartPosition = FormStartPosition.CenterParent };
        string Read(string name)
        {
            using var stream = typeof(ArchiveWindow).Assembly.GetManifestResourceStream("WebView2." + name + ".txt")!;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        dialog.Controls.Add(new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill, Text = (Read("LICENSE") + "\n\n" + Read("NOTICE")).ReplaceLineEndings() });
        dialog.ShowDialog(this);
    }
}
