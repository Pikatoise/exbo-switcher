param([string]$Executable = "artifacts/publish/win-x64/ExboSwitcher.App.exe", [switch]$SyntheticDesktop)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
if (Get-Process ExboSwitcher.App -ErrorAction SilentlyContinue) { throw 'Close the running app first.' }
$directory = Join-Path $env:LOCALAPPDATA ExboSwitcher
if ((Test-Path "$directory/settings.json") -or (Test-Path "$directory/profiles.dat") -or
    (Test-Path "$directory/profiles.dat.bak") -or (Test-Path "$directory/recovery.dat")) {
    throw 'Use a clean test account with default preferences and no pending recovery.'
}
$path = (Resolve-Path $Executable).Path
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
Wait-WindowState $true
if ($SyntheticDesktop) {
    Invoke-Control SwitchButton
    Invoke-Control CloseButton
    Invoke-Control ManualButton
    Invoke-Control CloseButton
    Write-Output 'Profile sign-in and manual sign-in cancellation passed'
    Invoke-Control CaptureButton
    Invoke-Control CaptureLogin 'SyntheticSmoke'
    Invoke-Control PrimaryButton
    Invoke-Control PrimaryButton
    Invoke-Control RefreshButton
    Invoke-Control CaptureLogin 'syntheticsmoke'
    Invoke-Control PrimaryButton
    Invoke-Control CaptureButton
    Invoke-Control CaptureLogin 'SyntheticSmoke'
    Invoke-Control PrimaryButton
    Invoke-Control CloseButton
    Write-Output 'Login creation, refresh and duplicate cancellation passed'
}
Invoke-Control CaptureButton
Invoke-Control CloseButton
Invoke-Control MoreButton
Invoke-Control RestartButton
Invoke-Control CloseButton
Write-Output 'Capture and restart cancellation passed'
Invoke-Control AddButton
Invoke-Control CloseButton
if (!$process.CloseMainWindow()) { throw 'Close request failed' }
Wait-WindowState $false
Write-Output 'Close to tray passed'
$second = Start-Process -FilePath $path -PassThru
if (!$second.WaitForExit(8000) -or $second.ExitCode -ne 0) { throw 'Second instance did not exit cleanly' }
Wait-WindowState $true
Write-Output 'Single instance activation passed'
Invoke-Control SettingsButton
Invoke-Control SecondaryButton
if (!$process.WaitForExit(5000) -or $process.ExitCode -ne 0) { throw 'Application did not exit cleanly' }
Write-Output 'Settings and shutdown passed'
