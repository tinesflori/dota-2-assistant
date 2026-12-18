# Builds DotaAssistant.exe with the built-in .NET Framework C# compiler (no installs required).
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "C# compiler not found: $csc" }

$sources = Get-ChildItem (Join-Path $root 'src') -Filter '*.cs' | ForEach-Object { $_.FullName }
$wpf = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF'
$refs = @(
    'System.dll',
    'System.Core.dll',
    'System.Windows.Forms.dll',
    'System.Drawing.dll',
    'System.Web.Extensions.dll',
    'System.Management.dll',
    'System.IO.Compression.dll',
    'System.IO.Compression.FileSystem.dll',
    (Join-Path $wpf 'System.Speech.dll')
)
$out = Join-Path $root 'DotaAssistant.exe'
$cscArgs = @('/nologo', '/target:winexe', "/out:$out", '/codepage:65001', '/optimize+')
$icon = Join-Path $root 'app.ico'
if (Test-Path $icon) { $cscArgs += "/win32icon:$icon" }
foreach ($r in $refs) { $cscArgs += "/r:$r" }

& $csc @cscArgs @sources
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
Write-Host "OK: $out"
