#requires -Version 7.0
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$project=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$root=Join-Path $project 'obj\NativeLunar'
if (!(Test-Path -LiteralPath (Join-Path $root 'isolated-lunar-test.txt')) -or
    !(Test-Path -LiteralPath (Join-Path $root 'isolated-comms-test.txt')) -or
    (Get-Content -LiteralPath (Join-Path $root 'rocketstation_Data\app.info'))[0] -ne 'LunarTestOffline') {
    throw 'Run Prepare.ps1 to create the isolated client first.'
}
if ((Get-FileHash -LiteralPath "$project\Mod\MillersTide.dll").Hash -ne
    (Get-FileHash -LiteralPath "$root\MillersTide.dll").Hash) { throw 'The isolated build is out of date.' }
foreach ($probe in 'tile','comms') {
    $started = Get-Date
    $proc=Start-Process -FilePath (Join-Path $root 'rocketstation.exe') -WorkingDirectory $root -WindowStyle Hidden -ArgumentList "-batchmode -nographics -tide-$probe-check -logFile $probe.log" -PassThru
    if (!$proc.WaitForExit(65000)) { throw "Offline $probe check did not finish" }
    $result=Get-Item -LiteralPath (Join-Path $root 'result.txt')
    if ($result.LastWriteTime -lt $started) { throw "No new $probe result" }
    Copy-Item -LiteralPath $result.FullName -Destination (Join-Path $root "$probe-result.txt") -Force
    Get-Content -LiteralPath $result.FullName
    if ($proc.ExitCode -ne 0 -or (Get-Content -LiteralPath $result.FullName -Tail 1) -notmatch '^PASS (non-Miller control and )?complete$') {
        throw "Native $probe check failed"
    }
}
