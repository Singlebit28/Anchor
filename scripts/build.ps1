param([ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug')
. "$PSScriptRoot\common.ps1"
Invoke-Checked dotnet @('build', "$Root\Anchor.slnx", '-c', $Configuration, '-v', 'q')
