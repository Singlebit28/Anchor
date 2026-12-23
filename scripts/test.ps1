# Runs the automated tests. The Windows tests open their own small windows for a few seconds; -SkipWindows leaves them out.
param([ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug', [switch]$SkipWindows)
. "$PSScriptRoot\common.ps1"
Invoke-Checked dotnet @('build', "$Root\Anchor.slnx", '-c', $Configuration, '-v', 'q')
$projects = @('Anchor.UnitTests', 'Anchor.IntegrationTests')
if (-not $SkipWindows) { $projects += 'Anchor.Windows.Tests' }
foreach ($p in $projects) { Invoke-Checked dotnet @('test', "$Root\tests\$p", '-c', $Configuration, '--no-build', '-v', 'q') }
