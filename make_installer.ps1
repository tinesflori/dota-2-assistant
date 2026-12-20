# Builds the single-file installer DotaAssistant_Setup.exe (program + shortcut + GSI setup + voices).
# Run build.ps1 first, then run this script.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$stage = Join-Path $env:TEMP 'da_payload_stage'
$zip = Join-Path $env:TEMP 'da_payload.zip'
$outDir = Join-Path (Split-Path -Parent $root) 'DotaAssistant_Dist'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stage | Out-Null

foreach ($f in 'DotaAssistant.exe', 'DotaAssistant.csproj', 'rules.json', 'app.ico', 'README.md', 'run.bat', 'build.ps1') {
    Copy-Item (Join-Path $root $f) (Join-Path $stage $f) -Force
}
Copy-Item (Join-Path $root 'src') (Join-Path $stage 'src') -Recurse -Force
New-Item -ItemType Directory -Force -Path (Join-Path $stage 'tools') | Out-Null
Copy-Item (Join-Path $root 'tools\tesseract') (Join-Path $stage 'tools\tesseract') -Recurse -Force
# Russian voice (Piper + int8 model) is bundled too, so the installer needs no extra voice download
if (Test-Path (Join-Path $root 'tools\piper')) {
    Copy-Item (Join-Path $root 'tools\piper') (Join-Path $stage 'tools\piper') -Recurse -Force
}

# runtime junk should never ship
foreach ($junk in 'settings.json', 'error.log', 'heroes_cache.json') {
    Remove-Item (Join-Path $stage $junk) -Force -ErrorAction SilentlyContinue
}

if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
Write-Host ("payload: {0:0.0} MB" -f ((Get-Item $zip).Length / 1MB))

New-Item -ItemType Directory -Force -Path $outDir | Out-Null
# Лёгкое обновление: отдельный ассет DotaAssistant.exe (~64 МБ) для релиза на GitHub.
Copy-Item (Join-Path $root 'DotaAssistant.exe') (Join-Path $outDir 'DotaAssistant.exe') -Force
$setupExe = Join-Path $outDir 'DotaAssistant_Setup.exe'
& $csc /nologo /target:winexe "/out:$setupExe" /codepage:65001 /optimize+ "/win32icon:$(Join-Path $root 'app.ico')" "/resource:$zip,payload.zip" /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll (Join-Path $root 'setup\Setup.cs')
if ($LASTEXITCODE -ne 0) { throw 'Setup build failed.' }
Write-Host ("installer: {0} ({1:0.0} MB)" -f $setupExe, ((Get-Item $setupExe).Length / 1MB))
