#requires -Version 7.4
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

if (-not $IsWindows) { throw 'Windows x64에서 실행하세요.' }

Push-Location -LiteralPath $PSScriptRoot
try {
    $project = 'backend/JasbyteArchive.Launcher/JasbyteArchive.Launcher.csproj'
    $destination = Join-Path $PSScriptRoot 'backend/JasbyteArchive.exe'
    $publish = Join-Path $PSScriptRoot 'backend/JasbyteArchive.Launcher/bin/publish'

    if (Get-Process -Name JasbyteArchive -ErrorAction SilentlyContinue |
        Where-Object { !$_.Path -or $_.Path -eq $destination }) {
        throw '실행 중인 Jasbyte Archive를 트레이에서 종료한 뒤 다시 시도하세요.'
    }

    dotnet restore $project --locked-mode
    npm.cmd run build --workspace frontend
    dotnet publish $project --configuration Release --no-restore --output $publish

    $source = Join-Path $publish 'JasbyteArchive.exe'
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw '실행 파일을 찾지 못했습니다.' }
    [IO.File]::Move($source, $destination, $true)
    Write-Host '완료 · backend\JasbyteArchive.exe'
}
finally {
    Pop-Location
}
