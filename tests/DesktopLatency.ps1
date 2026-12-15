# Warm-cache desktop timings on an isolated synthetic build.
param([switch]$Baseline)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class LatencyProbe {
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr owner, int command);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr window, int message, int w, int l);
}
'@
function Find-Control($id) {
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}
function Invoke-Control($id) {
    $control = Find-Control $id
    if (!$control.Current.IsEnabled) { throw "Unavailable control $id" }
    $control.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Wait-Change {
    if ($timer.ElapsedMilliseconds -gt 8000 -or $app.HasExited) { throw 'Window timeout or exit' }
    Start-Sleep -Milliseconds 5
}
function Toggle-Tray {
    if (![LatencyProbe]::PostMessageW($main, 0x809A, 0, 0x10400)) { throw 'Tray callback failed' }
}
function Record-Time($action) {
    [pscustomobject]@{ Action = $action; Milliseconds = $timer.ElapsedMilliseconds }
}
function Measure-Desktop {
    for ($i = 1; $i -le 15; $i++) {
        $timer.Restart()
        Toggle-Tray
        while ([LatencyProbe]::IsWindowVisible($main)) { Wait-Change }
        Start-Sleep -Milliseconds 300
        $timer.Restart()
        if ($i -le 10) { Toggle-Tray } else { $second = Start-Process -FilePath $path -PassThru }
        while (![LatencyProbe]::IsWindowVisible($main)) { Wait-Change }
        if ($i -le 10) { Record-Time Toggle } else {
            Record-Time Activation
            if (!$second.WaitForExit(8000) -or $second.ExitCode) { throw 'Activation failed' }
        }
        Start-Sleep -Milliseconds 350
    }
    for ($i = 1; $i -le 30; $i++) {
        $timer.Restart()
        Invoke-Control SettingsButton
        do {
            Wait-Change
            $child = [LatencyProbe]::GetWindow($main, 6)
        } until ($child -ne $main -and [LatencyProbe]::IsWindowVisible($child))
        Record-Time Settings
        if ([LatencyProbe]::GetWindow($child, 4) -ne $main -or
            ![LatencyProbe]::PostMessageW($child, 0x10, 0, 0)) { throw 'Unexpected dialog' }
        while ([LatencyProbe]::IsWindowVisible($child)) { Wait-Change }
        Start-Sleep -Milliseconds 200
    }
    for ($i = 1; $i -le 6; $i++) {
        $timer.Restart()
        Invoke-Control SwitchButton
        while ([LatencyProbe]::IsWindowVisible($main)) { Wait-Change }
        Record-Time Apply
        Start-Sleep -Milliseconds 300
        Toggle-Tray
        while (![LatencyProbe]::IsWindowVisible($main)) { Wait-Change }
        Start-Sleep -Milliseconds 350
        if (!(Find-Control ActiveProfile)) { throw 'Expected active profile' }
    }
}
$folder = if ($Baseline) { 'baseline-cdfd7d1/published' } else { 'win-x64' }
$path = (Resolve-Path "$PSScriptRoot/../artifacts/demo/$folder/ExboSwitcher.App.exe").Path
if (Get-Process ExboSwitcher.App -ErrorAction SilentlyContinue | Where-Object Path -eq $path) { throw 'Close the demo first' }
$previous = $env:EXBO_DEMO_SESSION
try {
    $env:EXBO_DEMO_SESSION = [guid]::NewGuid().ToString('N')
    $directory = Join-Path $env:LOCALAPPDATA "ExboSwitcher/Demo/$env:EXBO_DEMO_SESSION"
    New-Item -ItemType Directory -Path $directory | Out-Null
    Set-Content "$directory/settings.json" '{"InitialSetupCompleted":true,"CloseToTray":false}' -Encoding ASCII
    $samples = foreach ($run in 0..6) {
        $timer = [Diagnostics.Stopwatch]::StartNew()
        $app = Start-Process -FilePath $path -PassThru
        try {
            do {
                Wait-Change
                $app.Refresh()
                $main = $app.MainWindowHandle
            } until ($main -ne 0)
            if ($run) { Record-Time Visible }
            $root = [System.Windows.Automation.AutomationElement]::FromHandle($main)
            while (!(Find-Control AddButton).Current.IsEnabled -or !(Find-Control ProfileMenuButton)) { Wait-Change }
            if ($run) { Record-Time Ready }
            Start-Sleep -Milliseconds 500
            if ($run -eq 6) { Measure-Desktop }
        } finally {
            if (!$app.HasExited) {
                [void]$app.CloseMainWindow()
                if (!$app.WaitForExit(5000)) { throw 'Demo did not exit' }
            }
        }
    }
    foreach ($group in ($samples | Group-Object Action)) {
        $values = @($group.Group.Milliseconds | Sort-Object)
        $n = $values.Count
        $median = ($values[[math]::Floor(($n-1)/2)] + $values[[math]::Floor($n/2)]) / 2
        "$($group.Name) median $median ms, samples $($group.Group.Milliseconds -join ',')"
    }
} finally { $env:EXBO_DEMO_SESSION = $previous }
