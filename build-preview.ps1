param([string]$PublishDirectory)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
git check-ignore -q -- examples/
if ($LASTEXITCODE -ne 0 -or (git ls-files -- examples) -or (git log HEAD -- examples)) {
    throw 'Check the private file exclusions.'
}
if (!$PublishDirectory) {
    $PublishDirectory = "artifacts/publish-$([guid]::NewGuid())"
    dotnet publish src/ExboSwitcher.App -c Release -r win-x64 --self-contained true -p:PublishAot=true -o $PublishDirectory
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
}
$root = (Resolve-Path $PublishDirectory).Path
$inventory = Get-Content runtime-files.txt
$archive = Join-Path $PSScriptRoot 'artifacts/ExboSwitcher-v1.0.0-preview-win-x64.zip'
$temp = "$archive.$([guid]::NewGuid()).tmp"
$zip = [IO.Compression.ZipFile]::Open($temp, [IO.Compression.ZipArchiveMode]::Create)
try {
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
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $source.FullName, $entry)
    }
} finally { $zip.Dispose() }
$check = [IO.Compression.ZipFile]::OpenRead($temp)
try {
    if ($check.Entries.Count -ne $inventory.Count -or (Compare-Object $inventory $check.Entries.FullName)) {
        throw 'Unexpected archive inventory.'
    }
} finally { $check.Dispose() }
Move-Item -LiteralPath $temp -Destination $archive -Force
Get-FileHash $archive
