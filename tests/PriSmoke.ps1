param([Parameter(Mandatory)][string]$Package, [Parameter(Mandatory)][string]$MakePri)
$ErrorActionPreference = 'Stop'
$Package = (Resolve-Path -LiteralPath $Package).Path
$MakePri = (Resolve-Path -LiteralPath $MakePri).Path
$files = @(Get-ChildItem -LiteralPath $Package -Recurse -File)
$names = $files | ForEach-Object { $_.FullName.Substring($Package.Length + 1).Replace('\','/') }
$inventory = Get-Content -LiteralPath "$PSScriptRoot/../build/runtime-files.txt"
if (Compare-Object $inventory $names) { throw 'Package differs from build/runtime-files.txt' }
if ($files | Where-Object Extension -eq '.mui') { throw 'WinUI languages belong to the shared runtime' }
Write-Output "$($files.Count) files, $(($files | Measure-Object Length -Sum).Sum) bytes"

# Use the installed x64 framework for resource lookup, without changing Windows preferences.
$framework = Get-AppxPackage -Name Microsoft.WindowsAppRuntime.2 |
    Where-Object Architecture -eq 'X64' | Sort-Object { [version]$_.Version } -Descending | Select-Object -First 1
if (!$framework) { throw 'Windows App Runtime 2 x64 is required' }
$mrm = Join-Path $framework.InstallLocation 'MRM.dll'
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class PriProbe {
    const string Lib = @"$mrm";
    [DllImport(Lib, CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern int MrmCreateResourceManager(string path, out IntPtr manager);
    [DllImport(Lib)] static extern void MrmDestroyResourceManager(IntPtr manager);
    [DllImport(Lib)] static extern int MrmCreateResourceContext(IntPtr manager, out IntPtr context);
    [DllImport(Lib)] static extern void MrmDestroyResourceContext(IntPtr context);
    [DllImport(Lib, CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern int MrmSetQualifier(IntPtr context, string name, string value);
    [DllImport(Lib, CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern int MrmLoadStringResource(IntPtr manager, IntPtr context, IntPtr map, string key, out IntPtr value);
    [DllImport(Lib)] static extern void MrmFreeResource(IntPtr value);

    public static string[] Read(string path, string language, string[] keys) {
        IntPtr manager, context;
        Marshal.ThrowExceptionForHR(MrmCreateResourceManager(path, out manager));
        try {
            Marshal.ThrowExceptionForHR(MrmCreateResourceContext(manager, out context));
            try {
                Marshal.ThrowExceptionForHR(MrmSetQualifier(context, "Language", language));
                return Array.ConvertAll(keys, key => {
                    IntPtr value;
                    Marshal.ThrowExceptionForHR(MrmLoadStringResource(manager, context, IntPtr.Zero, key, out value));
                    try { return Marshal.PtrToStringUni(value); }
                    finally { MrmFreeResource(value); }
                });
            } finally { MrmDestroyResourceContext(context); }
        } finally { MrmDestroyResourceManager(manager); }
    }
}
"@
$dump = Join-Path $env:TEMP "ExboPri-$([guid]::NewGuid()).xml"
try {
    foreach ($file in $files | Where-Object Extension -eq '.pri') {
        & $MakePri dump /if $file.FullName /of $dump /dt detailed /o | Out-Null
        if ($LASTEXITCODE) { throw "Cannot dump $file" }
        $xml = [xml]::new()
        $xml.PreserveWhitespace = $true
        $xml.Load($dump)
        $resources = $xml.SelectNodes('//NamedResource[Candidate[@type="String"]]')
        $keys = @($resources | ForEach-Object { $_.uri -replace '^ms-resource://[^/]+/', '' })
        if (!$keys.Count) { throw "No strings in $file" }
        $tags = $xml.SelectNodes('//Candidate/QualifierSet/Qualifier[@name="Language"]') |
            ForEach-Object { $_.value } | Sort-Object -Unique
        # Only the app's Russian strings are local. WinUI supplies its own translations.
        if (($tags -join ',') -ne 'RU-RU') { throw "Unexpected qualifiers in $file" }
        foreach ($language in 'RU-RU','EN-US','DE-DE') {
            $values = [PriProbe]::Read($file.FullName, $language, $keys)
            for ($i = 0; $i -lt $keys.Count; $i++) {
                $resource = $resources[$i]
                $candidate = $resource.SelectSingleNode("Candidate[QualifierSet/Qualifier[@value='$language']]")
                if (!$candidate) {
                    $candidate = $resource.SelectSingleNode('Candidate[QualifierSet/Qualifier[@scoreAsDefault="1.0"]]')
                }
                if (!$candidate -or $values[$i] -cne $candidate.SelectSingleNode('Value').InnerText) {
                    throw "Unexpected $language resolution for $($file.Name) $($keys[$i])"
                }
            }
        }
        Write-Output "$($file.Name) passed for $($keys.Count) Russian keys and English/German fallback"
    }
} finally {
    if (Test-Path -LiteralPath $dump) { Remove-Item -LiteralPath $dump }
}
