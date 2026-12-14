param([string]$Executable = 'artifacts/demo/win-x64/ExboSwitcher.App.exe')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$path = (Resolve-Path $Executable).Path
$settings = Join-Path $env:LOCALAPPDATA 'ExboSwitcher/Demo/settings.json'
if ($env:EXBO_DEMO_SESSION) {
    $session = ([guid]$env:EXBO_DEMO_SESSION).ToString('N')
    $settings = Join-Path $env:LOCALAPPDATA "ExboSwitcher/Demo/$session/settings.json"
}
if (Test-Path $settings) { throw 'Use a demo installation without existing settings.' }
if (Get-Process ExboSwitcher.App -ErrorAction SilentlyContinue | Where-Object Path -eq $path) {
    throw 'Close the demo first.'
}

function Find-WindowControl([string]$id) {
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Open-DemoWindow {
    $script:demo = Start-Process -FilePath $path -PassThru
    Start-Sleep -Milliseconds 1000
    for ($i = 0; $i -lt 100; $i++) {
        Start-Sleep -Milliseconds 100
        $demo.Refresh()
        if ($demo.HasExited) { throw 'Demo exited before loading.' }
        if ($demo.MainWindowHandle -eq 0) { continue }
        $script:root = [System.Windows.Automation.AutomationElement]::FromHandle($demo.MainWindowHandle)
        if ((Find-WindowControl AddButton).Current.IsEnabled) {
            Start-Sleep -Milliseconds 500
            return
        }
    }
    throw 'Demo did not load.'
}

function Close-DemoWindow {
    $demo.Refresh()
    if (!$demo.CloseMainWindow() -or !$demo.WaitForExit(5000)) {
        throw 'Demo failed to close.'
    }
}

function Assert-CompactWindow {
    foreach ($id in 'SettingsButton','Search','Profiles','LauncherButton','MoreButton','AddButton') {
        $control = Find-WindowControl $id
        if (!$control -or $control.Current.IsOffscreen) { throw "Missing $id" }
    }
    if (Find-WindowControl SwitchButton) { throw 'Details are still visible.' }
    $list = Find-WindowControl Profiles
    $items = $list.FindAll([System.Windows.Automation.TreeScope]::Children,
        [System.Windows.Automation.Condition]::TrueCondition)
    if ($items.Count -lt 2 -or $items[0].Current.BoundingRectangle.Height -ne $items[1].Current.BoundingRectangle.Height -or
        $list.Current.BoundingRectangle.Height -lt 2 * $items[0].Current.BoundingRectangle.Height) {
        throw 'Two full profile rows must fit.'
    }
}

[void][IO.Directory]::CreateDirectory((Split-Path $settings))
'{"CloseToTray":false,"WindowWidth":1,"WindowHeight":1}' | Set-Content $settings -Encoding ascii
try {
    Open-DemoWindow
    Assert-CompactWindow
    $minimum = $root.Current.BoundingRectangle
    $resize = $root.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
    Add-Type -TypeDefinition @"
using System.Runtime.InteropServices;
public static class DemoBounds {
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(System.IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool GetClientRect(System.IntPtr hwnd, out Rect rect);
    public struct Rect { public int left, top, right, bottom; }
}
"@
    $client = New-Object DemoBounds+Rect
    [void][DemoBounds]::GetClientRect($demo.MainWindowHandle, [ref]$client)
    $scale = [DemoBounds]::GetDpiForWindow($demo.MainWindowHandle) / 96.0
    $threshold = $minimum.Width - $client.right + [Math]::Ceiling(562 * $scale)
    $resize.Resize($threshold - 1, $minimum.Height)
    Start-Sleep -Milliseconds 500
    Assert-CompactWindow
    $resize.Resize($threshold, $minimum.Height)
    Start-Sleep -Milliseconds 500
    if (!(Find-WindowControl SwitchButton)) { throw 'Details did not return.' }
    $resize.Resize(100, 100)
    Start-Sleep -Milliseconds 500
    Assert-CompactWindow
    if ($root.Current.BoundingRectangle.Size -ne $minimum.Size) { throw 'Minimum size changed.' }
    $resize.Resize($minimum.Width + 60, $minimum.Height + 60)
    $expected = $root.Current.BoundingRectangle.Size
    Close-DemoWindow
    Open-DemoWindow
    if ($root.Current.BoundingRectangle.Size -ne $expected) { throw 'Size was not restored.' }
    Close-DemoWindow
    Write-Output 'Compact layout, minimum size and restart passed.'
} finally {
    if ($demo -and !$demo.HasExited) { Close-DemoWindow }
    Remove-Item -LiteralPath $settings
}
