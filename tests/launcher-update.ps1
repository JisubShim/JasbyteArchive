#requires -Version 7.4
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../scripts/LauncherUpdate.ps1"

# 실제 프로세스·포트에는 접근하지 않는다.
function Get-Process { $candidate }
function Get-NetTCPConnection { $listener }
$candidate = [pscustomobject]@{ Id=8; Path='sample.exe'; SessionId=[Diagnostics.Process]::GetCurrentProcess().SessionId }
$listener = [pscustomobject]@{ OwningProcess=8; LocalAddress='127.0.0.1'; LocalPort=8000 }
if ((Get-ArchiveTarget 'sample.exe').Id -ne 8) { throw '대상 식별 실패' }
foreach ($reason in 'path','port','session') {
    $listener.OwningProcess = if ($reason -eq 'port') { 9 } else { 8 }
    if ($reason -eq 'session') { $candidate.SessionId++ }
    $path = if ($reason -eq 'path') { 'other.exe' } else { 'sample.exe' }
    try { Get-ArchiveTarget $path; throw '대상 불일치를 허용했습니다.' }
    catch { if ($_.Exception.Message -notlike '실행기 위치*') { throw } }
}
$root = [IO.Directory]::CreateTempSubdirectory('jasbyte-pair-').FullName
try {
    foreach ($folder in 'backend','frontend/dist','stage/dist') {
        [void][IO.Directory]::CreateDirectory("$root/$folder")
    }
    [IO.File]::WriteAllText("$root/backend/JasbyteArchive.exe",'old')
    [IO.File]::WriteAllText("$root/frontend/dist/index.html",'old')
    [IO.File]::WriteAllText("$root/stage/dist/index.html",'new')
    try { Install-ArchivePair $root "$root/stage"; throw 'EXE 누락을 허용했습니다.' }
    catch [System.IO.FileNotFoundException] { }
    if ([IO.File]::ReadAllText("$root/backend/JasbyteArchive.exe") -ne 'old' -or
        [IO.File]::ReadAllText("$root/frontend/dist/index.html") -ne 'old') { throw '실패 후 복구 오류' }
    [IO.File]::WriteAllText("$root/stage/JasbyteArchive.exe",'new')
    Install-ArchivePair $root "$root/stage"
    if ([IO.File]::ReadAllText("$root/backend/JasbyteArchive.exe") -ne 'new' -or
        [IO.File]::ReadAllText("$root/frontend/dist/index.html") -ne 'new' -or
        [IO.File]::ReadAllText("$root/stage/previous/JasbyteArchive.exe") -ne 'old' -or
        [IO.File]::ReadAllText("$root/stage/previous/dist/index.html") -ne 'old') { throw '교체 또는 백업 오류' }
} finally {
    if ((Split-Path $root -Parent) -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        (Split-Path $root -Leaf) -like 'jasbyte-pair-*') {
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
Write-Host '실행기 식별·거부·실패 복구·교체 검사 통과'
