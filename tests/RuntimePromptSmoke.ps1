param([Parameter(Mandatory)][string]$Package, [switch]$VerifyDownload)
$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path (Join-Path $Package 'ExboSwitcher.App.exe')).Path
$demo = (Resolve-Path "$PSScriptRoot/../artifacts/demo").Path
if (!$exe.StartsWith("$demo\", [StringComparison]::OrdinalIgnoreCase)) { throw 'Use a synthetic demo build.' }
[xml]$strings = Get-Content "$PSScriptRoot/../src/ExboSwitcher.App/Strings/ru-RU/Resources.resw" -Raw -Encoding UTF8
Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class RuntimeProbe {
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern int GetDlgItemText(IntPtr hwnd, int id, StringBuilder text, int count);
    [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr hwnd, uint msg, int w, int l);
    public static string Label(IntPtr hwnd, int id) {
        var text = new StringBuilder(512);
        GetDlgItemText(hwnd, id, text, 512);
        return text.ToString();
    }
}
'@
function Wait-Label([int]$id, [string]$key) {
    $expected = $strings.SelectSingleNode("//data[@name='$key']/value").InnerText
    for ($i=0; $i -lt 100; $i++) {
        Start-Sleep -Milliseconds 100
        $app.Refresh()
        if ($app.HasExited) { throw "Startup failed: $($app.ExitCode)" }
        if ($app.MainWindowHandle -eq 0) { continue }
        $label = [RuntimeProbe]::Label($app.MainWindowHandle, $id)
        if ($label -ceq $expected) { return }
    }
    throw "Expected $key, found $label"
}
function Send-Command([int]$id) {
    if (![RuntimeProbe]::PostMessageW($app.MainWindowHandle, 0x111, $id, 0)) { throw 'Command failed' }
}
$oldSession = $env:EXBO_DEMO_SESSION
$oldScenario = $env:EXBO_DEMO_RUNTIME
try {
    $scenarios = @('cancel','failure','success')
    if ($VerifyDownload) { $scenarios += 'verify' }
    foreach ($scenario in $scenarios) {
        $env:EXBO_DEMO_SESSION = [guid]::NewGuid().ToString('N')
        $env:EXBO_DEMO_RUNTIME = $scenario
        $folder = New-Item -ItemType Directory -Path "$env:LOCALAPPDATA/ExboSwitcher/Demo/$env:EXBO_DEMO_SESSION"
        Set-Content "$folder/settings.json" '{"InitialSetupCompleted":true,"CloseToTray":false}' -Encoding ASCII
        $app = Start-Process -FilePath $exe -PassThru
        try {
            Wait-Label 10 RuntimeTitle
            Wait-Label 1 RuntimeAccept
            Wait-Label 2 Cancel
            if ($scenario -ne 'cancel') { Send-Command 1 }
            if ($scenario -eq 'failure') {
                Wait-Label 11 RuntimeNetwork
                Wait-Label 1 SetupRetry
                Send-Command 1
                Start-Sleep -Milliseconds 100
            }
            if ($scenario -in 'cancel','failure') {
                Send-Command 2
                if (!$app.WaitForExit(5000) -or $app.ExitCode -eq 0) { throw 'Expected cancellation' }
            } else {
                $dialog = $app.MainWindowHandle
                for ($i=0; $i -lt 1200; $i++) {
                    Start-Sleep -Milliseconds 100
                    $app.Refresh()
                    if ($app.HasExited) { throw "Unexpected exit $($app.ExitCode)" }
                    if ($app.MainWindowHandle -and $app.MainWindowHandle -ne $dialog) { break }
                    if ([RuntimeProbe]::Label($dialog, 10) -eq $strings.SelectSingleNode("//data[@name='RuntimeFailed']/value").InnerText) {
                        throw [RuntimeProbe]::Label($dialog, 11)
                    }
                }
                if (!$app.MainWindowHandle -or $app.MainWindowHandle -eq $dialog) { throw 'No WinUI window' }
                Start-Sleep -Milliseconds 600
                if (!$app.CloseMainWindow() -or !$app.WaitForExit(6000) -or $app.ExitCode) { throw 'Shutdown failed' }
            }
            Write-Output "$scenario passed"
        } finally {
            if (!$app.HasExited) { [void]$app.CloseMainWindow() }
        }
    }
} finally {
    $env:EXBO_DEMO_SESSION = $oldSession
    $env:EXBO_DEMO_RUNTIME = $oldScenario
}
