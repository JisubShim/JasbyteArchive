using System.Diagnostics;
using JasbyteArchive.Api.Domain;

namespace JasbyteArchive.Launcher;

internal static class Program
{
    private const string Signal = @"Local\JasbyteArchive.Open.8000";
    internal const string Home = "http://127.0.0.1:8000/";

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--mcp"]) return McpServerHost.RunAsync().GetAwaiter().GetResult();
        if (args.Length != 0) return 1;
        ApplicationConfiguration.Initialize();
        try
        {
            DesktopHost.Run(Signal, DesktopHost.CreateServer, signal =>
            {
                var profile = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "JasbyteArchive", "WebView2");
                using var window = new ArchiveWindow(new Uri(Home), profile, OpenBrowser, Alert);
                using var tray = new TrayContext(signal, window.Restore, Alert, window.CanQuitAsync,
                    () => OpenBrowser(Home));
                Application.Run(tray);
            });
            return 0;
        }
        catch (Exception error)
        {
            Alert(error switch
            {
                ArchiveError => "데이터 폴더를 열 수 없습니다. ARCHIVE_DATA_DIR과 폴더 권한을 확인하세요.",
                IOException => "로컬 서버를 시작할 수 없습니다. 8000번 포트를 사용 중인 프로그램을 확인하세요.",
                InvalidOperationException => "실행 설정과 화면 빌드를 확인하세요. 클론의 backend 폴더에서 실행하세요.",
                UnauthorizedAccessException => "실행 파일과 데이터 폴더의 접근 권한을 확인하세요.",
                _ => "실행기를 시작할 수 없습니다. 실행 환경을 확인하고 다시 시도하세요."
            });
            return 1;
        }
    }

    private static void OpenBrowser(string address)
    {
        using var browser = Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
    }

    private static void Alert(string message) =>
        MessageBox.Show(message, "Jasbyte Archive", MessageBoxButtons.OK, MessageBoxIcon.Warning);
}
