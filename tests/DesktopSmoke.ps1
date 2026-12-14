param([string]$Executable, [switch]$SyntheticDesktop)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
if (Get-Process ExboSwitcher.App -ErrorAction SilentlyContinue) { throw 'Close the running app first.' }
$directory = Join-Path $env:LOCALAPPDATA ExboSwitcher
if ($SyntheticDesktop) {
    if (!$PSBoundParameters.ContainsKey('Executable')) { $Executable = 'artifacts/demo/win-x64/ExboSwitcher.App.exe' }
} elseif ((Test-Path "$directory/settings.json") -or (Test-Path "$directory/profiles.dat") -or
    (Test-Path "$directory/profiles.dat.bak") -or (Test-Path "$directory/recovery.dat")) {
    throw 'Use a clean test account with default preferences and no pending recovery.'
}
if (!$Executable) {
    $release = Get-ChildItem -LiteralPath 'artifacts/publish' -Directory |
        Where-Object { $_.Name -match '^(win-x64|\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2})$' } |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (!$release) { throw 'No published build found.' }
    $Executable = Join-Path $release.FullName 'ExboSwitcher.App.exe'
}
$path = (Resolve-Path -LiteralPath $Executable).Path
$process = Start-Process -FilePath $path -PassThru
function Wait-WindowState([bool]$visible) {
    for ($i = 0; $i -lt 100; $i++) {
        Start-Sleep -Milliseconds 100
        $process.Refresh()
        if ($process.HasExited) { throw "Unexpected exit $($process.ExitCode)" }
        if (($process.MainWindowHandle -ne 0) -eq $visible) { return }
    }
    throw "Expected window visibility $visible"
}
function Invoke-Control([string]$id, [string]$value) {
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    for ($i = 0; $i -lt 40; $i++) {
        Start-Sleep -Milliseconds 100
        $root = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        $control = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($control -and $control.Current.IsEnabled) {
            if ($value) {
                $control.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($value)
            } else {
                $control.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            }
            Start-Sleep -Milliseconds 500
            return
        }
    }
    throw "Missing control $id"
}
function Restore-FromTray {
    Wait-WindowState $false
    $second = Start-Process -FilePath $path -PassThru
    if (!$second.WaitForExit(8000) -or $second.ExitCode -ne 0) { throw 'Second instance did not exit cleanly' }
    Wait-WindowState $true
}
Wait-WindowState $true
if ($SyntheticDesktop) {
    Invoke-Control SwitchButton
    Restore-FromTray
    Write-Output 'Sign-in to tray passed'
    Invoke-Control ManualButton
    Invoke-Control CloseButton
    Write-Output 'Direct profile sign-in and manual sign-in cancellation passed'
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    foreach ($id in 'SaveRootButton','CaptureButton','RefreshButton','RevealButton','LoginText','Dates',
        'EditButton','DeleteButton','RootPath') {
        $condition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
        if ($root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)) {
            throw "Unexpected control $id"
        }
    }
    Invoke-Control ProfileMenuButton
    Invoke-Control EditMenuItem
    Invoke-Control CloseButton
    Write-Output 'Card details and editor passed'
}
Invoke-Control MoreButton
Invoke-Control RestartButton
Invoke-Control CloseButton
Write-Output 'Restart cancellation passed'
Invoke-Control AddButton
Invoke-Control CloseButton
if (!$process.CloseMainWindow()) { throw 'Close request failed' }
Restore-FromTray
Write-Output 'Close to tray and single instance activation passed'
Invoke-Control SettingsButton
Invoke-Control CloseButton
# Open the tray context menu and select its last command (Exit).
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class TrayTest {
    [DllImport("user32.dll")]
    public static extern bool PostMessageW(IntPtr hwnd, uint message, int wParam, int lParam);
}
'@
$window = $process.MainWindowHandle
[void][TrayTest]::PostMessageW($window, 0x809A, 0x00640064, 0x1007B)
Start-Sleep -Milliseconds 700
[void][TrayTest]::PostMessageW($window, 0x100, 0x26, 1)
Start-Sleep -Milliseconds 300
[void][TrayTest]::PostMessageW($window, 0x100, 0x0D, 1)
if (!$process.WaitForExit(5000) -or $process.ExitCode -ne 0) { throw 'Application did not exit cleanly' }
Write-Output 'Settings and shutdown passed'
