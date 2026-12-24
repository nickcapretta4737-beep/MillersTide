[CmdletBinding()]
param(
    [string]$GamePath = (Join-Path ${env:ProgramFiles(x86)} 'Steam\steamapps\common\Stationeers'),
    [switch]$HardwareCheck
)

$ErrorActionPreference = 'Stop'
$GamePath = (Resolve-Path -LiteralPath $GamePath).Path
$managed = Join-Path $GamePath 'rocketstation_Data\Managed'
if (!(Test-Path -LiteralPath (Join-Path $managed 'UnityEngine.CoreModule.dll'))) {
    throw 'Supply the Stationeers client installation directory with -GamePath.'
}
$bep = Join-Path $GamePath 'BepInEx\core'
foreach ($name in 'BepInEx.dll', '0Harmony.dll', 'Mono.Cecil.dll') {
    if (!(Test-Path -LiteralPath (Join-Path $bep $name) -PathType Leaf)) {
        throw "Missing BepInEx runtime file $name."
    }
}
$sdk = & dotnet --list-sdks | Select-Object -Last 1
if ($sdk -notmatch '^([^ ]+) \[(.+)\]$') { throw 'The .NET 10 SDK is required.' }
$compiler = Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
$obj = Join-Path $PSScriptRoot 'obj'
New-Item -ItemType Directory -Force -Path $obj | Out-Null

# Compare the actual CPU tint code without loading the game or invoking Unity graphics.
$planet = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\runtime\TideOrbitalPlanet.cs') -Raw
$method = [regex]::Match($planet, '(?ms)^    internal static Color32 LightTexel\(.*?^    \}')
if (!$method.Success) { throw 'The reference lighting function could not be located.' }
@('using UnityEngine;', 'internal static class Reference {', $method.Value, '}') |
    Set-Content -LiteralPath (Join-Path $obj 'Reference.g.cs') -Encoding utf8
$checks = Join-Path $PSScriptRoot 'checks'
& dotnet build (Join-Path $checks 'ComputeChecks.csproj') -c Release "-p:Managed=$managed" --nologo
if ($LASTEXITCODE -ne 0) { throw 'The offline checks failed to build.' }
$tool = Join-Path $checks 'bin\Release\net10.0\ComputeChecks.dll'
$kernels = 'OrbitalLighting','Orbit','Water','Sky','Particles','WorldColor','Visibility'
foreach ($kernel in $kernels) {
    & dotnet $tool compile (Join-Path $PSScriptRoot "$kernel.hlsl") (Join-Path $obj "$kernel.cso")
    if ($LASTEXITCODE -ne 0) { throw "HLSL compilation failed for $kernel." }
}
$cso = Join-Path $obj 'OrbitalLighting.cso'

$dll = Join-Path $obj 'ComputeShaders.dll'
$shared = Join-Path (Split-Path $PSScriptRoot -Parent) 'shared\SphereLightingLink.cs'
$response = Join-Path $obj 'compile.rsp'
@(
    '/nologo', '/target:library', '/nostdlib+', '/langversion:latest', '/optimize+', '/deterministic+', '/warnaserror+'
    ('/pathmap:"' + (Split-Path $PSScriptRoot -Parent) + '=/ComputeShaders"')
    ('/out:"' + $dll + '"')
    foreach ($kernel in $kernels) {
        '/resource:"' + (Join-Path $obj "$kernel.cso") + '",' + $kernel + '.cso'
    }
    foreach ($name in 'BepInEx.dll', '0Harmony.dll') {
        '/reference:"' + (Join-Path $bep $name) + '"'
    }
    Get-ChildItem -LiteralPath $managed -Filter '*.dll' -File | Sort-Object Name |
        ForEach-Object { '/reference:"' + $_.FullName + '"' }
    Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | Sort-Object Name |
        ForEach-Object { '"' + $_.FullName + '"' }
    '"' + $shared + '"'
    '"' + (Join-Path (Split-Path $PSScriptRoot -Parent) 'shared\ClientHotkeys.cs') + '"'
) | Set-Content -LiteralPath $response -Encoding utf8
& dotnet $compiler "@$response"
if ($LASTEXITCODE -ne 0) { throw 'The client DLL failed to build.' }
$mod = Join-Path $PSScriptRoot 'Mod'
& (Join-Path $checks 'Test-Plugin.ps1') -Dll $dll -Shader $cso -About (Join-Path $mod 'About\About.xml') -BepCore $bep
& dotnet $tool warp $dll
if ($LASTEXITCODE -ne 0) { throw 'The WARP checks failed.' }
if ($HardwareCheck) {
    & dotnet $tool hardware $dll
    if ($LASTEXITCODE -ne 0) { throw 'The hardware checks failed.' }
}
$staged = Join-Path $mod 'ComputeShaders.dll'
Copy-Item -LiteralPath $dll -Destination $staged -Force
Get-FileHash -LiteralPath $staged -Algorithm SHA256
