using namespace System.Windows.Automation
param([string]$Executable = "$PSScriptRoot\..\artifacts\demo\win-x64\ExboSwitcher.App.exe")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Security
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class StartupTray {
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string type, string title);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr hwnd, uint message, int w, int l);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    public static IntPtr Find(uint process) {
        IntPtr hwnd = IntPtr.Zero;
        while ((hwnd = FindWindowExW(IntPtr.Zero, hwnd, "Static", "ExboSwitcher.Tray")) != IntPtr.Zero) {
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid == process) return hwnd;
        }
        return IntPtr.Zero;
    }
}
'@
$path = (Resolve-Path -LiteralPath $Executable).Path
if (Get-Process ExboSwitcher.App -ErrorAction SilentlyContinue | Where-Object Path -eq $path) {
    throw 'Close the demo first.'
}
function Wait-Control([string]$id) {
    $condition = [PropertyCondition]::new([AutomationElement]::AutomationIdProperty, $id)
    for ($i = 0; $i -lt 80; $i++) {
        Start-Sleep -Milliseconds 100
        $app.Refresh()
        if ($app.HasExited) { throw "Unexpected exit waiting for $id" }
        if ($app.MainWindowHandle -eq 0) { continue }
        $root = [AutomationElement]::FromHandle($app.MainWindowHandle)
        $control = $root.FindFirst([TreeScope]::Descendants, $condition)
        if ($control -and $control.Current.IsEnabled) { return $control }
    }
    throw "Missing control $id"
}
function Invoke-Action([string]$id) {
    $control = Wait-Control $id
    Start-Sleep -Milliseconds 300
    if ($id -like 'Tray*' -and ![StartupTray]::IsWindowVisible($app.MainWindowHandle)) {
        throw "Tray menu closed before invoking $id"
    }
    $control.GetCurrentPattern([InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 500
}
$previous = $env:EXBO_DEMO_SESSION
try {
    # Exercise InvokePattern on a normal window first. Its first invocation can dismiss a transient menu.
    foreach ($scenario in 'Toggle','TrayExit','TrayOpen','Recovery','BadJournal') {
        $env:EXBO_DEMO_SESSION = [guid]::NewGuid().ToString('N')
        $folder = [IO.Path]::GetFullPath((Join-Path $env:LOCALAPPDATA "ExboSwitcher/Demo/$env:EXBO_DEMO_SESSION"))
        New-Item -ItemType Directory -Path $folder | Out-Null
        Set-Content "$folder/settings.json" '{"InitialSetupCompleted":true,"CloseToTray":false}' -Encoding ASCII
        $journal = "$folder/recovery.dat"
        if ($scenario -eq 'Recovery') {
            $record = [Text.Encoding]::UTF8.GetBytes("Restart/v1`n$folder\java\bin\ExboLauncher.exe")
            [IO.File]::WriteAllBytes($journal, [Security.Cryptography.ProtectedData]::Protect(
                $record, $null, [Security.Cryptography.DataProtectionScope]::CurrentUser))
        } elseif ($scenario -eq 'BadJournal') {
            Set-Content $journal 'invalid demo journal' -Encoding ASCII
        }
        $app = Start-Process -FilePath $path -ArgumentList '--tray' -PassThru
        if ($scenario -eq 'Recovery') {
            $null = Wait-Control Forget
            Invoke-Action PrimaryButton
            if (Test-Path $journal) { throw 'Recovery did not complete.' }
        } elseif ($scenario -eq 'BadJournal') {
            Invoke-Action CloseButton
            if (!(Test-Path $journal)) { throw 'Damaged journal was removed.' }
        } else {
            for ($i = 0; $i -lt 60; $i++) {
                Start-Sleep -Milliseconds 100
                $app.Refresh()
                if ($app.MainWindowHandle -ne 0) { throw 'Unexpected visible window during startup.' }
                $hostWindow = [StartupTray]::Find($app.Id)
                if ($hostWindow -ne 0) { break }
            }
            $action = if ($scenario -eq 'Toggle') { 0x10400 } else { 0x1007B }
            if ($hostWindow -eq 0) { throw 'Missing startup tray icon host.' }
            if (![StartupTray]::PostMessageW($hostWindow, 0x809A, 0x00640064, $action)) {
                throw 'Startup notification failed.'
            }
            if ($scenario -ne 'Toggle') { Invoke-Action $scenario }
            else {
                $null = Wait-Control AddButton
                Invoke-Action SettingsButton
                Invoke-Action CloseButton
            }
            if ([StartupTray]::Find($app.Id) -ne 0) { throw 'Startup window survived handoff.' }
        }
        if ($scenario -ne 'TrayExit') {
            $null = Wait-Control AddButton
            if (!$app.CloseMainWindow()) { throw 'Could not close the demo.' }
        }
        if (!$app.WaitForExit(5000) -or $app.ExitCode -ne 0) { throw "Shutdown failed for $scenario" }
        Write-Output "$scenario passed"
    }
} finally {
    $env:EXBO_DEMO_SESSION = $previous
}
