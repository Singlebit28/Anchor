# Builds the self-contained Windows x64 app into release\app. It runs on PCs without .NET installed.
. "$PSScriptRoot\common.ps1"
$app = Join-Path $Root 'release\app'
if (Test-Path $app) { Remove-Item $app -Recurse -Force }
# Not trimmed: WPF does not support it. A folder instead of one file: a single file would unpack its native parts to a temp folder on first start.
Invoke-Checked dotnet @('publish', "$Root\src\Anchor.App", '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-p:SatelliteResourceLanguages=en', '-p:DebugType=none', '-o', $app, '-v', 'q')
$named = Get-ChildItem $app -Filter 'Anchor*' | Where-Object { $bytes = [IO.File]::ReadAllBytes($_.FullName); ([Text.Encoding]::UTF8.GetString($bytes) + [Text.Encoding]::Unicode.GetString($bytes)).IndexOf($env:USERPROFILE, [StringComparison]::OrdinalIgnoreCase) -ge 0 }
if ($named) { throw "These files contain the path of your user folder: $($named.Name -join ', ')" }
$size = (Get-ChildItem $app -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
Write-Host ("Published to {0} ({1:N0} MB)" -f $app, $size)
