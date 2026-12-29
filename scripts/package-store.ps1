# Makes release\Anchor-Store-<version>.msix for Partner Center. Unsigned on purpose: the Store signs it. See docs\release.md.
param([switch]$SkipTests)
. "$PSScriptRoot\common.ps1"
$env:WINAPP_CLI_TELEMETRY_OPTOUT = '1'
if (-not (Get-Command winapp -ErrorAction SilentlyContinue)) { throw 'winapp was not found. Install it with: winget install Microsoft.winappcli --source winget' }
if (-not $SkipTests) { & "$PSScriptRoot\test.ps1" -Configuration Release }
& "$PSScriptRoot\publish.ps1"

$version = ([xml](Get-Content "$Root\Directory.Build.props")).Project.PropertyGroup.Version
$package = Join-Path $Root "release\Anchor-Store-$version.msix"
$stage = Join-Path ([IO.Path]::GetTempPath()) "anchor-store-$([guid]::NewGuid().ToString('N'))"
try {
    Copy-Item "$Root\release\app" "$stage\app" -Recurse
    Copy-Item "$Root\assets\Terms-of-Use.txt", "$Root\assets\Third-Party-Licences.txt" "$stage\app"
    Copy-Item "$Root\store\Package.appxmanifest" $stage
    Invoke-Checked winapp @('manifest', 'update-assets', "$Root\assets\icons\anchor-1024.png", '--manifest', "$stage\Package.appxmanifest")
    Remove-Item "$stage\Assets\app.ico" # Anchor.exe has its own icon
    Move-Item "$stage\Assets" "$stage\app"
    if (Test-Path $package) { Remove-Item $package }
    # The Store keeps the fourth number for itself, so it must be 0.
    Invoke-Checked winapp @('package', "$stage\app", '--manifest', "$stage\Package.appxmanifest", '--executable', 'Anchor.exe', '--version', "$version.0", '--no-sign', '--output', $package)
}
finally { if (Test-Path $stage) { Remove-Item $stage -Recurse -Force } }
Write-Host ('{0}  {1:N1} MB' -f $package, ((Get-Item $package).Length / 1MB))
