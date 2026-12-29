# Installs, runs, upgrades and uninstalls the finished setup, for this user, and checks each step.
# Refuses to start if Anchor, or Stickly as it was called before, or the notes of either are already on this PC: it removes them at the end.
# -Version tests the setup of another version than the one in Directory.Build.props.
param([string]$Version)
. "$PSScriptRoot\common.ps1"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -Namespace Native -Name Mouse -MemberDefinition '[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);'
if (-not $Version) { $Version = ([xml](Get-Content "$Root\Directory.Build.props")).Project.PropertyGroup.Version }
$setup = "$Root\release\Anchor-Setup-$version.exe"
$dir = "$env:LOCALAPPDATA\Programs\Anchor"; $data = "$env:LOCALAPPDATA\Anchor"
$link = "$([Environment]::GetFolderPath('Programs'))\Anchor.lnk"
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$quiet = '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART'
# Setup shares its AppId with Stickly, so it would upgrade and then remove an installed Stickly too, wherever that is.
$before = $dir, $data, "$env:LOCALAPPDATA\Programs\Stickly", "$env:LOCALAPPDATA\Stickly", 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{6E0B7E0C-6B1B-4B1C-9B57-3C2A5D9E41F7}_is1'
if ($before | Where-Object { Test-Path $_ }) { throw "Anchor or Stickly is already installed or has notes on this PC. Nothing was done." }

$script:failed = 0; $script:began = Get-Date; $desk = "$([Environment]::GetFolderPath('Desktop'))\Anchor.lnk"
if (Test-Path $desk) { throw "There is already an Anchor shortcut on the desktop. Nothing was done." }
function Check([string]$What, [bool]$Ok) { if (-not $Ok) { $script:failed++ }; Write-Host ('{0}  {1}' -f $(if ($Ok) { 'Passed' } else { 'FAILED' }), $What) }
function Wait-Until([scriptblock]$Test, [int]$Seconds = 15) { $end = (Get-Date).AddSeconds($Seconds); while ((Get-Date) -lt $end) { if (& $Test) { return $true }; Start-Sleep -Milliseconds 150 }; $false }
function Get-Entry { Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue | Where-Object { $_.PSObject.Properties['DisplayName'] -and $_.DisplayName -eq 'Anchor' } }
function Find-Part([int]$Id, [string]$Name) {
    $script:part = $null
    $c = New-Object Windows.Automation.AndCondition (New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ProcessIdProperty), $Id), (New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty), $Name)
    [void](Wait-Until { foreach ($w in [Windows.Automation.AutomationElement]::RootElement.FindAll('Children', (New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ProcessIdProperty), $Id))) { $script:part = $w.FindFirst('Subtree', $c); if ($script:part) { return $true } }; $false })
    $script:part
}
function Click-Button([string[]]$Names) {
    # Presses a button in a window of the setup or uninstall program that this script started, and in no other.
    $script:button = $null
    $ok = Wait-Until {
        foreach ($q in Get-Process | Where-Object { $_.Name -match '^(Anchor-Setup|unins000|_unins|_iu)' -and $_.StartTime -gt $script:began }) {
            foreach ($w in [Windows.Automation.AutomationElement]::RootElement.FindAll('Children', (New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ProcessIdProperty), $q.Id))) {
                foreach ($b in $w.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition)) {
                    if ($b.Current.ClassName -match 'Button' -and $Names -contains $b.Current.Name.Replace('&', '') -and $b.Current.IsEnabled -and -not $b.Current.IsOffscreen) { $script:button = $b; $script:focused = $b.Current.HasKeyboardFocus; return $true }
                }
            }
        }
        $false
    } 25
    if (-not $ok) { throw "No button named $($Names -join ' or ')" }
    $name = $script:button.Current.Name.Replace('&', '')
    # Setup's own buttons (TNewButton, TNewRadioButton) can look like plain panes to UI Automation. BM_CLICK reaches them too.
    $invoke = $null
    if ($script:button.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern, [ref]$invoke)) { $invoke.Invoke() }
    else { [void][Native.Mouse]::PostMessage($script:button.Current.NativeWindowHandle, 0xF5, 0, 0) }
    $name
}
function Start-Installed {
    # No .NET on PATH and no DOTNET_ROOT, as on a PC that never had an SDK.
    $i = New-Object Diagnostics.ProcessStartInfo "$dir\Anchor.exe"
    $i.UseShellExecute = $false
    $i.EnvironmentVariables.Remove('DOTNET_ROOT')
    $i.EnvironmentVariables['PATH'] = "$env:SystemRoot\System32;$env:SystemRoot"
    [Diagnostics.Process]::Start($i)
}

