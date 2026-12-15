param([ValidateRange(1, 1000)][int]$Cycles = 40, [ValidateRange(0, 600)][int]$IdleSeconds = 8,
    [switch]$StartupOnly, [switch]$Audit)
$ErrorActionPreference = 'Stop'
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class TrayProbe {
    [DllImport("kernel32.dll")] static extern bool GetProcessIoCounters(IntPtr process, [Out] ulong[] counters);
    public static ulong[] IO(IntPtr process) {
        var values = new ulong[6];
        if (!GetProcessIoCounters(process, values)) throw new InvalidOperationException();
        return values;
    }
    delegate bool Callback(IntPtr hwnd, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(Callback callback, IntPtr data);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern int GetGuiResources(IntPtr process, int type);
    [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr hwnd, uint message, int w, int l);
    public static IntPtr Visible(uint process, IntPtr exclude) {
        IntPtr result = IntPtr.Zero;
        EnumWindows((hwnd, data) => {
            uint id;
            GetWindowThreadProcessId(hwnd, out id);
            if (id != process || hwnd == exclude || !IsWindowVisible(hwnd)) return true;
            result = hwnd;
            return false;
        }, IntPtr.Zero);
        return result;
    }
}
'@
function Measure-Idle($seconds) {
    $app.Refresh()
    $cpu = $app.TotalProcessorTime
    $io = [TrayProbe]::IO($app.Handle)
    Start-Sleep -Seconds $seconds
    $app.Refresh()
    $after = [TrayProbe]::IO($app.Handle)
    "Idle $seconds s: $(($app.TotalProcessorTime - $cpu).TotalMilliseconds) ms CPU, $($after[3]-$io[3]) read, $($after[4]-$io[4]) written"
}
function Read-Resources($stage) {
    if ($StartupOnly -or $Audit) {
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
        GDI = [TrayProbe]::GetGuiResources($app.Handle, 0)
    }
    if ($StartupOnly -or $Audit) { $sample.PrivateWSMiB = [math]::Round($counter.WorkingSetPrivate / 1MB, 2) }
    [pscustomobject]$sample
}
function Wait-Hidden([IntPtr]$window) {
    $timeout = [Diagnostics.Stopwatch]::StartNew()
    while ([TrayProbe]::IsWindowVisible($window)) {
        if ($timeout.ElapsedMilliseconds -gt 5000) { throw 'Window did not hide.' }
        Start-Sleep -Milliseconds 10
    }
}
$previous = $env:EXBO_DEMO_SESSION
$env:EXBO_DEMO_SESSION = [guid]::NewGuid().ToString('N')
$directory = Join-Path $env:LOCALAPPDATA "ExboSwitcher/Demo/$env:EXBO_DEMO_SESSION"
$app = $null
$main = [IntPtr]::Zero
try {
    $path = (Resolve-Path "$PSScriptRoot/../artifacts/demo/win-x64/ExboSwitcher.App.exe").Path
    New-Item -ItemType Directory -Path $directory | Out-Null
    Set-Content "$directory/settings.json" '{"InitialSetupCompleted":true,"CloseToTray":false}' -Encoding ASCII
    $app = Start-Process -FilePath $path -ArgumentList '--tray' -PassThru
    Start-Sleep -Seconds 3
    if ([TrayProbe]::Visible($app.Id, $main) -ne 0) { throw 'Expected tray startup.' }
    if ($StartupOnly -or $Audit) { Read-Resources 'Tray' }
    if ($Audit) { Measure-Idle 15 }
    $firstShow = [Diagnostics.Stopwatch]::StartNew()
    $second = Start-Process -FilePath $path -PassThru
    do {
        $main = [TrayProbe]::Visible($app.Id, [IntPtr]::Zero)
        if ($firstShow.ElapsedMilliseconds -gt 8000) { throw 'No visible window after activation.' }
        if ($main -eq 0) { Start-Sleep -Milliseconds 5 }
    } until ($main -ne 0)
    $firstShow.Stop()
    if (!$second.WaitForExit(8000) -or $second.ExitCode -ne 0) { throw 'Activation failed.' }
    Start-Sleep -Milliseconds 600
    if ($StartupOnly -or $Audit) {
        "First visible window via second launch (ms): $($firstShow.ElapsedMilliseconds)"
        Read-Resources 'Visible'
    }
    if ($Audit) { Measure-Idle 15 }
    if ($main -eq 0 -or ![TrayProbe]::PostMessageW($main, 0x809A, 0, 0x10400)) { throw 'Toggle failed.' }
    Wait-Hidden $main
    Start-Sleep -Milliseconds 500
    if ($StartupOnly) { Read-Resources 'Hidden'; return }
    Read-Resources 0
    if ($Audit) { $before = [TrayProbe]::IO($app.Handle) }
    $times = [Collections.Generic.List[long]]::new()
    for ($cycle = 1; $cycle -le $Cycles; $cycle++) {
        $timer = [Diagnostics.Stopwatch]::StartNew()
        if (![TrayProbe]::PostMessageW($main, 0x809A, 0x00640064, 0x1007B)) { throw 'Menu request failed.' }
        do {
            Start-Sleep -Milliseconds 10
            if ($timer.ElapsedMilliseconds -gt 5000) { throw "Menu timeout at $cycle" }
            $menu = [TrayProbe]::Visible($app.Id, $main)
        } until ($menu -ne 0)
        $times.Add($timer.ElapsedMilliseconds)
        if (![TrayProbe]::PostMessageW($menu, 0x10, 0, 0)) { throw "Close failed at $cycle" }
        Wait-Hidden $menu
        if ($cycle % 10 -eq 0 -or $cycle -eq $Cycles) { Read-Resources $cycle }
    }
    if ($Audit) { "Menu read bytes: $(([TrayProbe]::IO($app.Handle))[3] - $before[3])" }
    Start-Sleep -Seconds $IdleSeconds
    Read-Resources 'Idle'
    $sorted = @($times | Sort-Object)
    if ($Audit) {
        "Menu range (ms): $($sorted[0]) to $($sorted[-1])"
        Measure-Idle 30
    }
    "Median visibility latency (ms): $(($sorted[[math]::Floor(($Cycles-1)/2)] + $sorted[[math]::Floor($Cycles/2)]) / 2)"
} finally {
    $env:EXBO_DEMO_SESSION = $previous
    if ($app -and !$app.HasExited) {
        if ($main -ne 0) { [void][TrayProbe]::PostMessageW($main, 0x10, 0, 0) }
        if (!$app.WaitForExit(5000)) { throw 'Demo did not exit.' }
    }
}
