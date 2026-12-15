using namespace System.Windows.Automation
param([string]$Executable = "$PSScriptRoot\..\artifacts\demo\win-x64\ExboSwitcher.App.exe")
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
function Open-Import([string[]]$files) {
    Invoke-Button MoreButton
    Invoke-Button ImportButton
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
    $null = Wait-Element CloseButton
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
    Open-Import 'DemoTester.reg'
    $null = Get-Field ImportName DemoTester
    Invoke-Button CloseButton
    Open-Import 'DemoTester.reg'
    (Get-Field ImportName DemoTester).SetValue('Imported')
    (Get-Field ImportRoot 'C:\Users\Demo\AppData\Roaming\EXBO').SetValue('D:\Games\Imported')
    $null = Get-Field ImportRoot 'D:\Games\Imported'
    Invoke-Button PrimaryButton
    Assert-Profile Imported
    Write-Output 'Single import, cancellation and preview edits passed.'
    Open-Import @('DemoTester.reg','broken.reg','DemoGuest.reg')
    $null = Wait-Element DuplicateCard
    $null = Wait-Element ImportHeader
    $null = Get-Field ImportName DemoGuest
    Invoke-Button PrimaryButton
    Assert-Profile DemoGuest
    Write-Output 'Batch import with duplicate and damaged files passed.'
    Close-Demo
    Start-Demo
    Assert-Profile Imported
    Assert-Profile DemoGuest
    Close-Demo
    Write-Output 'Both profiles survived restart.'
} finally {
    $env:EXBO_DEMO_SESSION = $previous
    if ($app -and !$app.HasExited) {
        [void]$app.CloseMainWindow()
        if (!$app.WaitForExit(3000)) { $app.Kill(); $app.WaitForExit() }
    }
    if ($created) {
        $resolved = (Resolve-Path -LiteralPath $folder).Path
        if ((Split-Path $resolved) -ne $demoRoot -or (Split-Path $resolved -Leaf) -notmatch '^[a-f0-9]{32}$') {
            throw 'Unexpected demo folder.'
        }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
