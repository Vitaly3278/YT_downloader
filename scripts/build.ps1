[CmdletBinding()]
param(
    [switch]$Test,
    [switch]$Release
)

# Builds the app with the .NET 8 SDK. If a local SDK was bootstrapped into .tools\dotnet,
# it is used automatically (the repository itself contains no SDK binaries).
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$localDotnet = Join-Path $root '.tools\dotnet\dotnet.exe'
$localSdk = Test-Path $localDotnet

if ($localSdk) {
    $env:DOTNET_ROOT = Join-Path $root '.tools\dotnet'
    $env:PATH = "$env:DOTNET_ROOT;$env:PATH"
    $env:DOTNET_CLI_HOME = Join-Path $root '.tools\dotnet-home'
    $env:APPDATA = Join-Path $root '.tools\appdata'
    $env:LOCALAPPDATA = Join-Path $root '.tools\appdata-local'
    $env:NUGET_PACKAGES = Join-Path $root '.tools\nuget'
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:MSBUILDDISABLENODEREUSE = '1'

$dotnet = if ($localSdk) { $localDotnet } else { (Get-Command dotnet -ErrorAction Stop).Source }
$configuration = if ($Release) { 'Release' } else { 'Debug' }
$common = @('--nologo', '-m:1', '-nodeReuse:false')
$localFeed = Join-Path $root '.tools\nuget-local'
$appBuildArgs = @()
$appProject = Join-Path $root 'src\YoutubeDownloader.App\YoutubeDownloader.App.csproj'
if (Test-Path $localFeed) {
    Write-Host "Restoring app packages from the local feed..." -ForegroundColor Cyan
    & $dotnet restore $appProject --source $localFeed @common
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    $appBuildArgs = @('--no-restore')
}

Write-Host "Building YouTube Downloader ($configuration)..." -ForegroundColor Cyan
& $dotnet build $appProject -c $configuration @common @appBuildArgs
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if ($Test) {
    Write-Host "Building and running tests..." -ForegroundColor Cyan
    & $dotnet build (Join-Path $root 'tests\YoutubeDownloader.Tests\YoutubeDownloader.Tests.csproj') -c $configuration @common
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    $testExe = Join-Path $root "tests\YoutubeDownloader.Tests\bin\$configuration\net8.0\YoutubeDownloader.Tests.exe"
    & $testExe
    exit $LASTEXITCODE
}

Write-Host "Done. Executable: src\YoutubeDownloader.App\bin\$configuration\net8.0-windows\YouTubeDownloader.exe" -ForegroundColor Green
