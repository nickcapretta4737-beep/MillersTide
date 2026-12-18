#requires -Version 7.0
[CmdletBinding()]
param([string]$GamePath='C:\Program Files (x86)\Steam\steamapps\common\Stationeers')
$ErrorActionPreference='Stop'
$project=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$root=Join-Path $project 'obj\NativeLunar'
$plugins=Join-Path $root 'BepInEx\plugins'
$data=Join-Path $root 'rocketstation_Data'
$managed=Join-Path $GamePath 'rocketstation_Data'
if(!(Test-Path -LiteralPath $root)){
    foreach($dir in @($plugins,$data,(Join-Path $root 'Terrain'))){
        [void][IO.Directory]::CreateDirectory($dir)
    }
    foreach($item in 'rocketstation.exe','UnityPlayer.dll','MonoBleedingEdge','winhttp.dll','doorstop_config.ini','UnityCrashHandler64.exe'){
        Copy-Item -LiteralPath (Join-Path $GamePath $item) -Destination $root -Recurse
    }
    Copy-Item -LiteralPath (Join-Path $GamePath 'BepInEx\core') -Destination (Join-Path $root 'BepInEx') -Recurse
    foreach($name in 'Managed','Plugins','Resources','boot.config','ScriptingAssemblies.json','RuntimeInitializeOnLoads.json'){
        Copy-Item -LiteralPath (Join-Path $managed $name) -Destination $data -Recurse
    }
    Get-ChildItem -LiteralPath $managed -File | Where-Object Name -Match '^(globalgamemanagers|level0|sharedassets0)' |
        Copy-Item -Destination $data
    [IO.File]::WriteAllLines((Join-Path $data 'app.info'),[string[]]@('LunarTestOffline','TileCheck'))
    Copy-Item -LiteralPath (Join-Path $GamePath 'BepInEx\plugins\StationeersLaunchPad\LaunchPadBooster.dll') -Destination $root
    [IO.File]::WriteAllText((Join-Path $root 'isolated-lunar-test.txt'),'Headless terrain verification only')
}
if(!(Test-Path -LiteralPath (Join-Path $root 'isolated-lunar-test.txt'))){throw 'Check the isolated copy'}
Copy-Item -LiteralPath (Join-Path $project 'Mod\MillersTide.dll') -Destination $root -Force
foreach($slot in 18,19,22,23,26,30,50,51){
    Copy-Item -LiteralPath (Join-Path $project "Mod\GameData\Worlds\MillerTide\Terrain\Terrain$slot.dat") -Destination (Join-Path $root 'Terrain') -Force
}
$sdk = & dotnet --list-sdks | Select-Object -Last 1
if ($sdk -notmatch '^([^ ]+) \[(.+)\]$') { throw 'SDK unavailable' }
$compiler = Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
$response=Join-Path $root 'probe.rsp'
$lines=@(Get-Content -LiteralPath (Join-Path $project 'obj\compile.rsp') | Where-Object { $_.StartsWith('/') -and !$_.StartsWith('/out:') })
$lines+='/out:"'+(Join-Path $plugins 'MoonTileCheck.dll')+'"'
$lines+='"'+(Join-Path $PSScriptRoot 'Probe.cs')+'"'
$lines | Set-Content -LiteralPath $response -Encoding utf8
& dotnet $compiler "@$response"
if($LASTEXITCODE){throw 'Native lunar probe failed to compile'}
$comms = Join-Path $project 'verification\LunarCommunicationsNative\Probe.cs'
$lines[-2]='/out:"'+(Join-Path $plugins 'LunarLinkCheck.dll')+'"'
$lines[-1]='"'+$comms+'"'
$response = Join-Path $root 'comms.rsp'
$lines | Set-Content -LiteralPath $response -Encoding utf8
& dotnet $compiler "@$response"
if($LASTEXITCODE){throw 'Native communication probe failed to compile'}
[IO.File]::WriteAllText((Join-Path $root 'isolated-comms-test.txt'),'Headless communication verification only')
Write-Output $root