$app = $null
try {
    $p = Start-Process $setup $quiet -Wait -PassThru
    Check 'Setup finishes without administrator rights' ($p.ExitCode -eq 0)
    Check 'Program, Start menu entry and uninstall entry exist' ((Test-Path "$dir\Anchor.exe") -and (Test-Path $link) -and [bool](Get-Entry))
    Check "Version is $version" ((Get-Entry).DisplayVersion -eq $version)

    $app = Start-Installed
    $title = Find-Part $app.Id 'Note title'
    Check 'Starts without any installed .NET' ($null -ne $title)
    $app.Refresh()
    $runtime = $app.Modules | Where-Object { $_.ModuleName -eq 'coreclr.dll' }
    Check 'Uses its own copy of .NET' ($runtime.FileName -eq "$dir\coreclr.dll")
    $title.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('kept through it all')
    Start-Sleep -Seconds 2

    $p = Start-Process "$dir\unins000.exe" $quiet -Wait -PassThru
    Check 'Uninstall refuses while Anchor is running' ((Test-Path "$dir\Anchor.exe") -and -not $app.HasExited)

    $p = Start-Process $setup $quiet -Wait -PassThru
    Check 'Installing again closes the running copy and succeeds' (($p.ExitCode -eq 0) -and $app.WaitForExit(5000))
    $app = Start-Installed
    $title = Find-Part $app.Id 'Note title'
    Check 'The note is back, still open, after the upgrade' (($null -ne $title) -and $title.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -eq 'kept through it all')

    # Turn on start at sign-in in Settings, as a user would.
    (Find-Part $app.Id 'More options').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    (Find-Part $app.Id ("Settings" + [char]0x2026)).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    (Find-Part $app.Id 'Open Anchor when I sign in to Windows').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
    Check 'Start at sign-in is registered' (Wait-Until { (Get-ItemProperty $run).PSObject.Properties['Anchor'] -and (Get-ItemProperty $run).Anchor -eq "`"$dir\Anchor.exe`" --startup" } 5)

    $app.Kill(); [void]$app.WaitForExit(5000); $app = $null
    $p = Start-Process "$dir\unins000.exe" $quiet -Wait -PassThru
    Check 'Uninstall removes the program, its entries and start at sign-in' ((Wait-Until { -not (Test-Path $dir) }) -and -not (Test-Path $link) -and -not (Get-Entry) -and -not (Get-ItemProperty $run).PSObject.Properties['Anchor'])
    Check 'Uninstall keeps the notes' (Test-Path "$data\anchor.db")

    # The same again with its windows, as a person sees it.
    $setupRun = Start-Process $setup '/TASKS=desktopicon' -PassThru
    [void](Click-Button 'I accept the agreement')   # Next stays off until then
    do { $pressed = Click-Button 'Next', 'Install', 'Finish'; Start-Sleep -Milliseconds 400 } until ($pressed -eq 'Finish')
    [void]$setupRun.WaitForExit(10000)
    Check 'Wizard installs, with a desktop shortcut' ((Test-Path "$dir\Anchor.exe") -and (Test-Path $desk))
    $found = Wait-Until { $script:launched = Get-Process Anchor -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$dir\Anchor.exe" } | Select-Object -First 1; [bool]$script:launched }
    $app = $script:launched
    Check 'Wizard starts Anchor at the end, with the old notes' ($found -and ($null -ne (Find-Part $app.Id 'Note title')))

    $un = Start-Process "$dir\unins000.exe" -PassThru
    Start-Sleep -Seconds 1
    Check 'Uninstall asks to exit Anchor first' ((Click-Button 'OK') -eq 'OK' -and (Test-Path "$dir\Anchor.exe") -and -not $app.HasExited)
    $app.Kill(); [void]$app.WaitForExit(5000); $app = $null
    [void](Click-Button 'OK')   # asked again, because it was still running
    [void](Click-Button 'Yes')  # really uninstall?
    Start-Sleep -Seconds 2
    [void](Click-Button 'No')   # delete the notes too?
    Check 'The question about deleting notes starts on No' $script:focused
    [void](Click-Button 'OK')
    Check 'Answering No keeps the notes; the desktop shortcut is gone' ((Wait-Until { -not (Test-Path $dir) }) -and (Test-Path "$data\anchor.db") -and -not (Test-Path $desk))

    $p = Start-Process $setup $quiet -Wait -PassThru
    $un = Start-Process "$dir\unins000.exe" -PassThru
    [void](Click-Button 'Yes')
    Start-Sleep -Seconds 2
    [void](Click-Button 'Yes')
    [void](Click-Button 'OK')
    Check 'Answering Yes deletes the notes' (Wait-Until { -not (Test-Path $data) })
}
finally {
    Get-Process | Where-Object { $_.Name -match '^(Anchor-Setup|unins000|_unins|_iu)' -and $_.StartTime -gt $script:began } | Stop-Process -Force -ErrorAction SilentlyContinue
    if ($app -and -not $app.HasExited) { $app.Kill(); [void]$app.WaitForExit(5000) }
    if (Test-Path "$dir\unins000.exe") { Start-Process "$dir\unins000.exe" $quiet -Wait }
    if (Test-Path $data) { Remove-Item $data -Recurse -Force } # created by this script: it did not exist at the start
}
if ($script:failed) { throw "$($script:failed) installer checks failed" }
