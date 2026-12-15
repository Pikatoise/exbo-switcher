param(
    [Parameter(Mandatory)][string]$MakePri,
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$Output,
    [Parameter(Mandatory)][string]$AppPri
)
$ErrorActionPreference = 'Stop'
$MakePri = (Resolve-Path -LiteralPath $MakePri).Path
$Source = (Resolve-Path -LiteralPath $Source).Path
$Output = [IO.Directory]::CreateDirectory($Output).FullName

function Read-ResourceMap([string]$path) {
    $dump = Join-Path $Output 'dump.xml'
    & $MakePri dump /if $path /of $dump /dt detailed /o | Out-Null
    if ($LASTEXITCODE) { throw "Cannot dump $path" }
    $xml = [xml]::new()
    $xml.PreserveWhitespace = $true
    $xml.Load($dump)
    if ($xml.SelectNodes('/PriInfo/ResourceMap').Count -ne 1) { throw "Unexpected maps in $path" }
    return $xml
}

function Get-Candidates([xml]$xml) {
    # MakePRI renumbers indexes. Compare the actual keys, qualifiers, fallback scores and payloads.
    $entries = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach ($candidate in $xml.SelectNodes('//NamedResource/Candidate')) {
        $key = $candidate.ParentNode.uri + '|' + $candidate.type
        foreach ($qualifier in $candidate.SelectNodes('QualifierSet/Qualifier')) {
            $key += "|$($qualifier.name)=$($qualifier.value):$($qualifier.priority):$($qualifier.scoreAsDefault)"
        }
        $value = $candidate.SelectSingleNode('Value|Base64Value')
        if (!$value) { throw "Missing payload for $key" }
        $entries.Add($key, $value.InnerText)
    }
    return $entries
}

@'
<resources targetOsVersion="10.0.0" majorVersion="1">
  <index root="." startIndexAt="filtered.pri.xml">
    <default><qualifier name="Language" value="ru-RU" /></default>
    <indexer-config type="PRIINFO" />
  </index>
</resources>
'@ | Set-Content -LiteralPath (Join-Path $Output 'config.xml') -Encoding ASCII

foreach ($name in $AppPri,'Microsoft.UI.Xaml.Controls.pri','Microsoft.UI.pri','Microsoft.WindowsAppRuntime.pri') {
    $inputFile = Join-Path $Source $name
    if ($name -ne $AppPri -and !(Test-Path -LiteralPath $inputFile)) { continue }
    $result = Join-Path $Output $name
    $xml = Read-ResourceMap $inputFile
    $authority = $xml.PriInfo.ResourceMap.name
    $unwanted = '//Candidate[@type="String"][QualifierSet/Qualifier[@name="Language" and @value!="EN-US" and @value!="RU-RU"]]'
    foreach ($candidate in $xml.SelectNodes($unwanted)) { [void]$candidate.ParentNode.RemoveChild($candidate) }
    if ($xml.SelectSingleNode('//NamedResource[not(Candidate)]')) { throw "Missing fallback in $name" }
    $expected = Get-Candidates $xml
    $xml.Save((Join-Path $Output 'filtered.pri.xml'))
    & $MakePri new /pr $Output /cf (Join-Path $Output 'config.xml') /in $authority /of $result /o | Out-Null
    if ($LASTEXITCODE) { throw "Cannot rebuild $name" }
    $actual = Get-Candidates (Read-ResourceMap $result)
    if ($actual.Count -ne $expected.Count) { throw "Changed resource count in $name" }
    foreach ($key in $expected.Keys) {
        if (!$actual.ContainsKey($key) -or ![string]::Equals($actual[$key], $expected[$key], [StringComparison]::Ordinal)) {
            throw "Changed resource in $name at $key"
        }
    }
    Write-Output "$name ($authority) $($expected.Count) candidates, $((Get-Item $inputFile).Length) -> $((Get-Item $result).Length) bytes"
}
