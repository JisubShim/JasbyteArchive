using System.ComponentModel;

namespace JasbyteArchive.Launcher;

internal sealed class TrayContext : ApplicationContext
{
    private readonly ContextMenuStrip menu = new();
    private readonly NotifyIcon icon;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 350 };
    internal ToolStripItem Open { get; }
    internal ToolStripItem Quit { get; }

    public TrayContext(EventWaitHandle signal, Action openBrowser, Action<string> alert)
    {
        void ShowHome()
        {
            try { openBrowser(); }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException or FileNotFoundException)
            {
                alert($"기본 브라우저를 열 수 없습니다. {Program.Home} 주소를 직접 열거나 트레이에서 다시 시도하세요.");
            }
        }

        Open = menu.Items.Add("Jasbyte Archive 열기", null, (_, _) => ShowHome());
        menu.Items.Add(new ToolStripSeparator());
        Quit = menu.Items.Add("종료", null, (_, _) => ExitThread());
        icon = new NotifyIcon
        {
            Text = "Jasbyte Archive",
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application,
            ContextMenuStrip = menu,
            Visible = true
        };
        icon.DoubleClick += (_, _) => ShowHome();
        timer.Tick += (_, _) =>
        {
            if (signal.WaitOne(0)) ShowHome();
        };
        timer.Start();
        ShowHome();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            icon.Visible = false;
            icon.Dispose();
            menu.Dispose();
        }
        base.Dispose(disposing);
    }
}
