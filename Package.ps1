[CmdletBinding()]
param([string]$GamePath, [switch]$Workshop)

$ErrorActionPreference = 'Stop'
$build = Join-Path $PSScriptRoot 'Build.ps1'
if ($GamePath) { & $build -GamePath $GamePath | Out-Null } else { & $build | Out-Null }

$mod = Join-Path $PSScriptRoot 'Mod'
$worldId = 'MillerTide'
[xml]$about = Get-Content -LiteralPath (Join-Path $mod 'About\About.xml') -Raw
[xml]$worldData = Get-Content -LiteralPath (Join-Path $mod "GameData\Worlds\$worldId\$worldId.xml") -Raw
[xml]$mineables = Get-Content -LiteralPath (Join-Path $mod 'GameData\MillerTideMineables.xml') -Raw

$world = $worldData.SelectSingleNode("/GameData/WorldSettings/World[@Id='$worldId']")
if (!$world -or $worldData.SelectNodes('/GameData/WorldSettings/World').Count -ne 1 -or
    !$world.SelectSingleNode('StartLocation[@Id="MillerTideMoon"]')) {
    throw 'Expected one Miller Tide world with a Moon start.'
}
[xml]$lunar = Get-Content -LiteralPath (Join-Path $mod 'GameData/MillerTideLunar.xml') -Raw
if (!$lunar.SelectSingleNode('/GameData/DeepMinables[@Id="MillerTideLunarRegolith"]') -or
    !$lunar.SelectSingleNode('/GameData/ElectronicsPrinterRecipes/RecipeData[PrefabName="ItemMillerTideLunarDefenseKit"]')) {
    throw 'Missing lunar mining or defense kit definitions.'
}

$defined = @{}
foreach ($entry in $mineables.SelectNodes('/GameData/*[@Id]')) {
    $id = $entry.GetAttribute('Id')
    if (!$id.StartsWith($worldId, [StringComparison]::Ordinal) -or $defined.ContainsKey($id)) {
        throw "Duplicate or unscoped mineable definition: $id"
    }
    if ($entry.Name -eq 'OreVein' -and $entry.GetAttribute('Type') -in '', 'None', 'Stone') {
        throw "Vein $id needs an ore renderer even when kept only for older saves."
    }
    $defined[$id] = $entry.Name
}
$references = @($world.SelectNodes('Minables | DeepMinables')) + @($mineables.SelectNodes('/GameData/Minables/OreVein'))
foreach ($reference in $references) {
    $id = $reference.GetAttribute('Id')
    if ($defined[$id] -ne $reference.Name) { throw "Missing local mineable definition: $id" }
}
if ($world.SelectNodes('Minables').Count -lt 2 -or $world.SelectNodes('DeepMinables').Count -lt 1) {
    throw 'The world is missing custom surface, subsurface or deep-mining distributions.'
}

foreach ($node in $world.SelectNodes('.//*[@Path]')) {
    $asset = $node.GetAttribute('Path')
    if (!$asset.StartsWith("GameData/Worlds/$worldId/", [StringComparison]::Ordinal) -or
        !(Test-Path -LiteralPath (Join-Path $mod $asset))) {
        throw "Missing or unscoped world asset: $asset"
    }
}
$terrain = Join-Path $mod ($world.TerrainSettings.GetAttribute('Path'))
$surfaceTileIds = 0, 1, 4, 5, 8, 9, 12, 13, 32, 33, 36, 37, 40, 41, 44, 45
$lunarTileIds = 18, 19, 22, 23, 26, 30, 50, 51
$tileIds = @($surfaceTileIds) + @($surfaceTileIds | ForEach-Object { $_ + 2 }) + $lunarTileIds
$tileNames = $tileIds | ForEach-Object { "Terrain$_.dat" }
$tiles = Get-ChildItem -LiteralPath $terrain -Filter 'Terrain*.dat' -File
if ((Compare-Object -ReferenceObject $tileNames -DifferenceObject @($tiles.Name)) -or ($tiles | Where-Object Length -lt 32)) {
    throw 'Expected 16 surface, 16 asteroid and 8 lunar tiles.'
}

