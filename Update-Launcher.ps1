#requires -Version 7.4
[CmdletBinding()]
param([switch]$Apply)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (!$IsWindows) { throw 'Windows x64에서 실행하세요.' }
. "$PSScriptRoot/scripts/LauncherUpdate.ps1"

$destination = $PSScriptRoot
$expected = Join-Path $destination 'backend/JasbyteArchive.exe'
$target = Get-ArchiveTarget $expected
if (!$Apply) {
    if ($target) { Write-Host "갱신할 때 종료할 실행기 PID $($target.Id)" }
    else { Write-Host '실행기와 8000번 포트가 비어 있습니다.' }
    return
}
$version = git -C $destination rev-parse HEAD
if (git -C $destination status --porcelain) { throw '검증한 커밋에서 갱신하세요.' }
foreach ($item in 'backend','frontend','backend/JasbyteArchive.exe','frontend/dist','frontend/dist/index.html') {
    if ((Get-Item -LiteralPath "$destination/$item" -Force).LinkType) { throw '연결된 위치는 갱신하지 않습니다.' }
}
if (git -C $destination ls-files -- backend/JasbyteArchive.exe frontend/dist) { throw '산출물이 추적 중입니다.' }
foreach ($item in 'backend/JasbyteArchive.exe','frontend/dist/index.html') {
    git -C $destination check-ignore -q -- $item
}

& "$destination/Prepare-Dev.ps1" -Web -Run {
    param($copy)
    if ((git rev-parse HEAD) -ne $version) { throw '빌드 대상이 변경됐습니다.' }
    & "$copy/Build-Launcher.ps1"
    node tests/check-public.mjs
    $binary = "$copy/backend/JasbyteArchive.exe"
    $release = "$copy/backend/JasbyteArchive.Launcher/bin/Release/net10.0-windows/win-x64"
    node -e "const fs=require('node:fs'),exe=fs.readFileSync(process.argv[1]);
        for (const name of ['JasbyteArchive','JasbyteArchive.Api']) {
            const dll=fs.readFileSync(process.argv[2]+'/'+name+'.dll');
            if (!dll.length || !exe.includes(dll)) throw Error(name+' DLL mismatch');
        }" $binary $release
    if (!(Test-Path "$copy/frontend/dist/index.html" -PathType Leaf)) { throw '빌드 화면이 없습니다.' }
    $gitDir = git -C $destination rev-parse --absolute-git-dir
    $stage = Join-Path $gitDir "jasbyte-update-$([guid]::NewGuid())"
    [void][IO.Directory]::CreateDirectory($stage)
    Copy-Item -LiteralPath $binary -Destination $stage
    Copy-Item -LiteralPath "$copy/frontend/dist" -Destination $stage -Recurse
    if ((git -C $destination rev-parse HEAD) -ne $version -or (git -C $destination status --porcelain) -or
        (git status --porcelain)) { throw '빌드 중 소스가 변경됐습니다.' }
    Stop-ArchiveTray $expected
    if (Get-ArchiveTarget $expected) { throw '실행기가 다시 시작됐습니다.' }
    Install-ArchivePair $destination $stage
}
