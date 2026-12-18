#requires -Version 7.0
param([string]$GamePath='C:\Program Files (x86)\Steam\steamapps\common\Stationeers')
$ErrorActionPreference='Stop'
$project=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$source=Join-Path $project 'obj\Thermo032\source'
$root=Join-Path $project 'obj\NativeLunar'
if (!(Test-Path "$root\isolated-lunar-test.txt") -or (Get-Content "$root\rocketstation_Data\app.info")[0] -ne 'LunarTestOffline'){
    throw 'Prepare the isolated LunarNative game copy first.'
}
if (!(Test-Path "$source\.git")){throw 'Clone https://github.com/trainchoo/StructureThermodynamics.git into obj/Thermo032/source for this test only.'}
# Keep the isolated runner on the installed managed game build after a hotfix.
$installed = Join-Path $GamePath 'rocketstation_Data\Managed'
$offline = Join-Path $root 'rocketstation_Data\Managed'
foreach ($file in Get-ChildItem -LiteralPath $installed -Filter '*.dll' -File) {
    $target = Join-Path $offline $file.Name
    if (!(Test-Path -LiteralPath $target) -or (Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {
        Copy-Item -LiteralPath $file.FullName -Destination $target -Force
    }
}
$sdk = & dotnet --list-sdks | Select-Object -Last 1
if ($sdk -notmatch '^([^ ]+) \[(.+)\]$') { throw 'SDK unavailable' }
$compiler = Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
$base=@(Get-Content -LiteralPath "$project\obj\compile.rsp" | Where-Object { $_.StartsWith('/') -and !$_.StartsWith('/out:') })
foreach($name in 'StationeersMods.Interface.dll','StationeersMods.Shared.dll'){
    $base+='/reference:"'+(Join-Path $GamePath "BepInEx\plugins\StationeersLaunchPad\$name")+'"'
}
function Build-TestAssembly($dir,$path){
    $rsp=Join-Path $root 'thermal.rsp'
    $lines=$base+@('/out:"'+$path+'"')
    $lines+=Get-ChildItem -Path "$dir\*.cs" -File | ForEach-Object { '"'+$_.FullName+'"' }
    $lines | Set-Content -LiteralPath $rsp -Encoding utf8
    & dotnet $compiler "@$rsp"
    if($LASTEXITCODE){throw "Compiling $path failed"}
}
foreach ($rev in '7b53d28d447cbe4ba6a5397b427930b27dd9994a','83cdc93a244dd0cc88a1c9b282bc6226a63807bb'){
    $tag=$rev.Substring(0,7)
    $out=Join-Path $project "obj\Thermo032\$tag"
    [void][IO.Directory]::CreateDirectory($out)
    & git -C $source archive --format=zip "--output=$out\scripts.zip" $rev scripts
    if($LASTEXITCODE){throw "Missing STO source $rev"}
    [IO.Compression.ZipFile]::ExtractToDirectory("$out\scripts.zip",$out,$true)
    Build-TestAssembly "$out\scripts" "$root\Thermo-$tag.dll"
}
Copy-Item -LiteralPath "$project\Mod\MillersTide.dll" -Destination $root -Force
[void][IO.Directory]::CreateDirectory("$root\WindTerrain")
Get-ChildItem "$project\Mod\GameData\Worlds\MillerTide\Terrain\*.dat" | Copy-Item -Destination "$root\WindTerrain" -Force
if(Test-Path "$PSScriptRoot\Probe.cs"){Build-TestAssembly $PSScriptRoot "$root\BepInEx\plugins\ThermalCheck.dll"}
