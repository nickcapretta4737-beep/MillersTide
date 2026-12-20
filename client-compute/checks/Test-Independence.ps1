[CmdletBinding()]
param(
    [string]$GamePath = (Join-Path ${env:ProgramFiles(x86)} 'Steam\steamapps\common\Stationeers'),
    [string[]]$AdditionalMapPath = @()
)
$ErrorActionPreference = 'Stop'
$maps = @((Split-Path -Parent (Split-Path -Parent $PSScriptRoot))) + @(
    foreach ($path in $AdditionalMapPath) { (Resolve-Path -LiteralPath $path).Path }
)
Add-Type -Path (Join-Path $GamePath 'BepInEx\core\Mono.Cecil.dll')
foreach ($map in $maps) {
    $mod = Join-Path $map 'Mod'
    [xml]$meta = Get-Content -LiteralPath (Join-Path $mod 'About\About.xml') -Raw -Encoding UTF8
    if ($meta.ModMetadata.ModSide -cne 'Both' -or $meta.SelectNodes('//*[contains(local-name(),"Depend")]').Count) {
        throw "Unexpected loader dependencies in $map."
    }
    $dlls = @(Get-ChildItem -Path $mod -File -Recurse -Filter '*.dll')
    if ($dlls.Count -ne 1 -or $dlls[0].Name -cne 'MillersTide.dll') { throw "Unexpected DLL in $map." }
    $assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($dlls[0].FullName)
    try {
        $module = $assembly.MainModule
        $plugin = $module.GetType('MillersTide.TidePlugin')
        if (!$plugin -or !$module.GetType('MillersTide.TideGpu')) { throw "Map adapter missing from $map." }
        if ($module.AssemblyReferences.Name -match 'ComputeShader|SphereCompute' -or
            $module.GetTypeReferences().Namespace -match '^ComputeShaders' -or
            $module.Resources.Name -match '\.cso$|ComputeShaders' -or
            $plugin.CustomAttributes.AttributeType.FullName -contains 'BepInEx.BepInDependency') {
            throw "The optional graphics extension is a load requirement in $map."
        }
        foreach ($type in $module.GetTypes()) {
            foreach ($method in $type.Methods) {
                if ($method.HasPInvokeInfo -and $method.PInvokeInfo.Module.Name -match 'd3d11|d3dcompiler|ComputeShaders') {
                    throw "Native compute dependency in $($method.FullName)."
                }
            }
        }
        Write-Host "$map $($meta.ModMetadata.Version) has one independent DLL, no loader dependency, no shader assembly reference and no native D3D imports."
    } finally { $assembly.Dispose() }
}
