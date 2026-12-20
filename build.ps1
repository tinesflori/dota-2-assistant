# Builds DotaAssistant.exe (.NET 8, WinForms, self-contained single-file) with the .NET SDK.
# Requires .NET 8 SDK: https://dot.net (or pass -Dotnet C:\path\to\dotnet.exe or set DOTNET_ROOT).
param([string]$Dotnet = "")
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

if ($Dotnet -and (Test-Path $Dotnet)) {
    $dotnet = (Resolve-Path $Dotnet).Path
} else {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { $dotnet = $cmd.Source }
    elseif ($env:DOTNET_ROOT -and (Test-Path (Join-Path $env:DOTNET_ROOT 'dotnet.exe'))) { $dotnet = Join-Path $env:DOTNET_ROOT 'dotnet.exe' }
    else { throw 'dotnet SDK 8 not found. Install .NET 8 SDK (https://dot.net) or pass -Dotnet path\to\dotnet.exe (or set DOTNET_ROOT).' }
}

$outDir = Join-Path $env:TEMP 'da_publish_net8'
if (Test-Path $outDir) { Remove-Item $outDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$proj = Join-Path $root 'DotaAssistant.csproj'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
& $dotnet publish $proj -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:DebugSymbols=false -o $outDir
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

$exe = Join-Path $outDir 'DotaAssistant.exe'
if (-not (Test-Path $exe)) { throw 'Publish output DotaAssistant.exe not found.' }
$dest = Join-Path $root 'DotaAssistant.exe'
try { Copy-Item $exe $dest -Force }
catch { throw ("Cannot write {0}: close running DotaAssistant.exe and rebuild ({1})" -f $dest, $_.Exception.Message) }
Write-Host ("OK: {0} ({1:0.0} MB)" -f $dest, ((Get-Item $dest).Length / 1MB))
