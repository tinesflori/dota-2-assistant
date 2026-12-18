# Downloads the portable Tesseract OCR engine into tools\tesseract (needed to run/build from source).
# Usage: powershell -ExecutionPolicy Bypass -File fetch_tools.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$repo = 'tinesflori/dota-2-assistant'
$url = "https://github.com/$repo/releases/latest/download/DotaAssistant_tools.zip"
$zip = Join-Path $env:TEMP 'DotaAssistant_tools.zip'
Write-Host "Downloading OCR tools from $url ..."
$ProgressPreference = 'SilentlyContinue'
Invoke-WebRequest -Uri $url -OutFile $zip -UseBasicParsing
$dest = Join-Path $root 'tools'
New-Item -ItemType Directory -Force -Path $dest | Out-Null
Expand-Archive -Path $zip -DestinationPath $dest -Force
Remove-Item $zip -Force -ErrorAction SilentlyContinue
if (Test-Path (Join-Path $root 'tools\tesseract\tesseract.exe')) {
    Write-Host 'OK: OCR engine installed to tools\tesseract'
} else {
    throw 'tesseract.exe not found after extraction'
}
