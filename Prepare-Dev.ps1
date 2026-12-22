#requires -Version 7.4
[CmdletBinding()]
param(
    [switch]$Web,
    [switch]$Server,
    [switch]$Browser,
    [switch]$Fresh,
    [scriptblock]$Run
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (!$IsWindows) { throw 'Windows x64에서 실행하세요.' }
if ($Browser) { $Web = $true }
if (!$Fresh -and !$Web -and !$Server) { $Web = $Server = $true }

function Get-InputKey([string[]]$Patterns, [string]$Version) {
    $inputs = git ls-files -- $Patterns
    if (!$inputs) { throw '의존성 파일을 찾을 수 없습니다.' }
    $hashes = (Get-FileHash -LiteralPath $inputs).Hash
    return "$Version $($hashes -join ' ')"
}

Push-Location -LiteralPath $PSScriptRoot
try {
    if ((node -v) -notmatch '^v26\.' -or (npm.cmd -v) -notmatch '^11\.' -or (dotnet --version) -notmatch '^10\.') {
        throw 'Node 26, npm 11, .NET 10 SDK가 필요합니다.'
    }
    $root = $null
    $gitDir = git rev-parse --absolute-git-dir
    $lock = $null
    $lock = [IO.File]::Open((Join-Path $gitDir 'jasbyte-dev.lock'), 'OpenOrCreate', 'Write', 'None')
    $head = git rev-parse HEAD
    if (git ls-files --others --exclude-standard) { throw '누락을 막기 위해 검토한 새 파일을 먼저 git add 하세요.' }
    if (git ls-files -u) { throw '먼저 Git 충돌을 해결하세요.' }
    $change = git status --porcelain
    if ($Fresh -and $change) { throw '전체 검사는 변경을 커밋한 뒤 실행하세요.' }
    # create는 stash 목록이나 작업 트리를 바꾸지 않고 추적 중인 변경의 임시 객체만 만든다.
    $snapshot = if ($change) { git stash create } else { $head }
    if (!$snapshot) { throw '현재 변경을 담은 Git 객체를 만들지 못했습니다.' }

    $pointer = Join-Path $gitDir 'jasbyte-dev.path'
    if (!$Fresh -and (Test-Path -LiteralPath $pointer)) {
        $root = [IO.File]::ReadAllText($pointer)
        if (!(Test-Path -LiteralPath $root)) { $root = $null }
    }
    if (!$root) {
        $root = [IO.Directory]::CreateTempSubdirectory('jasbyte-dev-').FullName
        git clone --quiet --no-hardlinks -- $PSScriptRoot $root
        [IO.File]::WriteAllText("$root/.git/jasbyte-origin", $gitDir)
        if (!$Fresh) { [IO.File]::WriteAllText($pointer, $root) }
    }
    if ([IO.Path]::GetDirectoryName($root) -ne [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -or
        (Get-Item -LiteralPath $root -Force).LinkType -or [IO.File]::ReadAllText("$root/.git/jasbyte-origin") -ne $gitDir) {
        throw '이 클론에 연결된 임시 검사 사본이 아닙니다.'
    }
    Set-Location -LiteralPath $root
    if (git status --porcelain) { throw '검사 사본에 변경이 있어 보존합니다. 별도 사본을 확인하세요.' }
    if ([IO.Path]::GetFullPath((git rev-parse --absolute-git-dir)) -ne [IO.Path]::GetFullPath("$root/.git")) {
        throw '검사 사본의 Git 경로를 확인하세요.'
    }
    if ((git rev-parse HEAD) -ne $snapshot) {
        git fetch --quiet --no-tags -- $PSScriptRoot $snapshot
        git switch --quiet --detach $snapshot
    }
    if ((git rev-parse HEAD) -ne $snapshot -or (git status --porcelain)) { throw '검사 대상이 일치하지 않습니다.' }
    Write-Host "대상 $head / 검사 사본 $snapshot"
    if (!$Fresh) {
        if ($Web) {
            $key = Get-InputKey @('package*.json','frontend/package*.json','.npmrc') "$(node -v) $(npm.cmd -v)"
            $stamp = "$root/.git/jasbyte-web"
            if (!(Test-Path node_modules/.bin/astro.cmd) -or !(Test-Path $stamp) -or [IO.File]::ReadAllText($stamp) -ne $key) {
                [IO.File]::WriteAllText($stamp, '')
                npm.cmd ci --no-audit --no-fund
                [IO.File]::WriteAllText($stamp, $key)
            } else { Write-Host '웹 의존성 재사용' }
        }
        if ($Server) {
            $key = Get-InputKey @('global.json','*.slnx','*.csproj','*.props','*.targets','*packages.lock.json','*NuGet.Config') (dotnet --version)
            $stamp = "$root/.git/jasbyte-server"
            $missing = git ls-files '*.csproj' | Where-Object { !(Test-Path "$(Split-Path $_)/obj/project.assets.json") }
            if ($missing -or !(Test-Path $stamp) -or [IO.File]::ReadAllText($stamp) -ne $key) {
                [IO.File]::WriteAllText($stamp, '')
                dotnet restore backend/JasbyteArchive.slnx --locked-mode
                [IO.File]::WriteAllText($stamp, $key)
            } else { Write-Host '서버 의존성 재사용' }
        }
        if ($Browser) { npm.cmd run browser:install }
    }
    if ($Run) { & $Run $root } else { Write-Host "검사 사본 $root" }
    if (git status --porcelain) { throw '검사 사본의 추적 대상이 바뀌었습니다.' }
}
finally {
    Pop-Location
    if ($lock) { $lock.Dispose() }
}