$version = [string]$about.ModMetadata.Version
# Menu art is supplied separately from the code. Catch a stale low-resolution
# copy when assembling a release from a previous Workshop download.
$coast = Join-Path $mod 'GameData/Worlds/MillerTide/Textures/TidalNight.png'
$header = [IO.File]::OpenRead($coast)
try {
    $ihdr = [byte[]]::new(24)
    $header.ReadExactly($ihdr, 0, $ihdr.Length)
    if ([Text.Encoding]::ASCII.GetString($ihdr, 1, 3) -cne 'PNG' -or
        [Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt32($ihdr,16)) -ne 3840 -or
        [Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt32($ihdr,20)) -ne 2160) {
        throw 'The menu needs the 3840 x 2160 edition of TidalNight.png.'
    }
} finally { $header.Dispose() }
$plugin = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'runtime/TidePlugin.cs') -Raw
$dll = @(Get-ChildItem -LiteralPath $mod -Recurse -File -Filter '*.dll')
if ($dll.Count -ne 1 -or $dll[0].FullName -cne (Join-Path $mod 'MillersTide.dll') -or
    [Reflection.AssemblyName]::GetAssemblyName($dll[0].FullName).Name -cne 'MillersTide') {
    throw 'The Workshop build must contain only the main MillersTide.dll.'
}
if ($version -notmatch '^\d+\.\d+\.\d+$' -or $about.ModMetadata.ModID -cne 'local.millerstide' -or
    $about.ModMetadata.Name -cne "Miller's Tide" -or $about.ModMetadata.ModSide -cne 'Both' -or
    $about.ModMetadata.WorkshopHandle -cne '3853645585' -or
    !$plugin.Contains('const string ModId = "local.millerstide";') -or
    !$plugin.Contains('const string Version = "' + $version + '";')) {
    throw 'The mod metadata contains an invalid version or mod identity.'
}

$previewFiles = @{}
if ($Workshop) {
    $art = Join-Path $PSScriptRoot 'Workshop'
    $description = $about.SelectSingleNode('/ModMetadata/Description').InnerText
    $opening = "I don't ask for donations, and I don't want them. If you enjoy Miller's Tide, please give it a thumbs-up on Steam. It means a lot to me and helps other players find the mod."
    if (!$description.StartsWith($opening + "`n`n", [StringComparison]::Ordinal)) {
        throw "Keep the thumbs-up request as the first paragraph of the Workshop description."
    }
    $changeNotes = $about.SelectSingleNode('/ModMetadata/ChangeLog').InnerText
    foreach ($url in @("https://steamcommunity.com/sharedfiles/filedetails/discussions/3853645585/", "https://github.com/nickcapretta4737-beep/MillersTide")) {
        if (!$description.Contains("[url=$url]")) {
            throw "Missing Workshop link for $url"
        }
    }
    $descriptionBytes = [Text.Encoding]::UTF8.GetByteCount($description)
    $changeNotesBytes = [Text.Encoding]::UTF8.GetByteCount($changeNotes)
    if (!$description.Trim() -or $description.Length -ge 8000 -or $descriptionBytes -ge 8000) {
        throw 'The Workshop description must be shorter than 8,000 characters and UTF-8 bytes.'
    }
    if ($changeNotes.Length -ge 8000 -or $changeNotesBytes -ge 8000) {
        throw 'Keep the Workshop change notes under 8,000 characters and UTF-8 bytes. Move older entries to CHANGELOG.md.'
    }
    if ((Get-Item -LiteralPath (Join-Path $PSScriptRoot 'CHANGELOG.md')).Length -ge 8000) {
        throw 'Move older CHANGELOG.md entries to Workshop/ReleaseHistory.md before packaging.'
    }
    if ($changeNotes -notmatch '(?s)\[list\].*\[\*\].*\[/list\]') {
        throw 'The Workshop change notes must contain Steam list bullets.'
    }
    foreach ($image in 'Preview.png', 'thumb.png') {
        $file = Get-Item -LiteralPath (Join-Path $art $image)
        if ($file.Length -le 8 -or ($image -eq 'thumb.png' -and $file.Length -ge 1000000)) {
            throw "Invalid Workshop preview size for $image."
        }
        $previewFiles.Add("About/$image", $file.FullName)
    }
}

