using namespace System.Windows.Automation
param([string]$Executable = "$PSScriptRoot\..\artifacts\demo\win-x64\ExboSwitcher.App.exe", [switch]$DragDrop)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$exe = (Resolve-Path -LiteralPath $Executable).Path
if (Get-Process ExboSwitcher.App -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }) {
    throw 'Close the running demo first.'
}
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class ImportPicker {
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessageW(IntPtr hwnd, uint message, IntPtr param, string text);
    [DllImport("user32.dll")]
    public static extern bool PostMessageW(IntPtr hwnd, uint message, int wParam, int lParam);
}
'@
function Wait-Element($id, $parent = $main, $property = [AutomationElement]::AutomationIdProperty) {
    $condition = [PropertyCondition]::new($property, $id)
    for ($i = 0; $i -lt 60; $i++) {
        Start-Sleep -Milliseconds 100
        $item = $parent.FindFirst([TreeScope]::Descendants, $condition)
        if ($item -and $item.Current.IsEnabled) { return $item }
    }
    throw "Missing enabled control $id"
}
function Invoke-Button($id) {
    (Wait-Element $id).GetCurrentPattern([InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 300
}
function Start-Demo {
    $script:app = Start-Process -FilePath $exe -PassThru
    for ($i = 0; $i -lt 80; $i++) {
        Start-Sleep -Milliseconds 100
        $app.Refresh()
        if ($app.HasExited) { throw 'Demo exited during startup.' }
        if ($app.MainWindowHandle -ne 0) { break }
    }
    $script:main = [AutomationElement]::FromHandle($app.MainWindowHandle)
    $null = Wait-Element MoreButton
    if (!(Test-Path -LiteralPath "$folder\runtime\settings.json")) {
        throw 'Missing isolated demo runtime.'
    }
}
function Select-Tab($id) {
    (Wait-Element $id).GetCurrentPattern([SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 200
}
function Find-Controls($id) {
    $main.FindAll([TreeScope]::Descendants, [PropertyCondition]::new([AutomationElement]::AutomationIdProperty, $id))
}
function Answer-Update($id) {
    $buttons = @(Find-Controls $id)
    $active = @($buttons | Where-Object { $_.Current.IsEnabled })
    if ($buttons.Count -ne 2 -or $active.Count -ne 1) { throw 'Missing modal update confirmation.' }
    $active[0].GetCurrentPattern([InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 500
}
function Open-Import([string[]]$files) {
    Invoke-Button AddButton
    $before = (Wait-Element CloseButton).Current.BoundingRectangle
    Select-Tab ImportTab
    $after = (Wait-Element CloseButton).Current.BoundingRectangle
    if (!$before.Equals($after)) { throw 'Tab change moved the footer.' }
    Add-Files $files
}
function Add-Files([string[]]$files) {
    Invoke-Button PickFiles
    $picker = Wait-Element '#32770' $main ([AutomationElement]::ClassNameProperty)
    Start-Sleep -Milliseconds 500
    $edit = $picker.FindAll([TreeScope]::Descendants, [PropertyCondition]::new(
        [AutomationElement]::ClassNameProperty, 'Edit')) | Where-Object { $_.Current.AutomationId -in '1148','1001' }
    $open = $picker.FindAll([TreeScope]::Descendants, [PropertyCondition]::new(
        [AutomationElement]::AutomationIdProperty, '1')) | Where-Object { $_.Current.ClassName -eq 'Button' }
    if (!$edit -or !$open) { throw 'Missing Open dialog controls.' }
    $selection = ($files | ForEach-Object { '"' + (Join-Path $folder $_) + '"' }) -join ' '
    if ($files.Count -eq 1) { $selection = Join-Path $folder $files[0] }
    if (![ImportPicker]::SendMessageW($edit.Current.NativeWindowHandle, 0xC, [IntPtr]::Zero, $selection).ToInt64()) {
        throw 'Could not set file selection.'
    }
    [void][ImportPicker]::PostMessageW($open.Current.NativeWindowHandle, 0xF5, 0, 0)
    $null = Wait-Element PickFiles
    if ($main.Current.IsEnabled) { throw 'Preview did not disable its owner.' }
}
function Get-Field($id, $expected) {
    $field = (Wait-Element $id).GetCurrentPattern([ValuePattern]::Pattern)
    if ($field.Current.Value -cne $expected) { throw "Unexpected $id value." }
    return $field
}
function Assert-Profile($name) {
    $null = Wait-Element $name (Wait-Element Profiles) ([AutomationElement]::NameProperty)
}
function Test-FileDrop {
    # Exercise the native Windows file drop path without touching the clipboard or clicking.
    Add-Type -ReferencedAssemblies System.Windows.Forms,System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
public static class DemoDrop {
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint id, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    public static void Send(uint demo, int x, int y, string[] files) {
        if (Application.OleRequired() != System.Threading.ApartmentState.STA) throw new InvalidOperationException("Use STA.");
        var context = SetThreadDpiAwarenessContext(new IntPtr(-4));
        var previous = Cursor.Position;
        uint thread = GetCurrentThreadId();
        int ticks = 0;
        using (var source = new Control())
        using (var timer = new System.Threading.Timer(delegate {
            int n = System.Threading.Interlocked.Increment(ref ticks);
            if (n < 8) {
                Cursor.Position = new Point(x + n % 2, y);
                PostThreadMessage(thread, 0x201, new IntPtr(1), new IntPtr((y << 16) | x));
            }
            else PostThreadMessage(thread, 0x202, IntPtr.Zero, new IntPtr((y << 16) | x));
        })) {
            source.CreateControl();
            var data = new DataObject();
            var paths = new System.Collections.Specialized.StringCollection();
            paths.AddRange(files);
            data.SetFileDropList(paths);
            source.QueryContinueDrag += delegate(object sender, QueryContinueDragEventArgs e) {
                uint pid;
                GetWindowThreadProcessId(WindowFromPoint(Cursor.Position), out pid);
                e.Action = e.EscapePressed || pid != demo ? DragAction.Cancel :
                    ticks < 8 ? DragAction.Continue : DragAction.Drop;
            };
            try {
                Cursor.Position = new Point(x, y);
                timer.Change(60,60);
                source.DoDragDrop(data, DragDropEffects.Copy);
            } finally {
                timer.Change(-1,-1);
                Cursor.Position = previous;
                SetThreadDpiAwarenessContext(context);
            }
        }
    }
}
'@
    [void][DemoDrop]::SetForegroundWindow($app.MainWindowHandle)
    [void][DemoDrop]::SetWindowPos($app.MainWindowHandle,[IntPtr](-1),0,0,0,0,3)
    Start-Sleep -Milliseconds 500
    $bounds = $main.Current.BoundingRectangle
    $x = [int]($bounds.Left + $bounds.Width / 2)
    $y = [int]($bounds.Top + $bounds.Height / 2)
    [IO.File]::WriteAllText("$folder\ignored.txt", 'ignored')
    [DemoDrop]::Send($app.Id, $x, $y, @("$folder\ignored.txt", $folder))
    Start-Sleep -Milliseconds 300
    if (!$main.Current.IsEnabled) { throw 'Unsupported files opened a preview.' }
    [IO.File]::WriteAllText("$folder\bad.EXRG", 'broken')
    [DemoDrop]::Send($app.Id, $x, $y, @("$folder\DemoGuest.REG", "$folder\ignored.txt", "$folder\broken.reg", "$folder\bad.EXRG"))
    [void][DemoDrop]::SetWindowPos($app.MainWindowHandle,[IntPtr](-2),0,0,0,0,3)
    $null = Wait-Element ImportDamagedExport
    $null = Wait-Element ImportHeader
    $null = Get-Field ImportName DemoGuest
    if ($main.FindAll([TreeScope]::Descendants, [Condition]::TrueCondition) |
        Where-Object { $_.Current.Name -like '*ignored.txt*' }) { throw 'Unexpected unsupported file.' }
    Invoke-Button CloseButton
    foreach ($id in 'Search','AddButton','SwitchButton') {
        $boundsItem = (Wait-Element $id).Current.BoundingRectangle
        [DemoDrop]::Send($app.Id, ($boundsItem.Left + $boundsItem.Width / 2), ($boundsItem.Top + $boundsItem.Height / 2), @("$folder\DemoTester.reg"))
        $null = Get-Field ImportName DemoTester
        Invoke-Button CloseButton
    }
    $resize = $main.GetCurrentPattern([TransformPattern]::Pattern)
    $resize.Resize(1,1)
    Start-Sleep -Milliseconds 500
    $list = (Wait-Element Profiles).Current.BoundingRectangle
    [void][DemoDrop]::SetWindowPos($app.MainWindowHandle,[IntPtr](-1),0,0,0,0,3)
    [DemoDrop]::Send($app.Id, ($list.Left + $list.Width / 2), ($list.Top + $list.Height / 2), @("$folder\DemoTester.reg"))
    [void][DemoDrop]::SetWindowPos($app.MainWindowHandle,[IntPtr](-2),0,0,0,0,3)
    $null = Get-Field ImportName DemoTester
    Invoke-Button CloseButton
    $resize.Resize($bounds.Width, $bounds.Height)
    Write-Output 'Mixed and compact file drops, filtering and cancellation passed.'
}
function Close-Demo {
    if (!$app.CloseMainWindow() -or !$app.WaitForExit(5000) -or $app.ExitCode -ne 0) {
        throw 'Demo did not exit cleanly.'
    }
}
function ConvertTo-HexString([string]$value, [int]$first) {
    $bytes = [Text.Encoding]::Unicode.GetBytes($value + [char]0)
    $tokens = for ($i = 0; $i -lt $bytes.Length; $i++) {
        $prefix = if ($i -ge $first -and ($i - $first) % 25 -eq 0) { "\`r`n  " } else { '' }
        $prefix + $bytes[$i].ToString('x2')
    }
    'hex(2):' + ($tokens -join ',')
}
function New-RegistryFixture($name, $auto) {
    $lines = @(
        'Windows Registry Editor Version 5.00'
        ''
        '[HKEY_CURRENT_USER\Software\EXBO]'
        '"root"="C:\\Users\\Demo\\AppData\\Roaming\\EXBO"'
        '"EXBO_AUTO_AUTH"=' + (ConvertTo-HexString $auto 20)
        '"EXBO_LOGIN"=' + (ConvertTo-HexString $name 19)
        '"EXBO_SESSION"=' + (ConvertTo-HexString ([guid]::NewGuid().ToString()) 21)
        ''
    )
    [IO.File]::WriteAllLines("$folder\$name.reg", $lines, [Text.Encoding]::Unicode)
}
$previous = $env:EXBO_DEMO_SESSION
$env:EXBO_DEMO_SESSION = [guid]::NewGuid().ToString('N')
$demoKey = "HKCU:\Software\ExboSwitcherDemo\$env:EXBO_DEMO_SESSION"
$demoRoot = [IO.Path]::GetFullPath((Join-Path $env:LOCALAPPDATA 'ExboSwitcher\Demo'))
$folder = Join-Path $demoRoot $env:EXBO_DEMO_SESSION
$app = $null
$created = $false
try {
    $null = New-Item -Path $folder -ItemType Directory
    $created = $true
    [IO.File]::WriteAllText("$folder\settings.json", '{"InitialSetupCompleted":true,"CloseToTray":false}')
    New-RegistryFixture DemoTester true
    New-RegistryFixture DemoGuest false
    [IO.File]::WriteAllText("$folder\broken.reg", 'invalid', [Text.Encoding]::Unicode)
    Start-Demo
    if ($DragDrop) { Test-FileDrop }
    Open-Import 'DemoTester.reg'
    (Get-Field ImportName DemoTester).SetValue('Edited')
    Add-Files @('DemoTester.reg','DemoGuest.reg')
    if (@(Find-Controls ImportCheck).Count -ne 2) { throw 'Repeated file selection did not merge paths.' }
    Select-Tab RegistryTab
    if ((Find-Controls PrimaryButton).Current.IsEnabled) { throw 'Import selection enabled an empty registry.' }
    Select-Tab ImportTab
    $null = Get-Field ImportName Edited
    Invoke-Button RemoveFile
    $null = Get-Field ImportName DemoGuest
    (Get-Field ImportName DemoGuest).SetValue('RiftWalker')
    $null = Wait-Element NameConflict
    if ((Find-Controls ImportCheck).Current.IsEnabled) { throw 'Name conflict allows selection.' }
    (Get-Field ImportName RiftWalker).SetValue('DemoGuest')
    (Wait-Element ImportCheck).GetCurrentPattern([TogglePattern]::Pattern).Toggle()
    $null = Wait-Element PrimaryButton
    Invoke-Button ClearFiles
    if ((Find-Controls PrimaryButton).Current.IsEnabled) { throw 'Cleared list allows import.' }
    $cancel = (Wait-Element CloseButton).Current.BoundingRectangle
    $create = (Find-Controls PrimaryButton).Current.BoundingRectangle
    if ($cancel.Right + 50 -gt $create.Left) { throw 'Import buttons are not separated.' }
    Invoke-Button CloseButton
    $key = "$demoKey\Software\EXBO"
    $null = New-Item -Path $key -Force
    Set-ItemProperty -LiteralPath $key -Name root -Value 'C:\Demo\Games'
    Set-ItemProperty -LiteralPath $key -Name EXBO_LOGIN -Value 'RegistryDemo'
    Set-ItemProperty -LiteralPath $key -Name EXBO_SESSION -Value 'demo-registry'
    Set-ItemProperty -LiteralPath $key -Name EXBO_AUTO_AUTH -Value 'true'
    Open-Import 'DemoTester.reg'
    (Get-Field ImportName DemoTester).SetValue('Imported')
    (Get-Field ImportRoot 'C:\Users\Demo\AppData\Roaming\EXBO').SetValue('D:\Games\Imported')
    $null = Get-Field ImportRoot 'D:\Games\Imported'
    Invoke-Button PrimaryButton
    Assert-Profile Imported
    Write-Output 'Single import, cancellation and preview edits passed.'
    Open-Import 'DemoGuest.reg'
    $null = Get-Field ImportName DemoGuest
    Select-Tab RegistryTab
    $null = Get-Field CardName RegistryDemo
    Invoke-Button PrimaryButton
    Assert-Profile RegistryDemo
    Invoke-Button AddButton
    if ((Find-Controls PrimaryButton).Current.IsEnabled) { throw 'Duplicate registry profile allows saving.' }
    Invoke-Button CloseButton
    Write-Output 'Independent tab actions and registry duplicate prevention passed.'
    Set-ItemProperty -LiteralPath $key -Name EXBO_SESSION -Value 'demo-registry-changed'
    Invoke-Button AddButton
    Invoke-Button PrimaryButton
    Answer-Update CloseButton
    Invoke-Button PrimaryButton
    Answer-Update PrimaryButton
    Invoke-Button AddButton
    if ((Find-Controls PrimaryButton).Current.IsEnabled) { throw 'Registry update did not save the changed ID.' }
    Invoke-Button CloseButton
    Write-Output 'Partial registry match, cancellation and confirmed update passed.'
    Open-Import @('DemoTester.reg','broken.reg','DemoGuest.reg')
    $null = Wait-Element DuplicateCard
    $null = Wait-Element ImportHeader
    $null = Get-Field ImportName DemoGuest
    $checks = @(Find-Controls ImportCheck)
    if ($checks.Count -ne 3 -or @($checks | Where-Object { !$_.Current.IsEnabled }).Count -ne 2) {
        throw 'Expected two disabled import rows.'
    }
    Invoke-Button PrimaryButton
    Assert-Profile DemoGuest
    Write-Output 'Batch import with duplicate and damaged files passed.'
    Close-Demo
    Start-Demo
    Assert-Profile Imported
    Assert-Profile DemoGuest
    Assert-Profile RegistryDemo
    Close-Demo
    Write-Output 'All profiles survived restart.'
} finally {
    $env:EXBO_DEMO_SESSION = $previous
    if ($app -and !$app.HasExited) {
        [void]$app.CloseMainWindow()
        if (!$app.WaitForExit(3000)) { $app.Kill(); $app.WaitForExit() }
    }
    if ($created) {
        if (Test-Path -LiteralPath $demoKey) { Remove-Item -LiteralPath $demoKey -Recurse -Force }
        $resolved = (Resolve-Path -LiteralPath $folder).Path
        if ((Split-Path $resolved) -ne $demoRoot -or (Split-Path $resolved -Leaf) -notmatch '^[a-f0-9]{32}$') {
            throw 'Unexpected demo folder.'
        }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
