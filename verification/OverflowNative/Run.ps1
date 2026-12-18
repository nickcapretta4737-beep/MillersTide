#requires -Version 7.0
[CmdletBinding()]
param([string]$GamePath='C:\Program Files (x86)\Steam\steamapps\common\Stationeers', [switch]$PrepareOnly)
$ErrorActionPreference='Stop'
$project=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$root=Join-Path $project 'obj\OverflowNative'
$plugins=Join-Path $root 'BepInEx\plugins'
$data=Join-Path $root 'rocketstation_Data'
$marker=Join-Path $root 'isolated-overflow-test.txt'
if (!(Test-Path -LiteralPath $root)) {
    foreach ($dir in $plugins,$data) { [void][IO.Directory]::CreateDirectory($dir) }
    foreach ($name in 'rocketstation.exe','UnityPlayer.dll','MonoBleedingEdge','winhttp.dll','doorstop_config.ini','UnityCrashHandler64.exe') {
        Copy-Item -LiteralPath (Join-Path $GamePath $name) -Destination $root -Recurse
    }
    Copy-Item -LiteralPath (Join-Path $GamePath 'BepInEx\core') -Destination (Join-Path $root 'BepInEx') -Recurse
    $original=Join-Path $GamePath 'rocketstation_Data'
    foreach ($name in 'Managed','Plugins','Resources','boot.config','ScriptingAssemblies.json','RuntimeInitializeOnLoads.json') {
        Copy-Item -LiteralPath (Join-Path $original $name) -Destination $data -Recurse
    }
    Get-ChildItem -LiteralPath $original -File | Where-Object Name -Match '^(globalgamemanagers|level0|sharedassets0|resources\.)' |
        Copy-Item -Destination $data
    Copy-Item -LiteralPath (Join-Path $GamePath 'BepInEx\plugins\StationeersLaunchPad\LaunchPadBooster.dll') -Destination $root
    [IO.File]::WriteAllLines((Join-Path $data 'app.info'),[string[]]@('OverflowTestOffline','KitCheck'))
    [IO.File]::WriteAllText($marker,'Offline kit test. No world or Steam profile.')
}
if (!(Test-Path -LiteralPath $marker) -or (Get-Content -LiteralPath "$data\app.info")[0] -ne 'OverflowTestOffline' -or
    (Get-FileHash -LiteralPath "$data\Managed\Assembly-CSharp.dll").Hash -ne
    (Get-FileHash -LiteralPath "$GamePath\rocketstation_Data\Managed\Assembly-CSharp.dll").Hash) {
    throw 'Check the isolated game copy and assembly version.'
}
$sdk = & dotnet --list-sdks | Select-Object -Last 1
if ($sdk -notmatch '^([^ ]+) \[(.+)\]$') { throw 'SDK unavailable' }
$compiler = Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
$response=Join-Path $root 'probe.rsp'
$lines=@(Get-Content -LiteralPath (Join-Path $project 'obj\compile.rsp') | Where-Object { $_.StartsWith('/') -and !$_.StartsWith('/out:') })
$lines+='/out:"'+(Join-Path $plugins 'OverflowCheck.dll')+'"'
$lines+='"'+(Join-Path $PSScriptRoot 'Probe.cs')+'"'
$lines | Set-Content -LiteralPath $response -Encoding utf8
& dotnet $compiler "@$response"
if ($LASTEXITCODE) { throw 'Overflow probe compilation failed' }
Copy-Item -LiteralPath (Join-Path $project 'Mod\MillersTide.dll') -Destination $root -Force
if ($PrepareOnly) {return}
$start=[DateTime]::UtcNow
$proc=Start-Process -FilePath (Join-Path $root 'rocketstation.exe') -WorkingDirectory $root -WindowStyle Hidden -PassThru -ArgumentList '-batchmode -nographics -tide-overflow-check -logFile overflow-check.log'
if (!$proc.WaitForExit(60000)) { $proc.Kill(); throw 'Isolated kit probe timed out' }
$result=Get-Item -LiteralPath (Join-Path $root 'result.txt')
if ($result.LastWriteTimeUtc -lt $start) { throw 'Missing new kit probe output' }
Get-Content -LiteralPath $result.FullName
if ($proc.ExitCode -ne 0 -or (Get-Content -LiteralPath $result.FullName -Tail 1) -ne 'PASS complete') {
    throw 'Native overflow check failed'
}
