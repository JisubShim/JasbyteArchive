#requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Low','Medium','High')][string]$Risk,
    [ValidateSet('Web','Server','Both')][string]$Area,
    [ValidatePattern('^[A-Za-z0-9_-]+\.spec\.ts$')][string[]]$Flow
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if ($Risk -ne 'Medium' -and ($Area -or $Flow)) { throw 'Area와 Flow는 Medium에서만 지정합니다.' }
if ($Risk -eq 'Medium' -and !$Area) { throw 'Medium에는 -Area Web, Server 또는 Both가 필요합니다.' }
$start = [Diagnostics.Stopwatch]::StartNew()
try {
    if ($Risk -eq 'High') {
        & "$PSScriptRoot/Prepare-Dev.ps1" -Fresh -Run {
            param($copy)
            Write-Host "전체 검사 사본 $copy"
            & "$copy/Verify.ps1"
        }
        return
    }
    $needWeb = $Area -ne 'Server' -or $Flow
    $needServer = $Area -in 'Server','Both'
    & "$PSScriptRoot/Prepare-Dev.ps1" -Web:$needWeb -Server:($needServer -or $Flow) -Browser:([bool]$Flow) -Run {
        foreach ($name in $Flow) {
            if (!(Test-Path -LiteralPath "tests/e2e/$name" -PathType Leaf)) { throw "검사 파일 누락 $name" }
        }
        if ($needServer) { dotnet test --solution backend/JasbyteArchive.slnx -c Release --no-restore }
        if ($needWeb) {
            npm.cmd run typecheck --workspace frontend
            if ($Risk -eq 'Low') { return }
            npm.cmd run lint --workspace frontend
            npm.cmd run test --workspace frontend
            npm.cmd run build --workspace frontend
            node tests/check-public.mjs
        }
        if ($Flow) { npm.cmd run test:e2e -- @Flow --reporter=line }
    }
}
finally {
    Write-Host ("{0} 검사 경과 {1:n1}초" -f $Risk, $start.Elapsed.TotalSeconds)
}
