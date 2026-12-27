[CmdletBinding()]
param(
    [string]$Runtime = 'win-x64',
    [string]$Output = '',
    [switch]$SkipTests
)

# Produces a self-contained folder: the target machine does not need .NET installed.
# NuGet runtime packs are restored normally; if a local offline feed exists (.tools\nuget-local),
# it is used as the only source (handy in restricted networks).
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Output)) { $Output = Join-Path $root "artifacts\$Runtime" }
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
$project = Join-Path $root 'src\YoutubeDownloader.App\YoutubeDownloader.App.csproj'
$common = @('--nologo', '-m:1', '-nodeReuse:false')
$feed = Join-Path $root '.tools\nuget-local'
$source = if (Test-Path $feed) { $feed } else { 'https://api.nuget.org/v3/index.json' }

Write-Host "Restoring self-contained runtime packs for $Runtime..." -ForegroundColor Cyan
& $dotnet restore $project -r $Runtime --source $source -p:SelfContained=true @common
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Publishing to $Output..." -ForegroundColor Cyan
& $dotnet publish $project -c Release -r $Runtime --self-contained true --no-restore @common `
    -p:DebugType=none -p:DebugSymbols=false -o $Output
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if (-not $SkipTests) {
    Write-Host "Running tests..." -ForegroundColor Cyan
    & $dotnet build (Join-Path $root 'tests\YoutubeDownloader.Tests\YoutubeDownloader.Tests.csproj') -c Release @common
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    & (Join-Path $root 'tests\YoutubeDownloader.Tests\bin\Release\net8.0\YoutubeDownloader.Tests.exe')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

Write-Host "Published: $Output\YouTubeDownloader.exe" -ForegroundColor Green
Write-Host "yt-dlp and ffmpeg are installed on first run from Settings -> Tools (or placed next to the exe in a 'tools' folder)."

