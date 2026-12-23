using System.ComponentModel;

namespace JasbyteArchive.Launcher;

internal sealed class TrayContext : ApplicationContext
{
    private readonly ContextMenuStrip menu = new();
    private readonly NotifyIcon icon;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 350 };
    internal ToolStripItem Open { get; }
    internal ToolStripItem Quit { get; }

    private readonly EventWaitHandle? update;
    public TrayContext(EventWaitHandle signal, Action showWindow, Action<string> alert,
        Func<bool, Task<bool>>? canQuit = null, Action? browser = null)
    {
        void OpenWith(Action action)
        {
            try { action(); }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException or FileNotFoundException)
            {
                alert($"창을 열 수 없습니다. {Program.Home} 주소를 직접 열거나 트레이에서 다시 시도하세요.");
            }
        }

        bool checking = false;
        async void RequestExit(bool forUpdate)
        {
            if (checking) return;
            checking = true;
            try
            {
                if (canQuit == null || await canQuit(forUpdate)) ExitThread();
            }
            catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException)
            { alert("창의 상태를 확인하지 못했습니다. 작업 내용을 저장하고 다시 시도하세요."); }
            finally { checking = false; }
        }
        Open = menu.Items.Add("Jasbyte Archive 열기", null, (_, _) => OpenWith(showWindow));
        if (browser != null) menu.Items.Add("브라우저에서 열기", null, (_, _) => OpenWith(browser));
        if (canQuit != null)
            update = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\JasbyteArchive.Update.{Environment.ProcessId}");
        menu.Items.Add(new ToolStripSeparator());
        Quit = menu.Items.Add("종료", null, (_, _) => RequestExit(false));
        icon = new NotifyIcon
        {
            Text = "Jasbyte Archive",
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application,
            ContextMenuStrip = menu,
            Visible = true
        };
        icon.DoubleClick += (_, _) => OpenWith(showWindow);
        timer.Tick += (_, _) =>
        {
            if (signal.WaitOne(0)) OpenWith(showWindow);
            if (update?.WaitOne(0) == true) RequestExit(true);
        };
        timer.Start();
        OpenWith(showWindow);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            update?.Dispose();
            icon.Visible = false;
            icon.Dispose();
            menu.Dispose();
        }
        base.Dispose(disposing);
    }
}
