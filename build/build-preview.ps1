param([string]$PublishDirectory, [switch]$Archive)
if ($Archive -and $PublishDirectory) { throw 'Archives require a fresh production build.' }
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $repoRoot
git check-ignore -q -- examples/
if ($LASTEXITCODE -ne 0 -or (git ls-files -- examples) -or (git log HEAD -- examples)) {
    throw 'Check the private file exclusions.'
}
$artifacts = Join-Path $repoRoot 'artifacts'
if ((Test-Path -LiteralPath $artifacts) -and
    ((Get-Item -LiteralPath $artifacts).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Unexpected artifacts link.'
}
$parent = Join-Path $artifacts 'publish'
$exeName = 'ExboSwitcher.exe'
$legacyExeName = 'ExboSwitcher.App.exe'
$inventory = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'runtime-files.txt')
$knownFiles = $inventory + (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'legacy-runtime-files.txt'))
$scratch = $null
$stage = $null

function Initialize-NativeTools {
    if ($env:IlcUseEnvironmentalTools -eq 'true') { return }
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (!(Test-Path -LiteralPath $vswhere)) { return }
    $query = @('-latest', '-prerelease', '-products', '*', '-requires', 'Microsoft.VisualStudio.Component.VC.Tools.x86.x64')
    if (& $vswhere @query -property installationPath) { return }

    # A split installation can have the linker and matching libraries in different editions.
    $roots = @(& $vswhere -all -prerelease -products '*' -property installationPath)
    $tools = foreach ($root in $roots) {
        Get-ChildItem -LiteralPath "$root\VC\Tools\MSVC" -Directory -ErrorAction SilentlyContinue |
            Where-Object Name -Match '^\d+\.\d+\.\d+$'
    }
    $sdk = Get-ChildItem -LiteralPath "${env:ProgramFiles(x86)}\Windows Kits\10\Lib" -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^10\.0\.\d+\.\d+$' -and
            (Test-Path -LiteralPath "$($_.FullName)\um\x64\kernel32.lib") -and
            (Test-Path -LiteralPath "$($_.FullName)\ucrt\x64\libucrt.lib") } |
        Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
    if (!$sdk) { return }
    foreach ($tool in $tools | Sort-Object { [version]$_.Name } -Descending) {
        $bin = "$($tool.FullName)\bin\Hostx64\x64"
        if (!(Test-Path -LiteralPath "$bin\link.exe")) { continue }
        $libs = $tools | Where-Object { $_.Name -eq $tool.Name -and
            (Test-Path -LiteralPath "$($_.FullName)\lib\x64\libcmt.lib") } | Select-Object -First 1
        if (!$libs) { continue }
        $env:Path = "$bin;$env:Path"
        $env:LIB = "$($libs.FullName)\lib\x64;$($sdk.FullName)\um\x64;$($sdk.FullName)\ucrt\x64"
        $env:IlcUseEnvironmentalTools = 'true'
        Write-Verbose "Using split MSVC $($tool.Name) and Windows SDK $($sdk.Name)"
        return
    }
}

