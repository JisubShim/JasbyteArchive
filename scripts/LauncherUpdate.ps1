function Get-ArchiveTarget([string]$ExpectedPath) {
    $apps = @(Get-Process -Name JasbyteArchive -ErrorAction SilentlyContinue)
    $ports = @(Get-NetTCPConnection -State Listen -ErrorAction Stop | Where-Object LocalPort -eq 8000)
    if (!$apps.Count -and !$ports.Count) { return }
    if ($apps.Count -ne 1 -or $apps[0].Path -ne $ExpectedPath -or
        $apps[0].SessionId -ne [Diagnostics.Process]::GetCurrentProcess().SessionId -or
        $ports.Count -ne 1 -or $ports[0].LocalAddress -ne '127.0.0.1' -or
        $ports[0].OwningProcess -ne $apps[0].Id) {
        throw '실행기 위치, 세션 또는 포트 소유자를 확인할 수 없어 중단합니다.'
    }
    return $apps[0]
}

function Stop-ArchiveTray([string]$ExpectedPath) {
    $app = Get-ArchiveTarget $ExpectedPath
    if (!$app) { return }
    if (!('ArchiveTrayWindow' -as [type])) {
        Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
public static class ArchiveTrayWindow {
    delegate bool Visitor(IntPtr hwnd, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(int thread, Visitor visit, IntPtr data);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern int GetClassName(IntPtr hwnd, StringBuilder text, int size);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr hwnd, out int pid);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(int thread, int msg, IntPtr w, IntPtr l);

    public static void Quit(Process app) {
        var found = new HashSet<int>();
        foreach (ProcessThread thread in app.Threads) {
            EnumThreadWindows(thread.Id, (hwnd, data) => {
                var name = new StringBuilder(256);
                if (GetClassName(hwnd, name, name.Capacity) > 0 &&
                    name.ToString().StartsWith("WindowsForms10.", StringComparison.Ordinal)) {
                    int tid = GetWindowThreadProcessId(hwnd, out int pid);
                    if (pid == app.Id && tid == thread.Id) found.Add(tid);
                }
                return true;
            }, IntPtr.Zero);
        }
        if (found.Count != 1 || app.HasExited) throw new InvalidOperationException("UI thread ambiguous");
        foreach (int tid in found)
            if (!PostThreadMessage(tid, 0x0012, IntPtr.Zero, IntPtr.Zero))
                throw new InvalidOperationException("WM_QUIT failed");
    }
}
"@
    }
    $request = $null
    if ([Threading.EventWaitHandle]::TryOpenExisting("Local\JasbyteArchive.Update.$($app.Id)", [ref]$request)) {
        try { [void]$request.Set() }
        finally { $request.Dispose() }
    } else {
        # Older launchers only own a tray icon. Never bypass a window's unsaved-change guard.
        if ($app.MainWindowHandle -ne [IntPtr]::Zero) { throw '앱 창에서 저장 후 종료하세요.' }
        [ArchiveTrayWindow]::Quit($app)
    }
    if (!$app.WaitForExit(15000) -or (Get-ArchiveTarget $ExpectedPath)) {
        throw '실행기 종료 또는 포트 해제를 확인하지 못했습니다. 편집 중인 내용을 저장하고 다시 시도하세요.'
    }
}

function Install-ArchivePair([string]$Root, [string]$Stage) {
    $exe = Join-Path $Root 'backend/JasbyteArchive.exe'
    $dist = Join-Path $Root 'frontend/dist'
    $old = Join-Path $Stage 'previous'
    [void][IO.Directory]::CreateDirectory($old)
    [IO.Directory]::Move($dist, "$old/dist")
    try {
        [IO.Directory]::Move("$Stage/dist", $dist)
        try {
            [IO.File]::Replace("$Stage/JasbyteArchive.exe", $exe, "$old/JasbyteArchive.exe")
        } catch {
            [IO.Directory]::Move($dist, "$Stage/dist")
            throw
        }
    } catch {
        [IO.Directory]::Move("$old/dist", $dist)
        throw
    }
    Write-Host "교체 완료. 이전 파일은 $old 에 보관했습니다."
}