$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force -Path $dist | Out-Null
$suffix = if ($Workshop) { '-Workshop' } else { '' }
$zipPath = Join-Path $dist "MillersTide-$version$suffix.zip"
$temporary = Join-Path $dist ('.MillersTide-' + [Guid]::NewGuid().ToString('N') + '.zip')

Add-Type -AssemblyName System.IO.Compression.FileSystem
try {
    $archive = [IO.Compression.ZipFile]::Open($temporary, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in Get-ChildItem -LiteralPath $mod -File -Recurse | Sort-Object FullName) {
            $relative = [IO.Path]::GetRelativePath($mod, $file.FullName).Replace('\', '/')
            $inputFile = if ($previewFiles.ContainsKey($relative)) { $previewFiles[$relative] } else { $file.FullName }
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $inputFile, "MillerTide/$relative",
                [IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
        if ($Workshop) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $PSScriptRoot 'MOON.md'),
                'MillerTide/MOON.md', [IO.Compression.CompressionLevel]::Optimal) | Out-Null
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $PSScriptRoot 'CHANGELOG.md'),
                'MillerTide/CHANGELOG.md', [IO.Compression.CompressionLevel]::Optimal) | Out-Null
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $PSScriptRoot 'tools/TurbineShelter.ic10'),
                'MillerTide/Examples/TurbineShelter.ic10', [IO.Compression.CompressionLevel]::Optimal) | Out-Null
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $PSScriptRoot 'tools/WeatherDoorControl.ic10'),
                'MillerTide/Examples/WeatherDoorControl.ic10', [IO.Compression.CompressionLevel]::Optimal) | Out-Null
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $PSScriptRoot 'tools/WeatherFilters.ic10'),
                'MillerTide/Examples/WeatherFilters.ic10', [IO.Compression.CompressionLevel]::Optimal) | Out-Null
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $PSScriptRoot 'tools/WeatherStation.ic10'),
                'MillerTide/Examples/WeatherStation.ic10', [IO.Compression.CompressionLevel]::Optimal) | Out-Null
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $PSScriptRoot 'tools/WaveDoors.ic10'),
                'MillerTide/Examples/WaveDoors.ic10', [IO.Compression.CompressionLevel]::Optimal) | Out-Null
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $PSScriptRoot 'tools/TidalHangarDoors.ic10'),
                'MillerTide/Examples/TidalHangarDoors.ic10', [IO.Compression.CompressionLevel]::Optimal) | Out-Null
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $PSScriptRoot 'tools/WaveAndGaleDoors.ic10'),
                'MillerTide/Examples/WaveAndGaleDoors.ic10', [IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    }
    finally { $archive.Dispose() }

    $archive = [IO.Compression.ZipFile]::OpenRead($temporary)
    try {
        $required = @('About/About.xml', 'MillersTide.dll', 'GameData/MillerTideMineables.xml',
            'GameData/MillerTideAsteroidMineables.xml', 'GameData/MillerTideOrbitalDeep.xml',
            'GameData/MillerTideOrbitalStation.xml', 'GameData/MillerTideWeather.xml',
            'GameData/MillerTideLightningRod.xml', 'GameData/MillerTideTidalTurbine.xml',
            'GameData/Worlds/MillerTide/Textures/OrbitalOcean.png', 'GameData/Worlds/MillerTide/Textures/Gargantua.png',
            'GameData/Worlds/MillerTide/Textures/OrbitMann.png', 'GameData/Worlds/MillerTide/Textures/OrbitEdmunds.png',
            'GameData/Worlds/MillerTide/Textures/OrbitSaturn.png', 'GameData/Worlds/MillerTide/Textures/OrbitWormhole.png',
            'GameData/Worlds/MillerTide/Textures/SkyClouds.png', 'GameData/Worlds/MillerTide/Textures/SkyCirrus.png',
            'GameData/Worlds/MillerTide/Textures/MidnightSky.png', 'GameData/Worlds/MillerTide/Textures/TideMoon.png',
            'GameData/Worlds/MillerTide/Textures/TidalNight.png',
            'GameData/Worlds/MillerTide/Audio/ThunderCrack.ogg', 'GameData/Worlds/MillerTide/Audio/ThunderDouble.ogg',
            'GameData/Worlds/MillerTide/Audio/ThunderRoll.ogg', 'GameData/Worlds/MillerTide/Audio/ThunderRumble.ogg',
            'GameData/Worlds/MillerTide/Audio/WaveStructureImpact.ogg',
            'GameData/Worlds/MillerTide/Audio/CoastalSurf.ogg', 'GameData/Worlds/MillerTide/Audio/TidalApproach.ogg',
            'GameData/Worlds/MillerTide/Audio/MenuShore.ogg',
            'GameData/Worlds/MillerTide/Audio/CREDITS.txt')
        $required += @('GameData/MillerTideLunar.xml', 'GameData/Language/English.xml',
            'GameData/MillerTideStart.xml', 'GameData/MillerTideCelestials.xml',
            'GameData/Worlds/MillerTide/MillerTide.xml', 'GameData/Worlds/MillerTide/Textures/LunarGlobe.png')
        $required += 'Defense.mesh','Albedo.jpg','Metallic.png','Normal.png','Icon.png' |
            ForEach-Object { "GameData/Worlds/MillerTide/Turret/$_" }
        if ($Workshop) {
            $required += @('About/Preview.png', 'About/thumb.png', 'CHANGELOG.md', 'MOON.md', 'Examples/TurbineShelter.ic10',
                'Examples/WeatherDoorControl.ic10', 'Examples/WeatherFilters.ic10', 'Examples/WeatherStation.ic10',
                'Examples/WaveDoors.ic10', 'Examples/TidalHangarDoors.ic10', 'Examples/WaveAndGaleDoors.ic10')
        }
        $required += $tileNames | ForEach-Object { "GameData/Worlds/MillerTide/Terrain/$_" }
        foreach ($entry in $required) {
            $file = $archive.GetEntry("MillerTide/$entry")
            if (!$file -or $file.Length -eq 0) { throw "Missing zip entry: $entry" }
        }
    }
    finally { $archive.Dispose() }

    [IO.File]::Move($temporary, $zipPath, $true)
}
finally {
    if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary }
}

