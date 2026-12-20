# Generates DotaAssistant_Dist\SHA256SUMS.txt for the release assets (used by UpdateService to verify downloads).
# Run after build.ps1 + make_installer.ps1 and before creating the GitHub release.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$dist = Join-Path (Split-Path -Parent $root) 'DotaAssistant_Dist'
$names = @(
    'DotaAssistant_Setup.exe',
    'DotaAssistant.exe',
    'DotaAssistant_tools.zip',
    'DotaAssistant_voice_ru.zip',
    'DotaAssistant_voice_denis.zip',
    'DotaAssistant_voice_dmitri.zip',
    'DotaAssistant_voice_ruslan.zip'
)
$lines = New-Object System.Collections.Generic.List[string]
foreach ($n in $names) {
    $p = Join-Path $dist $n
    if (-not (Test-Path $p)) { throw "Missing release asset: $p" }
    $h = (Get-FileHash -Algorithm SHA256 $p).Hash.ToLowerInvariant()
    $lines.Add("$h  $n")
}
$out = Join-Path $dist 'SHA256SUMS.txt'
[IO.File]::WriteAllLines($out, $lines, (New-Object System.Text.UTF8Encoding($false)))
Write-Host ("SHA256SUMS.txt written: {0} assets -> {1}" -f $names.Count, $out)
