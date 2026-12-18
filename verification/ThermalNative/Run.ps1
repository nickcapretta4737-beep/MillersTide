#requires -Version 7.0
param([switch]$Quick, [switch]$WithBaseline)
$ErrorActionPreference='Stop'
$project=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$root=Join-Path $project 'obj\NativeLunar'
if (!(Test-Path "$root\isolated-lunar-test.txt") -or (Get-Content "$root\rocketstation_Data\app.info")[0] -ne 'LunarTestOffline'){
    throw 'Run ThermalNative/Prepare.ps1 first.'
}
if((Get-FileHash "$project\Mod\MillersTide.dll").Hash -ne (Get-FileHash "$root\MillersTide.dll").Hash){throw 'The test build is stale.'}
$tags = @('7b53d28','83cdc93','standalone')
if ($WithBaseline) {
    Copy-Item -LiteralPath "$project\dist\Workshop-0.3.1\MillerTide\MillersTide.dll" -Destination "$root\Baseline031.dll" -Force
    $tags += 'baseline'
}
foreach($tag in $tags){
    $orders = if ($tag -in 'standalone','baseline') { 'miller' } else { 'thermal','miller' }
    foreach($order in $orders){
        $started=Get-Date
        $run="heat-$tag-$order"
        $proc=Start-Process -FilePath "$root\rocketstation.exe" -WorkingDirectory $root -WindowStyle Hidden -PassThru -ArgumentList "-batchmode -nographics -tide-thermal-check $tag $order -logFile $run.log"
        if(!$proc.WaitForExit(65000)){throw "Offline check did not finish for $run"}
        $result=Get-Item "$root\$run.txt"
        if($result.LastWriteTime -lt $started){throw "Missing new result for $run"}
        Get-Content -LiteralPath $result.FullName
        if($proc.ExitCode -ne 0 -or (Get-Content -LiteralPath $result.FullName -Tail 1) -ne 'PASS complete'){throw "Native check failed for $run"}
        if($Quick){return}
    }
}
