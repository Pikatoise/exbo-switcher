# Compare pre-published synthetic builds. Never launch the production variants.
param([ValidateRange(2,100)][int]$Pairs = 12)
$ErrorActionPreference = 'Stop'
$demo = (Resolve-Path "$PSScriptRoot/../artifacts/demo").Path
if (Get-Process ExboSwitcher.App -ErrorAction SilentlyContinue | Where-Object Path -like "$demo\*") {
    throw 'Close the running demo first.'
}
$session = [guid]::NewGuid()
$samples = foreach ($pair in 0..$Pairs) {
    # Warm both executables, then alternate which one runs first in each pair.
    $order = if ($pair % 2) { 'Size','Default' } else { 'Default','Size' }
    foreach ($mode in $order) {
        $exe = "$demo/aot-$mode-demo/ExboSwitcher.App.exe"
        $run = & "$PSScriptRoot/SettingsResources.ps1" -Executable $exe -Session $session -Benchmark -Cycles 6 -IdleSeconds 1
        if (!$pair) { continue }
        foreach ($sample in $run) {
            $metrics = switch ($sample.Stage) {
                Startup { 'VisibleMs','ReadyMs' }
                Settings { 'OpenMs' }
                0 { 'PrivateWSMiB','PrivateMiB','Handles','GDI' }
                Idle { 'PrivateWSMiB','PrivateMiB','Handles','GDI' }
            }
            foreach ($metric in $metrics) {
                $stage = switch ($sample.Stage) {
                    Settings { if ($sample.Cycle -eq 1) { 'First' } else { 'Repeat' } }
                    0 { 'Ready' }
                    default { $sample.Stage }
                }
                [pscustomobject]@{ Mode = $mode; Pair = $pair; Metric = "$stage.$metric"; Value = $sample.$metric }
            }
        }
    }
}
$samples | Export-Csv "$demo/aot-samples.csv" -NoTypeInformation
foreach ($group in ($samples | Group-Object Metric,Mode | Sort-Object Name)) {
    $values = @($group.Group.Value | Sort-Object)
    $n = $values.Count
    [pscustomobject]@{
        Metric = $group.Name
        N = $n
        Median = [math]::Round(($values[[math]::Floor(($n-1)/2)] + $values[[math]::Floor($n/2)]) / 2, 2)
        P95 = [math]::Round($values[[math]::Ceiling($n*0.95)-1], 2)
    }
}