$packageFile = Get-Item -LiteralPath $zipPath
$result = [ordered]@{
    FullName = $packageFile.FullName
    Length = $packageFile.Length
    SHA256 = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
}
if ($Workshop) {
    $handoff = Join-Path $dist "Workshop-$version"
    $payload = Join-Path $handoff 'MillerTide'
    if (Test-Path -LiteralPath $payload) {
        $existing = @(Get-ChildItem -LiteralPath $payload -Recurse -File -Force | ForEach-Object {
            [IO.Path]::GetRelativePath($handoff, $_.FullName).Replace('\','/')
        })
        $archive = [IO.Compression.ZipFile]::OpenRead($zipPath)
        try {
            if ($existing | Where-Object { !$archive.GetEntry($_) }) {
                throw 'The Workshop payload has extra files. Move it aside before repackaging.'
            }
        }
        finally { $archive.Dispose() }
    }
    [IO.Compression.ZipFile]::ExtractToDirectory($zipPath, $handoff, $true)
    $archive = [IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        foreach ($entry in $archive.Entries) {
            $stream = $entry.Open()
            try { $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
            finally { $stream.Dispose() }
            if ((Get-FileHash -LiteralPath (Join-Path $handoff $entry.FullName)).Hash -ne $hash) {
                throw "Workshop file differs from ZIP entry $($entry.FullName)"
            }
        }
    }
    finally { $archive.Dispose() }
    Set-Content -LiteralPath (Join-Path $handoff 'WORKSHOP-DESCRIPTION.txt') -Value $description -Encoding utf8NoBOM -NoNewline
    Set-Content -LiteralPath (Join-Path $handoff 'WORKSHOP-CHANGE-NOTES.txt') -Value $changeNotes -Encoding utf8NoBOM -NoNewline
    Copy-Item -LiteralPath (Join-Path $art 'PUBLISHING.md') -Destination $handoff
    $result.WorkshopFolder = Join-Path $handoff 'MillerTide'
    $result.DescriptionCharacters = $description.Length
    $result.DescriptionBytes = $descriptionBytes
    $result.ChangeNotesCharacters = $changeNotes.Length
    $result.ChangeNotesBytes = $changeNotesBytes
}
[pscustomobject]$result
