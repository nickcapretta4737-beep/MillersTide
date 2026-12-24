[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Dll,
    [Parameter(Mandatory)][string]$Shader,
    [Parameter(Mandatory)][string]$About,
    [Parameter(Mandatory)][string]$BepCore
)

$ErrorActionPreference = 'Stop'
[xml]$xml = Get-Content -LiteralPath $About -Raw -Encoding UTF8
$mod = $xml.ModMetadata
if ($mod.ModID -cne 'local.millerstide.sphere.compute' -or $mod.Name -cne 'Compute Shaders' -or
    $mod.ModSide -cne 'Client' -or $mod.WorkshopHandle -cne '3859816054' -or $mod.Version -cnotmatch '^\d+\.\d+\.\d+$') {
    throw 'Invalid LaunchPad client mod metadata.'
}

# Inspect the compiled entry point without loading the game into PowerShell.
Add-Type -Path (Join-Path $BepCore 'Mono.Cecil.dll')
$resolver = [Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($BepCore)
$reader = [Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver = $resolver
$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($Dll, $reader)
try {
    $title = @($assembly.CustomAttributes | Where-Object { $_.AttributeType.FullName -ceq 'System.Reflection.AssemblyTitleAttribute' })
    if ($title.Count -ne 1 -or $title[0].ConstructorArguments[0].Value -cne $mod.Name -or
        $assembly.Name.Name -cne 'ComputeShaders' -or $assembly.Name.Version.ToString() -cne "$($mod.Version).0") {
        throw 'The lighting assembly identity must match the client release.'
    }
    $module = $assembly.MainModule
    if ($module.AssemblyReferences.Name -match '^(MillersTide|MillersSphereCompute)$') {
        throw 'The client must load without the world DLL and the old compute library.'
    }
    $plugins = @($module.Types | Where-Object { $_.BaseType.FullName -ceq 'BepInEx.BaseUnityPlugin' })
    if ($plugins.Count -ne 1 -or !$plugins[0].IsPublic -or $plugins[0].IsAbstract) {
        throw 'Expected one public BepInEx client plugin.'
    }
    $plugin = $plugins[0]
    $awake = @($plugin.Methods | Where-Object { $_.Name -ceq 'Awake' -and !$_.IsStatic -and !$_.HasParameters })
    $entry = @($plugin.CustomAttributes | Where-Object { $_.AttributeType.FullName -ceq 'BepInEx.BepInPlugin' })
    if ($awake.Count -ne 1 -or $entry.Count -ne 1 -or $entry[0].ConstructorArguments[0].Value -cne $mod.ModID -or
        $entry[0].ConstructorArguments[1].Value -cne $mod.Name -or $entry[0].ConstructorArguments[2].Value -cne $mod.Version) {
        throw 'Missing Awake callback or BepInPlugin metadata does not match About.xml.'
    }
    foreach ($attribute in $plugin.CustomAttributes) {
        if ($attribute.AttributeType.FullName -cne 'BepInEx.BepInDependency') { continue }
        $flags = $attribute.ConstructorArguments[1]
        if ($flags.Type.FullName -cne 'BepInEx.BepInDependency/DependencyFlags' -or $flags.Value -ne 2) {
            throw 'The lighting plugin may only declare soft dependencies.'
        }
    }
    foreach ($name in 'OrbitalLighting.cso','Water.cso','Sky.cso','Particles.cso','Orbit.cso','WorldColor.cso','Visibility.cso') {
        $resource = @($module.Resources | Where-Object { $_.Name -ceq $name })
        if ($resource.Count -ne 1 -or $resource[0] -isnot [Mono.Cecil.EmbeddedResource]) {
            throw "Missing embedded shader $name."
        }
        $compiled = Join-Path (Split-Path -Parent $Shader) $name
        $stream = $resource[0].GetResourceStream()
        try {
            if ((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash -cne (Get-FileHash -LiteralPath $compiled -Algorithm SHA256).Hash) {
                throw "The embedded shader differs from the compiled $name."
            }
        } finally { $stream.Dispose() }
    }
} finally {
    $assembly.Dispose()
    $resolver.Dispose()
}
Write-Host "Verified $($mod.Name) $($mod.Version) client entry point, dependencies and seven embedded shaders."
