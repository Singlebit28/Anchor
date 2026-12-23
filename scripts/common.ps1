# Shared by the other scripts. Compatible with Windows PowerShell 5.1.
$ErrorActionPreference = 'Stop'
$Root = Split-Path $PSScriptRoot -Parent
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

# The SDK may be installed for this user only, in which case an older terminal does not have it on PATH yet.
$userDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue) -and (Test-Path "$userDotnet\dotnet.exe")) {
    $env:PATH = "$userDotnet;$env:PATH"
    $env:DOTNET_ROOT = $userDotnet
}

function Invoke-Checked {
    param([string]$Program, [string[]]$Arguments)
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Program failed with exit code $LASTEXITCODE" }
}
