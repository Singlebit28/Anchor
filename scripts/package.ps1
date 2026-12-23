# Makes the release files: tests, publishes, then builds the installer and the portable zip in release\.
param([switch]$SkipTests)
. "$PSScriptRoot\common.ps1"
if (-not $SkipTests) { & "$PSScriptRoot\test.ps1" -Configuration Release }
& "$PSScriptRoot\publish.ps1"

$release = Join-Path $Root 'release'
$version = ([xml](Get-Content "$Root\Directory.Build.props")).Project.PropertyGroup.Version

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 was not found. See docs\release.md.' }
Invoke-Checked $iscc @('/Q', "/DAppVersion=$version", "$Root\installer\Anchor.iss")

Copy-Item "$Root\assets\Terms-of-Use.txt", "$Root\assets\Third-Party-Licences.txt" $release -Force
$zip = Join-Path $release "Anchor-Portable-$version.zip"
$stage = Join-Path ([IO.Path]::GetTempPath()) "anchor-portable-$([guid]::NewGuid().ToString('N'))"
try {
    Copy-Item "$release\app" "$stage\Anchor" -Recurse
    Copy-Item "$Root\assets\Terms-of-Use.txt", "$Root\assets\Third-Party-Licences.txt" "$stage\Anchor"
    Set-Content "$stage\Anchor\portable.txt" 'This file makes Anchor keep its notes in the AnchorData folder next to it. Do not delete it.' -Encoding ASCII
    if (Test-Path $zip) { Remove-Item $zip }
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    # One entry at a time: CreateFromDirectory in PowerShell 5.1 writes backslashes, which other unzip tools misread.
    $archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
    try {
        Get-ChildItem $stage -Recurse -File | ForEach-Object {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $_.FullName, $_.FullName.Substring($stage.Length + 1).Replace('\', '/'), 'Optimal')
        }
    }
    finally { $archive.Dispose() }
}
finally { if (Test-Path $stage) { Remove-Item $stage -Recurse -Force } }

$files = Get-Item "$release\Anchor-Setup-$version.exe", $zip
$files | ForEach-Object { '{0}  {1}' -f (Get-FileHash $_ -Algorithm SHA256).Hash.ToLower(), $_.Name } | Set-Content "$release\SHA256SUMS.txt" -Encoding ASCII
$files | ForEach-Object { Write-Host ('{0}  {1:N1} MB' -f $_.Name, ($_.Length / 1MB)) }
