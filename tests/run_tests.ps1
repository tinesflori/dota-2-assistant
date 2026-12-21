param(
    [string[]]$Tests,
    [string]$Dotnet = "dotnet"
)
# Builds the test project and runs the test sets on Windows.
# Used by GitHub Actions CI and can be run locally: powershell -ExecutionPolicy Bypass -File tests\run_tests.ps1
$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$testsDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $testsDir
$proj = Join-Path $testsDir 'DotaAssistant.Tests.csproj'
$outDir = Join-Path $testsDir 'bin\Release\net8.0-windows'
$fixtureSrc = Join-Path $testsDir 'fixtures'
$fixtureDst = 'C:\Temp\opencode'
$seedCache = Join-Path $testsDir 'seed\cache'
$allTests = @(
    'LastHitTest','RunesTrainingTest','LotusTest','InvokerPanelTest','CooldownPanelTest','SafetyTest','MinimapTest','DraftVisionTest',
    'UpdateTest','TestRunner','CoachTest','BuildFeatureTest','BuildAuditTest','GsiTest','AbilitiesTest','BarTest','BootTest','IconTest',
    'InteractTest','OwnedTest','RemindersTest','StartBuyTest','VoiceTest','SmartBuyTest','LastHitLearningTest','DraftStateTest',
    'LastHitRobustTest','BuildRoleTest','V130Test','PlayerProfileTest','LocTest','OverlayBuyTest','HeroDamageHudTest')
if (-not $Tests -or $Tests.Count -eq 0) { $Tests = $allTests }
$expanded = @()
foreach ($t in $Tests) { foreach ($part in ($t -split ',')) { if ($part.Trim().Length -gt 0) { $expanded += $part.Trim() } } }
if ($expanded.Count -gt 0) { $Tests = $expanded }
if ($env:DOTNET_ROOT -and (Test-Path (Join-Path $env:DOTNET_ROOT 'dotnet.exe'))) { } elseif ($Dotnet -ne 'dotnet' -and (Test-Path $Dotnet)) { $env:DOTNET_ROOT = Split-Path -Parent (Resolve-Path $Dotnet).Path }

# Fixtures used by screenshot/OCR tests (kept in tests\fixtures, copied to the path expected by the tests)
try {
    New-Item -ItemType Directory -Force -Path $fixtureDst | Out-Null
    if (Test-Path $fixtureSrc) { Copy-Item (Join-Path $fixtureSrc '*') $fixtureDst -Recurse -Force -ErrorAction SilentlyContinue }
} catch { }

# Deterministic cache seed (heroes/items/popularity/dotabuff) so tests don't depend on OpenDota/Steam CDN
try {
    $cacheDst = Join-Path $root 'cache'
    New-Item -ItemType Directory -Force -Path $cacheDst | Out-Null
    if (Test-Path $seedCache) {
        $seedFiles = @(Get-ChildItem $seedCache -Recurse -File)
        Copy-Item (Join-Path $seedCache '*') $cacheDst -Recurse -Force -ErrorAction SilentlyContinue
        # Copy-Item сохраняет старую дату файлов, а билд-кэш (popularity_*.json) живёт 3 дня.
        # Освежаем mtime сида, иначе тесты через несколько дней начинают ходить в сеть и зависеть от OpenDota.
        $nowStamp = Get-Date
        foreach ($sf in $seedFiles) {
            try {
                $rel = $sf.FullName.Substring($seedCache.Length).TrimStart('\')
                $df = Join-Path $cacheDst $rel
                if (Test-Path $df) { (Get-Item $df).LastWriteTime = $nowStamp }
            } catch { }
        }
    }
} catch { }

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$buildOut = & $Dotnet build $proj -c Release -v quiet 2>&1
if ($LASTEXITCODE -ne 0) {
    Write-Host 'TEST BUILD FAILED'
    & $Dotnet build $proj -c Release -v minimal
    exit 1
}
$copied = @()
$settingsPath = Join-Path $root 'settings.json'
$hadSettings = Test-Path $settingsPath
$settingsBackup = if ($hadSettings) { [IO.File]::ReadAllBytes($settingsPath) } else { $null }
try {
    foreach ($f in Get-ChildItem $outDir -File) {
        if ($f.Name -ieq 'DotaAssistant.exe' -or $f.Name -ieq 'DotaAssistant.pdb') { continue }
        $dest = Join-Path $root $f.Name
        Copy-Item $f.FullName $dest -Force
        $copied += $dest
    }
    $rtSrc = Join-Path $outDir 'runtimes'
    if (Test-Path $rtSrc) {
        $rtDest = Join-Path $root 'runtimes'
        New-Item -ItemType Directory -Force -Path $rtDest | Out-Null
        Copy-Item (Join-Path $rtSrc '*') $rtDest -Recurse -Force
    }
    $exe = Join-Path $root 'DotaAssistant.Tests.exe'
    if (-not (Test-Path $exe)) { Write-Host 'TEST EXE NOT FOUND: ' + $exe; exit 1 }
    Push-Location $root
    $failed = 0
    foreach ($name in $Tests) {
        if ($hadSettings) { [IO.File]::WriteAllBytes($settingsPath, $settingsBackup) } else { Remove-Item $settingsPath -Force -ErrorAction SilentlyContinue }
        $sw = [Diagnostics.Stopwatch]::StartNew()
        & $exe $name | Out-Null
        $code = $LASTEXITCODE
        $sw.Stop()
        if ($code -ne 0) { $failed++ }
        Write-Host ("{0}: exit={1} time={2}s" -f $name, $code, [int]$sw.Elapsed.TotalSeconds)
    }
    if ($failed -gt 0) { Write-Host ("FAILED TEST SETS: {0}" -f $failed); exit 1 }
    Write-Host ("ALL {0} TEST SETS PASSED" -f $Tests.Count)
} finally {
    try { Pop-Location } catch { }
    foreach ($f in $copied) { try { Remove-Item $f -Force -ErrorAction SilentlyContinue } catch { } }
    try { Remove-Item (Join-Path $root 'runtimes') -Recurse -Force -ErrorAction SilentlyContinue } catch { }
    if ($hadSettings) { try { [IO.File]::WriteAllBytes($settingsPath, $settingsBackup) } catch { } } else { try { Remove-Item $settingsPath -Force -ErrorAction SilentlyContinue } catch { } }
}
