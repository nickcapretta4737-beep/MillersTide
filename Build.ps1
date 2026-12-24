[CmdletBinding()]
param(
    [string]$GamePath = (Join-Path ${env:ProgramFiles(x86)} 'Steam\steamapps\common\Stationeers')
)

$ErrorActionPreference = 'Stop'
$sdk = & dotnet --list-sdks | Select-Object -Last 1
if ($sdk -notmatch '^([^ ]+) \[(.+)\]$') {
    throw 'A .NET SDK is required to build the Stationeers mod.'
}
$compiler = Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
$managed = @('rocketstation_Data', 'rocketstation_DedicatedServer_Data') | ForEach-Object {
    Join-Path $GamePath "$_\Managed"
} | Where-Object {
    Test-Path -LiteralPath (Join-Path $_ 'Assembly-CSharp.dll') -PathType Leaf
} | Select-Object -First 1
if (!$managed) {
    throw 'The Stationeers managed assemblies could not be found. Pass the installation directory with -GamePath.'
}

$obj = Join-Path $PSScriptRoot 'obj'
$package = Join-Path $PSScriptRoot 'Mod'
$assembly = Join-Path $package 'MillersTide.dll'
New-Item -ItemType Directory -Force -Path $obj, $package | Out-Null
$references = @(Get-ChildItem -LiteralPath $managed -Filter '*.dll' -File | Sort-Object Name)
$lines = @(
    '/nologo', '/target:library', '/nostdlib+', '/langversion:latest', '/optimize+', '/deterministic+',
    ('/pathmap:"' + $PSScriptRoot + '=/MillersTide"'),
    ('/out:"' + $assembly + '"')
)
foreach ($name in @('BepInEx.dll', '0Harmony.dll')) {
    $library = Join-Path $GamePath "BepInEx\core\$name"
    if (!(Test-Path -LiteralPath $library -PathType Leaf)) { throw "Missing mod runtime reference: $name" }
    $lines += '/reference:"' + $library + '"'
}
$booster = Join-Path $GamePath 'BepInEx\plugins\StationeersLaunchPad\LaunchPadBooster.dll'
if (!(Test-Path -LiteralPath $booster -PathType Leaf)) {
    throw 'Missing StationeersLaunchPad networking reference: LaunchPadBooster.dll'
}
$lines += '/reference:"' + $booster + '"'
$lines += $references | ForEach-Object { '/reference:"' + $_.FullName + '"' }
$lines += Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'runtime') -Filter '*.cs' -File |
    Sort-Object Name | ForEach-Object { '"' + $_.FullName + '"' }
$lines += '"' + (Join-Path $PSScriptRoot 'shared\ClientHotkeys.cs') + '"'
$responseFile = Join-Path $obj 'compile.rsp'
$lines | Set-Content -LiteralPath $responseFile -Encoding UTF8
& dotnet $compiler "@$responseFile"
if ($LASTEXITCODE -ne 0) { throw 'Miller''s Tide failed to compile.' }

Get-FileHash -LiteralPath $assembly -Algorithm SHA256
