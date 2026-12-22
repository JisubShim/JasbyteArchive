#requires -Version 7.4
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (-not $IsWindows) { throw 'Windows x64에서 실행하세요.' }

Push-Location -LiteralPath $PSScriptRoot
try {
    $env:ASTRO_TELEMETRY_DISABLED = '1'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'
    dotnet restore backend/JasbyteArchive.slnx --locked-mode
    npm.cmd ci --no-audit --no-fund
    npm.cmd run browser:install
    dotnet build backend/JasbyteArchive.slnx -c Release --no-restore
    dotnet test --solution backend/JasbyteArchive.slnx -c Release --no-restore --no-build
    npm.cmd run lint --workspace frontend
    npm.cmd run typecheck --workspace frontend
    npm.cmd run test --workspace frontend
    npm.cmd run build --workspace frontend
    node --test tests/check-public.test.mjs
    node tests/check-public.mjs
    npm.cmd run test:e2e -- --reporter=line
}
finally {
    Pop-Location
}
