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
$output = Join-Path $artifacts 'publish/win-x64'
$inventory = Get-Content runtime-files.txt
$scratch = $null
try {
    if (!$PublishDirectory) {
        $scratch = New-Item -ItemType Directory -Path (Join-Path $artifacts "publish-$([guid]::NewGuid())")
        $PublishDirectory = $scratch.FullName
        dotnet publish src/ExboSwitcher.App -c Release -r win-x64 --self-contained true -p:PublishAot=true -o $PublishDirectory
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
    if ($root.TrimEnd('\') -ne $output) {
        foreach ($entry in $inventory) {
            $destination = Join-Path $output $entry
            [void][IO.Directory]::CreateDirectory((Split-Path -Parent $destination))
            Copy-Item -LiteralPath (Join-Path $root $entry) -Destination $destination -Force
        }
    }
    Write-Output (Join-Path $output 'ExboSwitcher.App.exe')
} finally {
    # Only remove a temporary directory created by this invocation.
    if ($scratch -and $scratch.Parent.FullName -eq $artifacts -and
        $scratch.Name -match '^publish-[0-9a-f-]{36}$' -and
        (Resolve-Path -LiteralPath $scratch.FullName).Path -eq $scratch.FullName -and
        !((Get-Item -LiteralPath $scratch.FullName).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $scratch.FullName -Recurse -Force
    }
}
