param([ValidateRange(1, 1000)][int]$Cycles = 100, [ValidateRange(0, 600)][int]$IdleSeconds = 45,
    [string]$Executable = "$PSScriptRoot/../artifacts/demo/win-x64/ExboSwitcher.App.exe",
    [guid]$Session = [guid]::NewGuid(), [switch]$Benchmark)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
if (!('SettingsProbe' -as [type])) {
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class SettingsProbe {
    [DllImport("user32.dll")] public static extern int GetGuiResources(IntPtr process, int type);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr owner, int command);
    [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr window, int message, IntPtr w, IntPtr l);
}
'@
}
function Find-Control($id) {
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}
function Read-Resources($stage) {
    if ($Benchmark) {
        $counter = Get-CimInstance Win32_PerfRawData_PerfProc_Process -Filter "IDProcess = $($app.Id)"
        if (!$counter) { throw 'Missing process performance counters.' }
    }
    $app.Refresh()
    if ($app.HasExited) { throw "Demo exited at $stage" }
    $sample = [ordered]@{
        Stage = $stage
        WSMiB = [math]::Round($app.WorkingSet64 / 1MB, 2)
        PrivateMiB = [math]::Round($app.PrivateMemorySize64 / 1MB, 2)
        Handles = $app.HandleCount
        GDI = [SettingsProbe]::GetGuiResources($app.Handle, 0)
        USER = [SettingsProbe]::GetGuiResources($app.Handle, 1)
    }
    if ($Benchmark) { $sample.PrivateWSMiB = [math]::Round($counter.WorkingSetPrivate / 1MB, 2) }
    [pscustomobject]$sample
}

$previous = $env:EXBO_DEMO_SESSION
$env:EXBO_DEMO_SESSION = $Session.ToString('N')
$directory = Join-Path $env:LOCALAPPDATA "ExboSwitcher/Demo/$env:EXBO_DEMO_SESSION"
$app = $null
try {
    $path = (Resolve-Path $Executable).Path
    if (!(Test-Path $directory)) {
        New-Item -ItemType Directory -Path $directory | Out-Null
        Set-Content "$directory/settings.json" '{"InitialSetupCompleted":true,"CloseToTray":false}' -Encoding ASCII
    }
    $startup = [Diagnostics.Stopwatch]::StartNew()
    $app = Start-Process -FilePath $path -PassThru
    $button = $null
    $visible = $null
    while ($startup.ElapsedMilliseconds -lt 10000) {
        if ($Benchmark) { [Threading.Thread]::Sleep(1) } else { Start-Sleep -Milliseconds 100 }
        $app.Refresh()
        if ($app.HasExited) { throw 'Demo failed to start.' }
        $main = $app.MainWindowHandle
        if ($main -eq [IntPtr]::Zero) { continue }
        $root = [System.Windows.Automation.AutomationElement]::FromHandle($main)
        if ($null -eq $visible) { $visible = $startup.Elapsed.TotalMilliseconds }
        if ($Benchmark -and (!(Find-Control AddButton).Current.IsEnabled -or !(Find-Control ProfileMenuButton))) { continue }
        $button = Find-Control SettingsButton
        if ($button -and $button.Current.IsEnabled) { break }
    }
    if (!$button -or !$button.Current.IsEnabled) { throw 'Settings button unavailable.' }
    if ($Benchmark) {
        [pscustomobject]@{ Stage = 'Startup'; VisibleMs = $visible; ReadyMs = $startup.Elapsed.TotalMilliseconds }
        Start-Sleep -Milliseconds 600
    }
    $invoke = $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    Read-Resources 0
    for ($cycle = 1; $cycle -le $Cycles; $cycle++) {
        $clock = [Diagnostics.Stopwatch]::StartNew()
        $invoke.Invoke()
        do {
            if ($Benchmark) { [Threading.Thread]::Sleep(1) } else { Start-Sleep -Milliseconds 10 }
            if ($clock.ElapsedMilliseconds -gt 5000) { throw "Open timeout at $cycle" }
            $child = [SettingsProbe]::GetWindow($main, 6) # GW_ENABLEDPOPUP
        } until ($child -ne $main -and [SettingsProbe]::IsWindowVisible($child) -and ![SettingsProbe]::IsWindowEnabled($main))
        if ($Benchmark) {
            [pscustomobject]@{ Stage = 'Settings'; Cycle = $cycle; OpenMs = $clock.Elapsed.TotalMilliseconds }
        }
        [uint32]$childProcess = 0
        [void][SettingsProbe]::GetWindowThreadProcessId($child, [ref]$childProcess)
        if ($childProcess -ne $app.Id -or [SettingsProbe]::GetWindow($child, 4) -ne $main) {
            throw "Unexpected popup at $cycle"
        }
        if (![SettingsProbe]::PostMessageW($child, 0x10, 0, 0)) { throw "Close failed at $cycle" }
        while (![SettingsProbe]::IsWindowEnabled($main) -or [SettingsProbe]::IsWindowVisible($child)) {
            if ($clock.ElapsedMilliseconds -gt 10000) { throw "Close timeout at $cycle" }
            Start-Sleep -Milliseconds 10
        }
        if ($cycle % 10 -eq 0 -or $cycle -eq $Cycles) { Read-Resources $cycle }
    }
    Start-Sleep -Seconds $IdleSeconds
    Read-Resources 'Idle'
} finally {
    $env:EXBO_DEMO_SESSION = $previous
    if ($app -and !$app.HasExited) {
        if ($child -and $childProcess -eq $app.Id -and [SettingsProbe]::IsWindowVisible($child)) {
            [void][SettingsProbe]::PostMessageW($child, 0x10, 0, 0)
            Start-Sleep -Milliseconds 500
        }
        $app.Refresh()
        [void]$app.CloseMainWindow()
        if (!$app.WaitForExit(5000)) { Write-Warning 'Demo did not exit.' }
    }
}
