param([string]$Executable, [switch]$SyntheticDesktop, [switch]$SetupFromTray)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
if (Get-Process ExboSwitcher,ExboSwitcher.App -ErrorAction SilentlyContinue | Where-Object {
    !$SyntheticDesktop -or $_.ProcessName -eq 'ExboSwitcher.App'
}) { throw 'Close the running app first.' }
$directory = Join-Path $env:LOCALAPPDATA ExboSwitcher
if ($SyntheticDesktop) {
    $directory = Join-Path $directory Demo
    if ($env:EXBO_DEMO_SESSION) {
        $directory = Join-Path $directory ([guid]$env:EXBO_DEMO_SESSION).ToString('N')
    }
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
    $Executable = Join-Path $release.FullName 'ExboSwitcher.exe'
}
$path = (Resolve-Path -LiteralPath $Executable).Path
$showSetup = !(Test-Path "$directory/settings.json") -and !(Test-Path "$directory/profiles.dat") -and
    !(Test-Path "$directory/profiles.dat*.bak") -and !(Test-Path "$directory/recovery.dat")
if (Test-Path "$directory/settings.json") {
    $showSetup = (Get-Content "$directory/settings.json" -Raw | ConvertFrom-Json).InitialSetupCompleted -eq $false
}
if ($SetupFromTray) {
    if (!$SyntheticDesktop -or !$showSetup) { throw 'Use a fresh synthetic session for the tray setup test.' }
    $process = Start-Process -FilePath $path -ArgumentList '--tray' -PassThru
} else {
    $process = Start-Process -FilePath $path -PassThru
}
function Wait-WindowState([bool]$visible) {
    for ($i = 0; $i -lt 100; $i++) {
        Start-Sleep -Milliseconds 100
        $process.Refresh()
        if ($process.HasExited) { throw "Unexpected exit $($process.ExitCode)" }
        if (($process.MainWindowHandle -ne 0) -eq $visible) { return }
    }
    throw "Expected window visibility $visible"
}
function Invoke-Control([string]$id, [string]$value, [switch]$Owned) {
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    for ($i = 0; $i -lt 40; $i++) {
        Start-Sleep -Milliseconds 100
        $root = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        if ($Owned) {
            $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children,
                [System.Windows.Automation.Condition]::TrueCondition)
            $child = $windows | Where-Object { $_.Current.NativeWindowHandle -ne 0 -and
                $_.Current.IsEnabled -and $_.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition) } |
                Select-Object -First 1
            if (!$child) { continue }
            if ($root.Current.IsEnabled) { throw 'Owner is still enabled.' }
            $root = $child
            if ($id -in 'PrimaryButton','CloseButton') {
                $buttons = foreach ($buttonId in 'CloseButton','PrimaryButton') {
                    $match = [System.Windows.Automation.PropertyCondition]::new(
                        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $buttonId)
                    $button = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $match)
                    if ($button -and !$button.Current.IsOffscreen) { $button.Current.BoundingRectangle }
                }
                if (@($buttons).Count -eq 2 -and $buttons[0].Right -ge $buttons[1].Left) {
                    throw "Expected cancellation to the left of confirmation in $($root.Current.Name)"
                }
            }
        }
        $control = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($control -and $control.Current.IsEnabled) {
            if ($id -in 'SettingsAppSection','SettingsLauncherSection') {
                $section = $control.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
                if ($section.Current.ExpandCollapseState -ne 'Collapsed') { throw "$id should start collapsed" }
                $section.Expand()
            } elseif ($value) {
                $control.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($value)
            } elseif ($control.Current.ControlType -eq [System.Windows.Automation.ControlType]::CheckBox) {
                $control.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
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
if ($SetupFromTray) {
    Start-Sleep -Seconds 2
    Restore-FromTray
}
Wait-WindowState $true
if ($showSetup) {
    if ($SyntheticDesktop) {
        if ($SetupFromTray) {
            Invoke-Control CloseButton -Owned
            if (!(Get-Content "$directory/settings.json" -Raw | ConvertFrom-Json).InitialSetupCompleted) {
                throw 'Skipping did not persist.'
            }
            $original = Get-Content "$directory/runtime/settings.json" -Raw
            Invoke-Control LauncherButton
            Invoke-Control SettingsButton
            Invoke-Control SettingsAppSection -Owned
            Invoke-Control SettingsStartup -Owned
            Invoke-Control SettingsLauncherSection -Owned
            Invoke-Control SettingsLauncherTray -Owned
            Invoke-Control PrimaryButton -Owned
            Invoke-Control CloseButton
            if ((Get-Content "$directory/runtime/settings.json" -Raw) -cne $original) {
                throw 'Cancelling launcher shutdown changed settings.'
            }
            Invoke-Control PrimaryButton -Owned
            Invoke-Control PrimaryButton
            Write-Output 'Setup from tray, skip, inline settings and close consent passed'
        } else {
            Invoke-Control SetupAutoLaunchGame -Owned
            Invoke-Control PrimaryButton -Owned
            if (!(Get-Content "$directory/settings.json" -Raw | ConvertFrom-Json).AutoLaunchGame) {
                throw 'Automatic game launch was not saved.'
            }
        }
        $config = Get-Content "$directory/runtime/settings.json" -Raw | ConvertFrom-Json
        if ($config.exit_new -ne 0 -or $config.tray -or $config.run_on_start -ne $true) { throw 'Launcher setup failed.' }
        $startup = 'HKCU:\Software\ExboSwitcherDemo'
        if ($env:EXBO_DEMO_SESSION) { $startup += '\' + ([guid]$env:EXBO_DEMO_SESSION).ToString('N') }
        if ((Get-ItemProperty "$startup\Startup").ExboSwitcher -ne ('"' + $path + '" --tray')) {
            throw 'Synthetic startup registration failed.'
        }
    } else {
        Invoke-Control CloseButton -Owned
    }
    if (!(Get-Content "$directory/settings.json" -Raw | ConvertFrom-Json).InitialSetupCompleted) {
        throw 'Setup decision was not recorded.'
    }
    Write-Output 'First-run setup passed'
}
if ($SyntheticDesktop) {
    if ($showSetup) {
        $config.exit_new = 1
        $config | ConvertTo-Json | Set-Content "$directory/runtime/settings.json" -Encoding ASCII
    }
    Invoke-Control SwitchButton
    Restore-FromTray
    if ($showSetup -and (Get-Content "$directory/runtime/settings.json" -Raw | ConvertFrom-Json).exit_new -ne 0) {
        throw 'Profile switch did not synchronize the launcher.'
    }
    $main = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    $active = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'ActiveProfile')
    if ($main.FindAll([System.Windows.Automation.TreeScope]::Descendants, $active).Count -ne 1) {
        throw 'Expected one active profile after sign-in.'
    }
    $mark = $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $active).Current.BoundingRectangle
    $menu = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'ProfileMenuButton')
    $buttons = $main.FindAll([System.Windows.Automation.TreeScope]::Descendants, $menu)
    $aligned = $shifted = $false
    foreach ($button in $buttons) {
        $rect = $button.Current.BoundingRectangle
        if ([Math]::Abs(($rect.Top + $rect.Bottom) - ($mark.Top + $mark.Bottom)) -le 2) {
            $shifted = [Math]::Abs($rect.Right - $mark.Left) -le 1
        } elseif ([Math]::Abs($rect.Right - $mark.Right) -le 1) {
            $aligned = $true
        }
    }
    if (!$aligned -or !$shifted) { throw 'Incorrect menu position relative to active profile.' }
    Write-Output 'Sign-in to tray and profile menu alignment passed'
    Invoke-Control ManualButton
    Invoke-Control CloseButton -Owned
    Write-Output 'Direct profile sign-in and manual sign-in cancellation passed'
    Invoke-Control ManualButton
    Invoke-Control PrimaryButton -Owned
    Wait-WindowState $false
    $key = 'HKCU:\Software\ExboSwitcherDemo\Software\EXBO'
    if ($env:EXBO_DEMO_SESSION) {
        $key = 'HKCU:\Software\ExboSwitcherDemo\' + ([guid]$env:EXBO_DEMO_SESSION).ToString('N') + '\Software\EXBO'
    }
    $before = Get-ItemProperty -LiteralPath $key
    $newId = "demo-$([guid]::NewGuid())"
    $newAuto = if ($before.EXBO_AUTO_AUTH -eq 'true') { 'false' } else { 'true' }
    $newRoot = if ($before.root -eq 'D:\Demo\Updated') { 'C:\Demo\Updated' } else { 'D:\Demo\Updated' }
    Set-ItemProperty -LiteralPath $key -Name root -Value $newRoot
    Set-ItemProperty -LiteralPath $key -Name EXBO_AUTO_AUTH -Value $newAuto
    Set-ItemProperty -LiteralPath $key -Name EXBO_SESSION -Value $newId
    Restore-FromTray
    Start-Sleep -Milliseconds 700
    Set-ItemProperty -LiteralPath $key -Name EXBO_SESSION -Value $before.EXBO_SESSION
    Set-ItemProperty -LiteralPath $key -Name EXBO_AUTO_AUTH -Value $before.EXBO_AUTO_AUTH
    Set-ItemProperty -LiteralPath $key -Name root -Value $before.root
    Invoke-Control SwitchButton
    Wait-WindowState $false
    $updated = Get-ItemProperty -LiteralPath $key
    if ($updated.EXBO_SESSION -cne $newId -or $updated.EXBO_AUTO_AUTH -ne $newAuto -or
        $updated.root -ne $newRoot -or $updated.EXBO_LOGIN -cne $before.EXBO_LOGIN) {
        throw 'Manual sign-in did not persist updated settings.'
    }
    Restore-FromTray
    Start-Sleep -Milliseconds 500
    Write-Output 'Manual sign-in refresh passed'
    $resize = $main.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
    $normal = $main.Current.BoundingRectangle
    $resize.Resize(100, 100)
    Start-Sleep -Milliseconds 500
    if (!$process.CloseMainWindow()) { throw 'Could not hide compact window.' }
    Wait-WindowState $false
    Set-ItemProperty -LiteralPath $key -Name EXBO_SESSION -Value "demo-$([guid]::NewGuid())"
    Restore-FromTray
    $ignore = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'IgnoreProfile')
    for ($i = 0; $i -lt 40; $i++) {
        Start-Sleep -Milliseconds 100
        $offer = $main.FindAll([System.Windows.Automation.TreeScope]::Children,
            [System.Windows.Automation.Condition]::TrueCondition) | Where-Object {
                $_.Current.NativeWindowHandle -and $_.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $ignore)
            } | Select-Object -First 1
        if ($offer) { break }
    }
    if (!$offer -or $offer.Current.BoundingRectangle.Width -le $main.Current.BoundingRectangle.Width) {
        throw 'Profile change prompt was constrained by the compact window.'
    }
    $resources = [xml](Get-Content "$PSScriptRoot/../src/ExboSwitcher.App/Strings/ru-RU/Resources.resw" -Raw -Encoding UTF8)
    $title = ($resources.root.data | Where-Object name -eq 'ChangedProfile').value
    if ($offer.Current.Name -ne $title) { throw 'Unexpected profile change window title.' }
    $bounds = @{}
    foreach ($id in 'IgnoreProfile','PrimaryButton','CloseButton') {
        $condition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
        $part = $offer.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if (!$part -or $part.Current.IsOffscreen -or !$offer.Current.BoundingRectangle.Contains($part.Current.BoundingRectangle)) {
            throw "Clipped profile change control $id"
        }
        $bounds[$id] = $part.Current.BoundingRectangle
    }
    if ([Math]::Abs($bounds.CloseButton.Left - $bounds.IgnoreProfile.Left) -gt 1 -or
        [Math]::Abs($bounds.PrimaryButton.Right - $bounds.IgnoreProfile.Right) -gt 1 -or
        $bounds.CloseButton.Right -ge $bounds.PrimaryButton.Left) {
        throw 'Profile change buttons are not aligned to opposite edges.'
    }
    Invoke-Control CloseButton -Owned
    Set-ItemProperty -LiteralPath $key -Name EXBO_SESSION -Value $updated.EXBO_SESSION
    $resize.Resize($normal.Width, $normal.Height)
    Start-Sleep -Milliseconds 500
    Write-Output 'Independent profile change prompt at minimum size passed'
    Invoke-Control ProfileMenuButton
    Invoke-Control ManualShortMenuItem
    Invoke-Control PrimaryButton -Owned
    Wait-WindowState $false
    Set-ItemProperty -LiteralPath $key -Name EXBO_LOGIN -Value "Other-$([guid]::NewGuid())"
    Set-ItemProperty -LiteralPath $key -Name EXBO_SESSION -Value "demo-$([guid]::NewGuid())"
    Restore-FromTray
    # Dismiss the independent offer to add the other account.
    Invoke-Control CloseButton -Owned
    Invoke-Control SwitchButton
    Wait-WindowState $false
    $original = Get-ItemProperty -LiteralPath $key
    if ($original.EXBO_LOGIN -cne $updated.EXBO_LOGIN -or $original.EXBO_SESSION -cne $updated.EXBO_SESSION) {
        throw 'Manual sign-in overwrote the source with a different account.'
    }
    Restore-FromTray
    Start-Sleep -Milliseconds 500
    Write-Output 'Manual sign-in with a different login preserved the source'
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    foreach ($id in 'SaveRootButton','CaptureButton','RefreshButton','RevealButton','LoginText','Dates',
        'EditButton','DeleteButton','RootPath') {
        $condition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
        if ($root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)) {
            throw "Unexpected control $id"
        }
    }
    $originalMark = $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $active)
    Invoke-Control ExportButton
    Invoke-Control CloseButton -Owned
    Invoke-Control ProfileMenuButton
    Invoke-Control ExportMenuItem
    Invoke-Control PrimaryButton -Owned
    $exportPath = Join-Path $directory "export-$([guid]::NewGuid()).exrg"
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class DemoSaveDialog {
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessageW(IntPtr hwnd, uint message, IntPtr param, string text);
    [DllImport("user32.dll")]
    public static extern bool PostMessageW(IntPtr hwnd, uint message, int wParam, int lParam);
}
'@
    $dialogClass = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ClassNameProperty, '#32770')
    for ($attempt = 0; $attempt -lt 30; $attempt++) {
        Start-Sleep -Milliseconds 150
        $picker = $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $dialogClass)
        if (!$picker) { continue }
        $controls = $picker.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition)
        $edit = $controls | Where-Object { $_.Current.ClassName -eq 'Edit' -and $_.Current.AutomationId -eq '1001' }
        $save = $controls | Where-Object { $_.Current.ClassName -eq 'Button' -and $_.Current.AutomationId -eq '1' }
        if ($edit -and $save) { break }
    }
    if (!$edit -or !$save) { throw 'Missing save dialog controls.' }
    if (![DemoSaveDialog]::SendMessageW($edit.Current.NativeWindowHandle, 0xC, [IntPtr]::Zero, $exportPath).ToInt64()) {
        throw 'Could not set demo export destination.'
    }
    [void][DemoSaveDialog]::PostMessageW($save.Current.NativeWindowHandle, 0xF5, 0, 0)
    Invoke-Control CloseButton -Owned
    if (!(Test-Path -LiteralPath $exportPath -PathType Leaf)) { throw 'Missing exported demo profile.' }
    try {
        $exportBytes = [IO.File]::ReadAllBytes($exportPath)
        if ($exportBytes.Length -le 33 -or [Text.Encoding]::ASCII.GetString($exportBytes, 0, 4) -cne 'EXRG' -or
            $exportBytes[4] -ne 1 -or [Text.Encoding]::Unicode.GetString($exportBytes, 33, $exportBytes.Length - 33).Contains('EXBO_SESSION')) {
            throw 'Unexpected demo profile export.'
        }
    } finally {
        Remove-Item -LiteralPath $exportPath
    }
    Write-Output 'Profile export cancellation and save passed'
    Invoke-Control ProfileMenuButton
    Invoke-Control EditMenuItem
    Invoke-Control CloseButton -Owned
    $afterEdit = $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $active)
    if (!$afterEdit -or ![System.Windows.Automation.Automation]::Compare($originalMark, $afterEdit)) {
        throw 'Profile list was rebuilt on editor cancellation.'
    }
    Write-Output 'Card details and editor passed'
}
Invoke-Control MoreButton
Invoke-Control RestartButton
Invoke-Control CloseButton -Owned
Write-Output 'Restart cancellation passed'
Invoke-Control AddButton
if ($SyntheticDesktop) {
    $expected = ($resources.root.data | Where-Object name -eq 'ProfileExists').value -f $original.EXBO_LOGIN
    $message = $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::NameProperty, $expected))
    if (!$message) { throw "Missing duplicate message: $expected" }
    $primary = $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'PrimaryButton'))
    if (!$primary -or $primary.Current.IsEnabled) { throw 'Duplicate registry profile allows saving.' }
    Write-Output 'Named duplicate notification passed'
}
Invoke-Control CloseButton -Owned
if (!$process.CloseMainWindow()) { throw 'Close request failed' }
Restore-FromTray
Write-Output 'Close to tray and single instance activation passed'
if ($SyntheticDesktop) {
    $originalMark = $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $active)
}
Invoke-Control SettingsButton
if ($SyntheticDesktop) {
    $checkBox = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'SettingsFavorites')
    $settingsButton = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'SettingsAppSection')
    function Get-FavoritesToggle {
        $dialog = $main.FindAll([System.Windows.Automation.TreeScope]::Children,
            [System.Windows.Automation.Condition]::TrueCondition) | Where-Object {
                $_.Current.NativeWindowHandle -ne 0 -and
                $_.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $settingsButton)
            } | Select-Object -First 1
        $link = $dialog.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'GitHubLink'))
        if (!$link -or !$link.Current.IsEnabled -or $link.Current.IsOffscreen -or
            $link.Current.Name -notlike '*GitHub*' -or !$link.Current.IsKeyboardFocusable) {
            throw 'GitHub link is missing or inaccessible in Settings.'
        }
        Invoke-Control SettingsAppSection -Owned
        $dialog.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $checkBox).GetCurrentPattern(
            [System.Windows.Automation.TogglePattern]::Pattern)
    }
    $toggle = Get-FavoritesToggle
    $savedState = $toggle.Current.ToggleState
    $toggle.Toggle()
    if ($toggle.Current.ToggleState -eq $savedState) { throw 'Settings toggle did not change.' }
}
Invoke-Control CloseButton -Owned
if ($SyntheticDesktop) {
    $afterSettings = $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $active)
    if (!$afterSettings -or ![System.Windows.Automation.Automation]::Compare($originalMark, $afterSettings)) {
        throw 'Profile list was rebuilt on settings cancellation.'
    }
}
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class TrayTest {
    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    public static extern bool PostMessageW(IntPtr hwnd, uint message, int wParam, int lParam);
}
'@
$window = $process.MainWindowHandle
if ($SyntheticDesktop) {
    Invoke-Control SettingsButton
    if ((Get-FavoritesToggle).Current.ToggleState -ne $savedState) { throw 'Cancelled settings survived reopening.' }
    $form = [TrayTest]::GetForegroundWindow()
    if ($form -eq $window -or !$form -or
        [System.Windows.Automation.AutomationElement]::FromHandle($form).Current.ProcessId -ne $process.Id) {
        throw 'Settings window did not receive focus.'
    }
    Add-Type -AssemblyName System.Windows.Forms
    $settingsWindow = [System.Windows.Automation.AutomationElement]::FromHandle($form)
    Invoke-Control SettingsLauncherSection -Owned
    $pick = $settingsWindow.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'SettingsPickPath'))
    if (!$pick -or $pick.Current.IsEnabled) { throw 'Automatic discovery should disable the file picker.' }
    $pathLabel = $settingsWindow.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'SettingsPath'))
    $expectedPath = Join-Path $directory 'java\bin\ExboLauncher.exe'
    if ($pathLabel.Current.Name -notlike "* - $expectedPath") { throw 'Missing automatic path.' }
    foreach ($id in 'SettingsAutoLaunchGame','SettingsLauncherTray','SettingsAutoPath') {
        $item = $settingsWindow.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id))
        if (!$item -or !$item.Current.IsEnabled) { throw "Missing launcher option $id" }
        $pattern = $item.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        $before = $pattern.Current.ToggleState
        $pattern.Toggle()
        if ($before -eq $pattern.Current.ToggleState) { throw "Could not toggle $id" }
        if ($id -eq 'SettingsLauncherTray') { $trayPattern = $pattern; $chosenTray = $pattern.Current.ToggleState }
    }
    if (!$pick.Current.IsEnabled) { throw 'Manual selection should enable the file picker.' }
    if ($pathLabel.Current.Name -ne $expectedPath) { throw 'Missing manual path.' }
    if ($trayPattern.Current.ToggleState -ne $chosenTray) { throw 'Changing discovery reset the tray choice.' }
    Write-Output 'Inline launcher settings passed'
    [void][TrayTest]::PostMessageW($form, 0x10, 0, 0)
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $foreground = [TrayTest]::GetForegroundWindow()
        if ($foreground -eq $window) { break }
        if ($foreground -ne $form) { throw 'Focus left the app while closing settings.' }
    } while ($timer.ElapsedMilliseconds -lt 2000)
    if ($foreground -ne $window) { throw 'Settings did not return focus to the owner.' }
    Write-Output 'Direct focus return on settings close passed'
}
function Open-TrayMenu([switch]$ChangedFavorites) {
    # The synthetic shell notification does not grant foreground activation.
    [void](New-Object -ComObject WScript.Shell).AppActivate($process.Id)
    Start-Sleep -Milliseconds 150
    [void][TrayTest]::PostMessageW($window, 0x809A, 0x00640064, 0x1007B)
    for ($i = 0; $i -lt 50; $i++) {
        Start-Sleep -Milliseconds 100
        $handle = [TrayTest]::GetForegroundWindow()
        if (!$handle -or $handle -eq $window) { continue }
        $popup = [System.Windows.Automation.AutomationElement]::FromHandle($handle)
        if ($popup.Current.ProcessId -ne $process.Id) { continue }
        $condition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Button)
        $buttons = $popup.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)
        $ids = @($buttons | ForEach-Object { $_.Current.AutomationId }) -join ','
        if ($ids -notmatch '^TrayOpen,TrayLaunch,(TrayProfile,){0,3}TrayExit$') { continue }
        $expectedCounts = if ($ChangedFavorites) { 3, 5 } else { 4 }
        if ($SyntheticDesktop -and $buttons.Count -notin $expectedCounts) {
            throw "Unexpected demo menu: $ids"
        }
        Start-Sleep -Milliseconds 200
        return $handle
    }
    throw "Tray menu did not open with the expected commands: $ids"
}
$menu = Open-TrayMenu
Add-Type -AssemblyName System.Windows.Forms
[System.Windows.Forms.SendKeys]::SendWait('{ESC}')
Start-Sleep -Milliseconds 300
if ([TrayTest]::GetForegroundWindow() -eq $menu) { throw 'Escape did not dismiss the menu.' }
if ($SyntheticDesktop) {
    Invoke-Control Favorite
    $changed = Open-TrayMenu -ChangedFavorites
    if ($changed -ne $menu) { throw 'The menu window was recreated.' }
    [System.Windows.Forms.SendKeys]::SendWait('{ESC}')
    Start-Sleep -Milliseconds 300
    Invoke-Control Favorite
    $menu = Open-TrayMenu
    [System.Windows.Forms.SendKeys]::SendWait('{DOWN}{DOWN}{ENTER}')
    Wait-WindowState $false
    Restore-FromTray
    $menu = Open-TrayMenu
    [System.Windows.Forms.SendKeys]::SendWait('{DOWN}{ENTER}')
    # The simulated launcher is already running after applying a favorite.
    Invoke-Control CloseButton -Owned
    $menu = Open-TrayMenu
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
    Start-Sleep -Milliseconds 500
    if ([TrayTest]::GetForegroundWindow() -ne $window) { throw 'Open did not activate the main window.' }
    Write-Output 'Reused tray menu, favorite refresh, apply, launch and open passed'
}
$menu = Open-TrayMenu
[System.Windows.Forms.SendKeys]::SendWait('{UP}{ENTER}')
if (!$process.WaitForExit(5000) -or $process.ExitCode -ne 0) { throw 'Application did not exit cleanly' }
Write-Output 'Settings and shutdown passed'
