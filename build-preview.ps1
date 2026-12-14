param([string]$PublishDirectory)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
git check-ignore -q -- examples/
if ($LASTEXITCODE -ne 0 -or (git ls-files -- examples) -or (git log HEAD -- examples)) {
    throw 'Check the private file exclusions.'
}
$artifacts = Join-Path $PSScriptRoot 'artifacts'
if ((Test-Path -LiteralPath $artifacts) -and
    ((Get-Item -LiteralPath $artifacts).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Unexpected artifacts link.'
}
$parent = Join-Path $artifacts 'publish'
$inventory = Get-Content runtime-files.txt
$scratch = $null
$stage = $null
try {
    if (!$PublishDirectory) {
        $scratch = New-Item -ItemType Directory -Path (Join-Path $artifacts "publish-$([guid]::NewGuid())")
        $PublishDirectory = Join-Path $scratch.FullName 'package'
        dotnet publish src/ExboSwitcher.App -c Release -r win-x64 --self-contained true -p:PublishAot=true "-p:BaseOutputPath=$($scratch.FullName)/bin/" -o $PublishDirectory
        if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
    }
    $root = (Resolve-Path -LiteralPath $PublishDirectory).Path
    foreach ($entry in $inventory) {
        if ($entry -notmatch '^[a-zA-Z0-9_./-]+\.(dll|xbf|pri|exe|winmd|mui|png)$' -or
            $entry -match '(^/|\.\.|examples/)' -or ($entry -like '*.exe' -and $entry -ne 'ExboSwitcher.App.exe')) {
            throw "Unexpected entry $entry"
        }
        $source = Get-Item -LiteralPath (Join-Path $root $entry)
        if ($source.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected link $entry" }
        $bytes = [IO.File]::ReadAllBytes($source.FullName)
        foreach ($encoding in [Text.Encoding]::ASCII,[Text.Encoding]::Unicode) {
            $content = $encoding.GetString($bytes)
            foreach ($needle in @($env:USERPROFILE, $PSScriptRoot, "Windows Registry Editor Version 5.00`r`n[HKEY")) {
                if ($content.IndexOf($needle, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                    throw "Local data detected in $entry"
                }
            }
        }
    }
    if ((Test-Path -LiteralPath $parent) -and
        ((Get-Item -LiteralPath $parent).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Unexpected output link: $parent"
    }
    [void][IO.Directory]::CreateDirectory($parent)
    $output = Join-Path $parent (Get-Date -Format 'yyyy-MM-dd_HH-mm-ss')
    $releases = @(Get-ChildItem -LiteralPath $parent -Directory | Where-Object {
        $_.Name -match '^(win-x64|\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2})$' -and
        (Test-Path -LiteralPath (Join-Path $_.FullName 'ExboSwitcher.App.exe') -PathType Leaf)
    })
    if (Test-Path -LiteralPath $output) { throw "Release already exists: $output" }
    $stage = New-Item -ItemType Directory -Path (Join-Path $parent "stage-$([guid]::NewGuid())")
    foreach ($entry in $inventory) {
        $destination = Join-Path $stage.FullName $entry
        [void][IO.Directory]::CreateDirectory((Split-Path -Parent $destination))
        Copy-Item -LiteralPath (Join-Path $root $entry) -Destination $destination
    }
    foreach ($release in $releases) {
        $previous = $release.FullName
        if ($release.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected link: $previous" }
        if (Get-Process ExboSwitcher.App -ErrorAction SilentlyContinue |
            Where-Object Path -eq (Join-Path $previous 'ExboSwitcher.App.exe')) {
            throw 'Close the published app before replacing it.'
        }
        foreach ($item in Get-ChildItem -LiteralPath $previous -Force -Recurse) {
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
                (!$item.PSIsContainer -and $item.FullName.Substring($previous.Length + 1).Replace('\','/') -notin $inventory)) {
                throw "Unexpected file in release directory: $item"
            }
        }
    }
    [IO.Directory]::Move($stage.FullName, $output)
    $stage = $null
    foreach ($release in $releases) {
        $previous = $release.FullName
        if ($release.Parent.FullName -ne $parent -or (Resolve-Path -LiteralPath $previous).Path -ne $previous) {
            throw "Unexpected release path: $previous"
        }
        # Preserve an existing startup registration only when it points to this release.
        $runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
        $command = (Get-ItemProperty -LiteralPath $runKey -Name ExboSwitcher -ErrorAction SilentlyContinue).ExboSwitcher
        $oldExe = Join-Path $previous 'ExboSwitcher.App.exe'
        if ($command -in @("`"$oldExe`"", "`"$oldExe`" --tray")) {
            $newExe = Join-Path $output 'ExboSwitcher.App.exe'
            Set-ItemProperty -LiteralPath $runKey -Name ExboSwitcher -Value "`"$newExe`" --tray"
        }
        Remove-Item -LiteralPath $previous -Recurse -Force
    }
    Write-Output (Join-Path $output 'ExboSwitcher.App.exe')
} finally {
    if ($stage -and $stage.Parent.FullName -eq $parent -and $stage.Name -match '^stage-[0-9a-f-]{36}$' -and
        (Resolve-Path -LiteralPath $stage.FullName).Path -eq $stage.FullName) {
        Remove-Item -LiteralPath $stage.FullName -Recurse -Force
    }
    # Only remove a temporary directory created by this invocation.
    if ($scratch -and $scratch.Parent.FullName -eq $artifacts -and
        $scratch.Name -match '^publish-[0-9a-f-]{36}$' -and
        (Resolve-Path -LiteralPath $scratch.FullName).Path -eq $scratch.FullName -and
        !((Get-Item -LiteralPath $scratch.FullName).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $scratch.FullName -Recurse -Force
    }
}
