# Reports whether this PC can build Anchor. Changes nothing.
. "$PSScriptRoot\common.ps1"
$ok = $true
function Show-Check([string]$Name, [bool]$Pass, [string]$Detail) {
    if (-not $Pass) { $script:ok = $false }
    '{0,-6} {1,-22} {2}' -f $(if ($Pass) { 'OK' } else { 'MISSING' }), $Name, $Detail
}
$isX64 = [Environment]::Is64BitOperatingSystem
Show-Check 'Windows 11 x64' ($isX64 -and [Environment]::OSVersion.Version.Build -ge 22000) ([Environment]::OSVersion.VersionString)
$sdks = @(); if (Get-Command dotnet -ErrorAction SilentlyContinue) { $sdks = @(dotnet --list-sdks) }
Show-Check '.NET 10 SDK' ([bool]($sdks -match '^10\.')) ($sdks -join ', ')
$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
Show-Check 'Inno Setup 6' ([bool]$iscc) "$iscc (installer only)"
$git = Get-Command git -ErrorAction SilentlyContinue
Show-Check 'Git' ([bool]$git) "$($git.Source)"
if (-not $ok) { exit 1 }
