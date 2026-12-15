# Publish the synthetic Native AOT app with -p:CatalogBenchmark=true -o artifacts/demo/benchmark.
$ErrorActionPreference = 'Stop'
$path = (Resolve-Path "$PSScriptRoot/../artifacts/demo/benchmark/ExboSwitcher.App.exe").Path
if (Get-Process ExboSwitcher.App -ErrorAction SilentlyContinue | Where-Object Path -like "$(Split-Path $PSScriptRoot)\artifacts\demo\*") {
    throw 'Close the running demo first.'
}
$session = $env:EXBO_DEMO_SESSION
$size = $env:EXBO_BENCH_COUNT
try {
    foreach ($count in 4,100,1000) {
        $env:EXBO_DEMO_SESSION = [guid]::NewGuid().ToString('N')
        $env:EXBO_BENCH_COUNT = $count
        $directory = Join-Path $env:LOCALAPPDATA "ExboSwitcher/Demo/$env:EXBO_DEMO_SESSION"
        New-Item -ItemType Directory -Path $directory | Out-Null
        Set-Content "$directory/settings.json" '{"InitialSetupCompleted":true,"CloseToTray":false}' -Encoding ASCII
        $app = Start-Process -FilePath $path -PassThru
        if (!$app.WaitForExit(60000) -or $app.ExitCode -ne 0) { throw "Benchmark failed for $count profiles." }
        $csv = "$directory/benchmark.csv"
        if (Select-String -Path $csv -Pattern '^ERROR') { throw (Get-Content $csv -Tail 6 | Out-String) }
        foreach ($group in (Import-Csv $csv | Group-Object Action)) {
            $samples = $group.Group
            if ($samples.Count -gt 1) { $samples = $samples | Select-Object -Skip 2 }
            $times = @($samples | ForEach-Object { [double]$_.Milliseconds } | Sort-Object)
            $median = ($times[[math]::Floor(($times.Count-1)/2)] + $times[[math]::Floor($times.Count/2)]) / 2
            [pscustomobject]@{
                Count = $count
                Action = $group.Name
                Loads = ($samples.Loads | Sort-Object -Unique) -join ','
                Rebinds = ($samples.Rebinds | Sort-Object -Unique) -join ','
                MedianMs = [math]::Round($median, 3)
            }
        }
    }
} finally {
    $env:EXBO_DEMO_SESSION = $session
    $env:EXBO_BENCH_COUNT = $size
}
