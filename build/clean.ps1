[CmdletBinding(SupportsShouldProcess)]
param()

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Split-Path -Parent $PSScriptRoot)).Path
if (!(Test-Path -LiteralPath (Join-Path $root 'ExboSwitcher.slnx') -PathType Leaf)) {
    throw 'Expected the solution root.'
}
if ((Get-Item -LiteralPath $PSScriptRoot).Attributes -band [IO.FileAttributes]::ReparsePoint) {
    throw 'Unexpected build directory link.'
}

function Test-GeneratedTree([IO.DirectoryInfo]$Directory) {
    foreach ($entry in $Directory.EnumerateFileSystemInfos()) {
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { return $false }
        if ($entry -is [IO.DirectoryInfo] -and !(Test-GeneratedTree $entry)) { return $false }
    }
    return $true
}

# Local experiments and backups can coexist with releases under artifacts.
# Only remove standard project outputs. Never guess whether a release is disposable.
$targets = @('build\__pycache__', 'TestResults')
foreach ($parent in 'src', 'tests') {
    $base = Get-Item -LiteralPath (Join-Path $root $parent)
    if ($base.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected link: $base" }
    foreach ($project in $base.EnumerateDirectories()) {
        if ($project.Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
        if (!$project.GetFiles('*.csproj').Length) { continue }
        foreach ($name in 'bin', 'obj', 'TestResults') {
            $targets += "$parent\$($project.Name)\$name"
        }
    }
}
foreach ($relative in $targets) {
    $path = Join-Path $root $relative
    if (!(Test-Path -LiteralPath $path -PathType Container)) { continue }
    $target = Get-Item -LiteralPath $path -Force
    if ($target.FullName -ne $path -or !$path.StartsWith("$root\", [StringComparison]::OrdinalIgnoreCase) -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint) -or !(Test-GeneratedTree $target)) {
        throw "Unsafe cleanup target: $path"
    }
    $tracked = git -C $root ls-files -- ($relative.Replace('\', '/'))
    if ($LASTEXITCODE -ne 0 -or $tracked) { throw "Cannot verify untracked output: $path" }
    if ($PSCmdlet.ShouldProcess($path, 'Remove generated directory')) {
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}