try {
    if (!$PublishDirectory) {
        $scratch = New-Item -ItemType Directory -Path (Join-Path $artifacts "publish-$([guid]::NewGuid())")
        $PublishDirectory = Join-Path $scratch.FullName 'package'
        $oldPath, $oldLib, $oldTools = $env:Path, $env:LIB, $env:IlcUseEnvironmentalTools
        try {
            Initialize-NativeTools
            dotnet publish src/ExboSwitcher.App -c Release -r win-x64 --self-contained true -p:PublishAot=true "-p:BaseOutputPath=$($scratch.FullName)/bin/" -o $PublishDirectory
            if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
        } finally {
            $env:Path, $env:LIB, $env:IlcUseEnvironmentalTools = $oldPath, $oldLib, $oldTools
        }
    }
    $root = (Resolve-Path -LiteralPath $PublishDirectory).Path
    foreach ($entry in $inventory) {
        if ($entry -notmatch '^[a-zA-Z0-9_./-]+\.(dll|xbf|pri|exe|winmd|mui|png)$' -or
            $entry -match '(^/|\.\.|examples/)' -or ($entry -like '*.exe' -and $entry -ne $exeName)) {
            throw "Unexpected entry $entry"
        }
        $source = Get-Item -LiteralPath (Join-Path $root $entry)
        if ($source.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected link $entry" }
        $bytes = [IO.File]::ReadAllBytes($source.FullName)
        foreach ($encoding in [Text.Encoding]::ASCII,[Text.Encoding]::Unicode) {
            $content = $encoding.GetString($bytes)
            foreach ($needle in @($env:USERPROFILE, $repoRoot, "Windows Registry Editor Version 5.00`r`n[HKEY")) {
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
        ((Test-Path -LiteralPath (Join-Path $_.FullName $exeName) -PathType Leaf) -or
         (Test-Path -LiteralPath (Join-Path $_.FullName $legacyExeName) -PathType Leaf))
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
        foreach ($item in Get-ChildItem -LiteralPath $previous -Force -Recurse) {
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
                (!$item.PSIsContainer -and $item.FullName.Substring($previous.Length + 1).Replace('\','/') -notin $knownFiles)) {
                throw "Unexpected file in release directory: $item"
            }
        }
    }
    if ($Archive) {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $version = ([xml](Get-Content -Raw -LiteralPath 'src/ExboSwitcher.App/ExboSwitcher.App.csproj')).Project.PropertyGroup.Version
        if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Expected a major.minor.patch version.' }
        $name = "ExboSwitcher_v$version.zip"
        $zip = Join-Path $scratch.FullName $name
        $target = Join-Path $artifacts $name
        [IO.Compression.ZipFile]::CreateFromDirectory($stage.FullName, $zip)
        $check = Join-Path $scratch.FullName 'unpacked'
        [IO.Compression.ZipFile]::ExtractToDirectory($zip, $check)
        foreach ($entry in $inventory) {
            $sourceHash = Get-FileHash -LiteralPath (Join-Path $stage.FullName $entry)
            if ((Get-FileHash -LiteralPath (Join-Path $check $entry)).Hash -ne $sourceHash.Hash) {
                throw "Archive verification failed: $entry"
            }
        }
        if (Test-Path -LiteralPath $target) {
            if ((Get-Item -LiteralPath $target).Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Unexpected archive link: $target"
            }
            [IO.File]::Replace($zip, $target, (Join-Path $scratch.FullName 'previous.zip'))
        } else {
            [IO.File]::Move($zip, $target)
        }
        Write-Output $target
    }
    [IO.Directory]::Move($stage.FullName, $output)
    $stage = $null
    $newExe = Join-Path $output $exeName
    foreach ($release in $releases) {
        $previous = $release.FullName
        if ($release.Parent.FullName -ne $parent -or (Resolve-Path -LiteralPath $previous).Path -ne $previous) {
            throw "Unexpected release path: $previous"
        }
        # Preserve an existing startup registration only when it points to this release.
        $runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
        $command = (Get-ItemProperty -LiteralPath $runKey -Name ExboSwitcher -ErrorAction SilentlyContinue).ExboSwitcher
        $oldPaths = @((Join-Path $previous $exeName), (Join-Path $previous $legacyExeName))
        foreach ($oldExe in $oldPaths) {
            if ($command -in @("`"$oldExe`"", "`"$oldExe`" --tray")) {
                Set-ItemProperty -LiteralPath $runKey -Name ExboSwitcher -Value "`"$newExe`" --tray"
            }
        }
        if (Get-Process ExboSwitcher,ExboSwitcher.App -ErrorAction SilentlyContinue | Where-Object Path -in $oldPaths) {
            Write-Verbose "Keeping running release: $previous"
            continue
        }
        Remove-Item -LiteralPath $previous -Recurse -Force
    }
    Write-Output $newExe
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
