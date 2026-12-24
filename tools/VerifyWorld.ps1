#requires -Version 7.0
[CmdletBinding()]
param(
    [string]$StationeersPath = 'C:\Program Files (x86)\Steam\steamapps\common\Stationeers'
)

$ErrorActionPreference = 'Stop'
$managed = Join-Path $StationeersPath 'rocketstation_Data/Managed'
$mod = Join-Path $PSScriptRoot '../Mod'

# Use the installed game's own XML model without starting its Unity player.
Get-ChildItem -LiteralPath $managed -Filter '*.dll' | ForEach-Object {
    if ($_.Name -ne 'mscorlib.dll') {
        try {
            [void][System.Runtime.Loader.AssemblyLoadContext]::Default.LoadFromAssemblyPath($_.FullName)
        } catch [System.IO.FileLoadException] {
            # PowerShell already loaded a runtime-provided copy of this assembly.
        }
    }
}
$game = [AppDomain]::CurrentDomain.GetAssemblies().Where({ $_.GetName().Name -eq 'Assembly-CSharp' })[0]
$xmlEvents = [System.Xml.Serialization.XmlDeserializationEvents]::new()
$unrecognized = [System.Collections.Generic.List[string]]::new()
$xmlEvents.OnUnknownElement = [System.Xml.Serialization.XmlElementEventHandler]{
    param($sender, $eventArgs)
    $unrecognized.Add("element $($eventArgs.Element.Name) at line $($eventArgs.LineNumber)")
}
$xmlEvents.OnUnknownAttribute = [System.Xml.Serialization.XmlAttributeEventHandler]{
    param($sender, $eventArgs)
    $unrecognized.Add("attribute $($eventArgs.Attr.Name) at line $($eventArgs.LineNumber)")
}

function ConvertFrom-GameXml([string]$Type, [System.Xml.XmlElement[]]$Nodes) {
    if ($Nodes.Count -eq 0) { throw "No $Type XML records found." }
    $name = [System.Xml.Serialization.XmlRootAttribute]::new($Nodes[0].LocalName)
    $serializer = [System.Xml.Serialization.XmlSerializer]::new($game.GetType($Type, $true), $name)
    foreach ($node in $Nodes) {
        $reader = [System.Xml.XmlNodeReader]::new($node)
        $unrecognized.Clear()
        try {
            $value = $serializer.Deserialize($reader, $xmlEvents)
        } catch {
            throw "$Type $($node.GetAttribute('Id')) could not be parsed. $($_.Exception.GetBaseException().Message)"
        } finally {
            $reader.Dispose()
        }
        if ($unrecognized.Count -gt 0) {
            throw "$Type $($node.GetAttribute('Id')) has unrecognized XML: $($unrecognized -join ', ')."
        }
        $value
    }
}

[xml]$worldXml = Get-Content -LiteralPath (Join-Path $mod 'GameData/Worlds/MillerTide/MillerTide.xml') -Raw
[xml]$oresXml = Get-Content -LiteralPath (Join-Path $mod 'GameData/MillerTideMineables.xml') -Raw
[xml]$asteroidOresXml = Get-Content -LiteralPath (Join-Path $mod 'GameData/MillerTideAsteroidMineables.xml') -Raw
[xml]$orbitalDeepXml = Get-Content -LiteralPath (Join-Path $mod 'GameData/MillerTideOrbitalDeep.xml') -Raw
[xml]$orbitXml = Get-Content -LiteralPath (Join-Path $mod 'GameData/MillerTideCelestials.xml') -Raw
[xml]$startXml = Get-Content -LiteralPath (Join-Path $mod 'GameData/MillerTideStart.xml') -Raw
[xml]$weatherXml = Get-Content -LiteralPath (Join-Path $mod 'GameData/MillerTideWeather.xml') -Raw
[xml]$rodRecipeXml = Get-Content -LiteralPath (Join-Path $mod 'GameData/MillerTideLightningRod.xml') -Raw
[xml]$turbineRecipeXml = Get-Content -LiteralPath (Join-Path $mod 'GameData/MillerTideTidalTurbine.xml') -Raw
[xml]$english = Get-Content -LiteralPath (Join-Path $mod 'GameData/Language/English.xml') -Raw
$worldNode = $worldXml.GameData.WorldSettings.World
$world = ConvertFrom-GameXml 'WorldSettingData' $worldNode
$veins = @(ConvertFrom-GameXml 'TerrainSystem.VeinGenerationData' $oresXml.GameData.OreVein)
$asteroidVeins = @(ConvertFrom-GameXml 'TerrainSystem.VeinGenerationData' $asteroidOresXml.GameData.OreVein)
$minables = @(ConvertFrom-GameXml 'TerrainSystem.MinablesGenerationData' $oresXml.GameData.Minables)
$deepMinables = @(ConvertFrom-GameXml 'TerrainSystem.DeepMinablesGenerationData' $oresXml.GameData.DeepMinables)
$orbitalDeep = @(ConvertFrom-GameXml 'TerrainSystem.DeepMinablesGenerationData' $orbitalDeepXml.GameData.DeepMinables)
[xml]$lunar = Get-Content -LiteralPath (Join-Path $mod 'GameData/MillerTideLunar.xml') -Raw
$lunarDeep = ConvertFrom-GameXml 'TerrainSystem.DeepMinablesGenerationData' $lunar.GameData.DeepMinables
$lunarVeins = @(ConvertFrom-GameXml 'TerrainSystem.VeinGenerationData' $lunar.GameData.OreVein)
$coal = @($lunarVeins | Where-Object Id -CEQ 'MillerTideLunarCoal')
$temporary = @($lunarVeins | Where-Object Id -CEQ 'MillerTideImpactCobalt')
if ($temporary.Count -ne 1 -or $temporary[0].Type -ne 'Cobalt' -or !$temporary[0].IsValid() -or
    $temporary[0].Weight -ne 0 -or $lunarVeins.Count -ne 2) {
    throw 'Only the temporary impact vein may supply lunar cobalt.'
}
[xml]$centrifuge = Get-Content -LiteralPath (Join-Path $StationeersPath 'rocketstation_Data/StreamingAssets/Data/centrifuge.xml') -Raw
if ($coal.Count -ne 1 -or $coal[0].Type -ne 'Coal' -or !$coal[0].IsValid() -or $coal[0].Weight -ne 0 -or
    $lunarDeep.ReagentAction.Hydrocarbon -ne 0.20 -or $lunarDeep.ReagentAction.Carbon -ne 0 -or $lunarDeep.ReagentAction.Cobalt -ne 0 -or
    !$centrifuge.SelectSingleNode('/GameData/CentrifugeRecipes/RecipeData[PrefabName="ItemCoalOre" and Recipe/Hydrocarbon=1]')) {
    throw 'Lunar coal must have its own vein and 20% hydrocarbon regolith with no permanent deep cobalt.'
}
$laser = ConvertFrom-GameXml 'WorldManager+RecipeData' $lunar.GameData.ElectronicsPrinterRecipes.RecipeData
if (!$lunarDeep -or $lunar.GameData.DeepMinables.Id -ne 'MillerTideLunarRegolith' -or
    $laser.PrefabName -ne 'ItemMillerTideLunarDefenseKit' -or
    !$english.SelectSingleNode('/Language/Things/RecordThing[Key="ItemMillerTideLunarDefenseKit"]') -or
    !$english.SelectSingleNode('/Language/Things/RecordThing[Key="StructureMillerTideLunarDefense"]')) {
    throw 'Missing lunar mining profile, laser recipe or Stationpedia entries.'
}
$body = ConvertFrom-GameXml 'CelestialBodyTemplate' $orbitXml.GameData.CelestialBodies.CelestialBody
$spaceMap = ConvertFrom-GameXml 'Objects.Rockets.SpaceMapData' $orbitXml.GameData.SpaceMap
$nativeStarts = @(ConvertFrom-GameXml 'StartConditionData' $startXml.GameData.StartCondition)
$nativeSpawns = @(ConvertFrom-GameXml 'Assets.Scripts.SpawnData' $startXml.GameData.Spawn)
$nativeWeather = @(ConvertFrom-GameXml 'WeatherEvent' $weatherXml.GameData.WeatherEvent)
$rodRecipeNode = $rodRecipeXml.SelectSingleNode('/GameData/AutolatheRecipes/RecipeData')
$rodRecipe = ConvertFrom-GameXml 'WorldManager+RecipeData' $rodRecipeNode
if ($rodRecipe.PrefabName -ne 'ItemMillerTideLightningRodKit' -or
    $rodRecipeNode.Recipe.Steel -ne '2' -or $rodRecipeNode.SelectNodes('Recipe/*').Count -ne 3 -or
    !$english.SelectSingleNode('/Language/Things/RecordThing[Key="ItemMillerTideLightningRodKit"]') -or
    !$english.SelectSingleNode('/Language/Things/RecordThing[Key="StructureMillerTideLightningRod"]') -or
    !$english.SelectSingleNode('/Language/HelpPage/StationpediaPage[Key="MillerTideLightningRodGuide"]')) {
    throw 'The lightning rod needs its steel-only Autolathe recipe and both Stationpedia entries.'
}
$turbineRecipeNode = $turbineRecipeXml.SelectSingleNode('/GameData/AutolatheRecipes/RecipeData')
$turbineRecipe = ConvertFrom-GameXml 'WorldManager+RecipeData' $turbineRecipeNode
if ($turbineRecipe.PrefabName -ne 'ItemMillerTideTidalTurbineKit' -or
    $turbineRecipeNode.Recipe.Steel -ne '3' -or $turbineRecipeNode.Recipe.Copper -ne '1' -or
    !$english.SelectSingleNode('/Language/Things/RecordThing[Key="ItemMillerTideTidalTurbineKit"]') -or
    !$english.SelectSingleNode('/Language/Things/RecordThing[Key="StructureMillerTideTidalTurbine"]') -or
    !$english.SelectSingleNode('/Language/HelpPage/StationpediaPage[Key="MillerTideTidalTurbineGuide"]')) {
    throw 'The Tidal Backup Turbine needs its Autolathe recipe, item names and Stationpedia guide.'
}
if ($english.SelectNodes('/Language/Things/RecordThing[Key="StructureMillerTidePipeOverflow" and Value="Pop-up Overflow" and contains(Description, "{THING:ItemKitPipeLiquid}")]').Count -ne 1) {
    throw 'Pop-up Overflow needs one Stationpedia entry pointing to the regular liquid pipe kit.'
}
if ($english.SelectNodes('/Language/Things/RecordThing[Key="StructureTidalWeatherStation" and Value="Tidal Weather Station" and contains(Description, "{THING:ItemKitWeatherStation}")]').Count -ne 1 -or
    !$english.SelectSingleNode('/Language/HelpPage/StationpediaPage[Key="MillerTideWeatherGuide" and contains(Text, "Examples/TidalHangarDoors.ic10")]')) {
    throw 'Tidal Weather Station needs its kit reference and hangar controller guide.'
}
foreach ($key in 'StructureWeatherStation','ItemKitWeatherStation','StructureTidalWeatherStation') {
    $records = $english.SelectNodes("/Language/Things/RecordThing[Key='$key']")
    if ($records.Count -ne 1) { throw "Expected one Stationpedia record for $key." }
    $device = ConvertFrom-GameXml 'Assets.Scripts.Localization+RecordThing' $records[0]
    foreach ($guideKey in 'MillerTideStormLookup','MillerTideStormIDs','MillerTideWeatherDoors') {
        if (!$device.ThingDescription.Contains("{LINK:$guideKey;")) { throw "Missing $guideKey link on $key." }
    }
}
foreach ($key in 'MillerTideStormLookup','MillerTideStormIDs','MillerTideWeatherDoors','MillerTideWeatherGuide') {
    $pages = $english.SelectNodes("/Language/HelpPage/StationpediaPage[Key='$key']")
    if ($pages.Count -ne 1) { throw "Expected one Stationpedia page for $key." }
    $guide = ConvertFrom-GameXml 'Assets.Scripts.UI.StationpediaPage' $pages[0]
    if ($guide.DisplayFilter.ToString() -ne 'Guides' -or !$guide.Text) { throw "Invalid guide $key." }
    foreach ($link in [regex]::Matches($guide.Text, '\{LINK:(MillerTide\w+);')) {
        if (!$english.SelectSingleNode("/Language/HelpPage/StationpediaPage[Key='$($link.Groups[1].Value)']")) {
            throw "Broken Stationpedia link from $key to $($link.Groups[1].Value)."
        }
    }
}

# Long guide descriptions are not searchable. The lookup links point to individual
# event pages whose titles and keys are searchable in the game's own index.
$table = $english.SelectSingleNode('/Language/HelpPage/StationpediaPage[Key="MillerTideStormLookup"]/Text').InnerText
$rows = [regex]::Matches($table, '\{LINK:(MillerTide\w+Hash);([^}]+)\}\{POS:32%\}(-?\d+)\{POS:57%\}(\w+)')
if ($rows.Count -ne 9) { throw 'Expected nine entries in the weather lookup table.' }
foreach ($row in $rows) {
    $key, $label, $number, $eventId = $row.Groups[1..4].Value
    $entries = $english.SelectNodes("/Language/HelpPage/StationpediaPage[Key='$key']")
    if ($entries.Count -ne 1) { throw "Missing or duplicate entry for $key." }
    $entry = ConvertFrom-GameXml 'Assets.Scripts.UI.StationpediaPage' $entries[0]
    if ($entry.Title -cne "$label • $number" -or !$entry.Text.Contains('{LINK:MillerTideStormLookup;') -or
        !$entry.IsRegexMatch($number, "(?=.*$number)") -or !$entry.IsRegexMatch('', "(?=.*$eventId)")) {
        throw "Unsearchable weather lookup entry for $key."
    }
}

if ($world.Id -ne 'MillerTide' -or $body.Id -ne $world.PlayableBody.Id -or $spaceMap.Id -ne $world.SpaceMapData.Id -or
    $worldNode.PrimaryBody.Id -ne $worldNode.CelestialBodies.Body.Parent) {
    throw 'The world ID, orbital primary, playable body and space map must resolve together.'
}

$gale = $weatherXml.GameData.WeatherEvent
if ($nativeWeather.Count -ne 1 -or $nativeWeather[0].Id -ne 'MillerTideDawnGale' -or
    $worldNode.SelectNodes('WeatherEvent').Count -ne 1 -or $worldNode.WeatherEvent.Id -ne $nativeWeather[0].Id -or
    !$english.SelectSingleNode("/Language/Interface/Record[Key='$($gale.Name.Key)']") -or
    $gale.WindSound -ne 'true' -or $gale.ActiveInOrbit -ne 'false' -or
    $gale.WindStrength.Value -ne '36' -or $gale.SolarRatio.Value -ne '1' -or
    $nativeWeather[0].WeatherDamageMultiplier.Value -ne 1 -or $gale.MovementSpeedMultiplier.Value -ne '1' -or
    $gale.TemperatureOffset.Day.Value -ne '0' -or $gale.TemperatureOffset.Night.Value -ne '0' -or
    $gale.Duration.Min -ne '240' -or $gale.Duration.Max -ne '240' -or
    $gale.StartDelay.Min -ne '120' -or $gale.StartDelay.Max -ne '120' -or
    !$nativeWeather[0].StormEffect -or $gale.SelectSingleNode('Fog | ParticleId | DirectionalLight | SolarStormCameraEffect')) {
    throw "Miller's Tide requires one surface-only Dawn Gale with standard 1x storm damage, a 120-second warning and a 240-second duration."
}

$rocketChart = $orbitXml.GameData.SpaceMap
$entry = $spaceMap.EntryNodeData
$knownNodes = @($entry) + @($spaceMap.NodeDatas)
if ($entry.Id -ne 'MillerTideCloseOrbit' -or $entry.Code -ne 10 -or
    $spaceMap.LowOrbitHubNodeData.Id -ne 'MillerTideLowOrbit' -or
    !$rocketChart.SelectSingleNode('LowOrbitHub[@IsCharted="true"]/MapDisplay/DynamicPanel') -or
    !$rocketChart.SelectSingleNode('Entry/Deploy[@Type="DeliveryPayload"]') -or
    !$rocketChart.SelectSingleNode('Entry/SurfaceScan')) {
    throw 'The original home orbit and native landing hub must keep their save identities and actions.'
}

$chartById = @{}
$chartCodes = @{}
$incoming = @{}
foreach ($node in $knownNodes) {
    if (!$node.Id -or $chartById.ContainsKey($node.Id) -or $chartCodes.ContainsKey($node.Code) -or
        $node.Code -lt 1 -or $node.Code -gt 19 -or !$node.IsCharted) {
        throw "Invalid or duplicate charted rocket destination: $($node.Id)"
    }
    $chartById.Add($node.Id, $node)
    $chartCodes.Add($node.Code, $node.Id)
    $incoming.Add($node.Id, 0)
}
foreach ($node in $knownNodes) {
    foreach ($connection in $node.Children) {
        if (!$chartById.ContainsKey($connection.ConnectedNodeId) -or $connection.DistanceMultiplier -le 0) {
            throw "Unresolved or invalid rocket leg from $($node.Id): $($connection.ConnectedNodeId)"
        }
        $incoming[$connection.ConnectedNodeId]++
    }
}

$visited = @{}
$pending = [Collections.Generic.Queue[string]]::new()
$pending.Enqueue($entry.Id)
while ($pending.Count -gt 0) {
    $id = $pending.Dequeue()
    if ($visited.ContainsKey($id)) { throw "The native rocket route graph loops or has two parents at $id." }
    $visited.Add($id, $true)
    foreach ($connection in $chartById[$id].Children) { $pending.Enqueue($connection.ConnectedNodeId) }
}
if ($visited.Count -ne $knownNodes.Count -or $incoming[$entry.Id] -ne 0 -or
    @($incoming.Keys | Where-Object { $_ -ne $entry.Id -and $incoming[$_] -ne 1 }).Count -ne 0) {
    throw 'Every charted rocket destination must have a unique path back to the home orbit.'
}

$sites = @($rocketChart.SelectNodes('Node/Discover/Site'))
if (!$rocketChart.SelectSingleNode('Node/Discover/Site[@Id="MillerTideAccretionDebrisSiteMetals"]/Deposit/Composition/ReagentMix[@Cobalt="0.24"]')) {
    throw 'Removing cobalt from planetary veins must preserve the orbital survey deposit.'
}
foreach ($site in $sites) {
    $parentId = $site.ParentNode.ParentNode.GetAttribute('Id')
    if (!$site.GetAttribute('Id').StartsWith($parentId + 'Site', [StringComparison]::Ordinal) -or
        !$site.SelectSingleNode('Survey') -or !$site.SelectSingleNode('Deposit/Composition/*')) {
        throw "Rocket discovery $($site.Id) must have a scoped ID, a survey and a mineable deposit."
    }
}
$requiredStops = 'Endurance', 'MannOrbit', 'GargantuaTransfer', 'EdmundsOrbit', 'AccretionDebris',
    'GargantuaWormhole', 'SaturnWormhole', 'SaturnRings', 'CooperApproach'
foreach ($stop in $requiredStops) {
    if (!$visited.ContainsKey('MillerTide' + $stop)) { throw "Missing rocket stop $stop." }
}
if ($sites.Count -lt 5 -or
    [double]$rocketChart.SelectSingleNode('Node[@Id="MillerTideGargantuaWormhole"]/Connection[@Id="MillerTideSaturnWormhole"]/@DistanceMultiplier').Value -ge 1) {
    throw 'The expedition chart needs its five discovery sites and reduced-distance wormhole leg.'
}

$stationFile = Join-Path $mod 'GameData/MillerTideOrbitalStation.xml'
[xml]$stationXml = Get-Content -LiteralPath $stationFile -Raw
$station = ConvertFrom-GameXml 'Assets.Scripts.SpawnData' $stationXml.GameData.Spawn
$stationParts = @($stationXml.SelectNodes('/GameData/Spawn/Structure'))
if ($station.Id -ne 'MillerTideOrbitalStation' -or $stationParts.Count -lt 600 -or
    $station.Structures.Count -ne $stationParts.Count) {
    throw 'Endurance needs its expanded station template.'
}
$stationCells = @{}
if ($stationXml.SelectSingleNode('//Structure[starts-with(@Id,"StructureLaunchMount")]') -or
    !$stationXml.SelectSingleNode('//Structure[@Id="StructureFrameIron"]/SpawnPosition/Offset[@x="-3" and @y="2001" and @z="1"]')) {
    throw 'The Endurance walkway must end at the open berth without a launch mount.'
}
foreach ($part in $stationParts) {
    $offset = $part.SelectSingleNode('SpawnPosition[@Rule="Explicit"]/Offset')
    $prefab = $part.GetAttribute('Id')
    if (!$offset -or [double]$offset.x -lt -99 -or [double]$offset.x -gt -3 -or
        [Math]::Abs([double]$offset.z - 1) -gt 50 -or [double]$offset.y -lt 1995 -or [double]$offset.y -gt 2015) {
        throw 'Endurance structures must stay west of the open berth and within the reserved orbit site.'
    }
    if (($prefab -eq 'StructureFrameIron' -and !$part.SelectSingleNode('BuildState[@Index="2"]')) -or
        ($prefab -eq 'StructureFrame' -and !$part.SelectSingleNode('BuildState[@Index="3"]'))) {
        throw 'The Endurance frame shell must be fully welded.'
    }
    $key = "$prefab/$($offset.x),$($offset.y),$($offset.z)"
    if ($stationCells.ContainsKey($key)) { throw "Duplicate Endurance structure at $key." }
    $stationCells.Add($key, $true)
}
if (!$stationCells.ContainsKey('StructureFrameIron/-3,2001,1')) {
    throw 'The Endurance EVA walkway must reach the open berth.'
}
$closedDoors = '//Structure[@Id="StructureAirlock"][BuildState[@Index="2"]][Interaction[@Type="Open" and @Value="0"]][Interaction[@Type="Mode" and @Value="0"]]'
if ($stationXml.SelectNodes($closedDoors).Count -ne 4 -or
    $stationXml.SelectNodes('//Structure[@Id="StructureRTG"]').Count -ne 3 -or
    $stationXml.SelectNodes('//Structure[@Id="StructureActiveVent"]').Count -ne 2 -or
    $stationXml.SelectNodes('//Structure[@Id="StructureCableJunction6" or @Id="StructurePipeCrossJunction6"]').Count -ne 0) {
    throw 'Endurance needs independent powered airlocks with fitted power and gas networks.'
}
foreach ($prefab in 'StructureCompositeCladdingRounded', 'StructureAutolathe', 'StructureElectronicsPrinter',
    'StructureHydraulicPipeBender', 'StructureComputerBigScreenWallMounted', 'StructureSingleBed') {
    if (!$stationXml.SelectSingleNode("//Structure[@Id='$prefab']")) { throw "Endurance is missing $prefab." }
}

$defaultStart = $worldNode.SelectNodes('StartCondition[@IsDefault="true"]')
$normalStart = $startXml.SelectSingleNode('/GameData/StartCondition[@Id="MillerTideStandard"]')
$brutalStart = $startXml.SelectSingleNode('/GameData/StartCondition[@Id="MillerTideBrutal"]')
$brutalWorldStart = $worldNode.SelectSingleNode('StartCondition[@Id="MillerTideBrutal"]')
$landingSites = @($world.StartLocationDatas | Where-Object { $_.GetType().Name -eq 'StartLocationData' })
$roundRobin = @($world.StartLocationDatas | Where-Object { $_.GetType().Name -eq 'RoundRobinStartLocationData' })
$expectedIslands = [ordered]@{
    MillerTideLandingShelf = @(0, 0)
    MillerTideHighBench = @(446, -278)
    MillerTideOuterRidge = @(-588, 305)
    MillerTideFarWatch = @(-1330, -1280)
    MillerTideLastLight = @(1320, 1330)
}
$expectedLandingSites = $expectedIslands + [ordered]@{
    MillerTideNightfall = $expectedIslands.MillerTideLandingShelf
    MillerTideMoon = $expectedIslands.MillerTideLandingShelf
}
if (($landingSites.Id -join ',') -ne ($expectedLandingSites.Keys -join ',') -or
    $roundRobin.Count -ne 1 -or $roundRobin[0].Id -ne 'MillerTideRoundRobin' -or
    $roundRobin[0].SpawnRadius.Value -ne 16 -or ($roundRobin[0].Locations.Id -join ',') -ne ($expectedIslands.Keys -join ',')) {
    throw 'The selector must offer five islands, Nightfall and the Moon. Round Robin must preserve the five island turns.'
}
foreach ($site in $landingSites) {
    $location = $expectedLandingSites[$site.Id]
    $siteNode = $worldNode.SelectSingleNode("StartLocation[@Id='$($site.Id)']")
    if ($site.Position.x -ne $location[0] -or $site.Position.y -ne $location[1] -or $site.SpawnRadius.Value -ne 16 -or
        !$english.SelectSingleNode("/Language/Interface/Record[Key='$($siteNode.Name.Key)']") -or
        !$english.SelectSingleNode("/Language/Interface/Record[Key='$($siteNode.Description.Key)']")) {
        throw "Landing site $($site.Id) has drifted from its dry pad or is missing its menu text."
    }
}
if ($defaultStart.Count -ne 1 -or $defaultStart[0].GetAttribute('Id') -ne 'MillerTideStandard' -or
    'MillerTideStandard' -notin $nativeStarts.Id -or 'MillerTideLander' -notin $nativeSpawns.Id -or
    !$normalStart.SelectSingleNode('Spawn[@Id="MillerTideLander"][@Event="NewWorld"]') -or
    !$normalStart.SelectSingleNode('Spawn[@Id="MillerTideStarterAutolathe"][@Event="NewWorld"]')) {
    throw 'Miller''s Tide must use its own Standard start with a shared lander and starter Autolathe.'
}
if (!$brutalWorldStart -or 'MillerTideBrutal' -notin $nativeStarts.Id -or
    !($nativeStarts | Where-Object Id -eq 'MillerTideBrutal').IsBrutal -or
    'MillerTideBrutalCrate' -notin $nativeSpawns.Id -or
    !$brutalStart.SelectSingleNode('Spawn[@Id="MillerTideBrutalCrate"][@Event="NewWorld"]') -or
    $worldNode.SelectSingleNode('StartCondition[@Id="Brutal"]')) {
    throw 'Miller''s Tide must use its own stock-compatible Brutal start with the steel-frame crate.'
}

$brutalPlayerKits = $brutalStart.SelectNodes('Spawn[@Event="NewPlayerKit"]')
$brutalPlayerKit = $startXml.SelectSingleNode('/GameData/Spawn[@Id="MillerTideBrutalNewPlayer"]')
$brutalHumanKit = $startXml.SelectSingleNode('/GameData/Spawn[@Id="MillerTideBrutalHuman"]')
$canisters = $brutalHumanKit.SelectNodes('Item[@Id="ItemEvaSuit"][@SlotId="Suit"]/Item[@SlotId="AirTank"]')
$oxygen = $brutalHumanKit.SelectSingleNode('Item[@SlotId="Suit"]/Item[@SlotId="AirTank"]/Gas[@Type="Oxygen"][@Celsius="10"]')
if ($brutalPlayerKits.Count -ne 1 -or $brutalPlayerKits[0].Id -ne 'MillerTideBrutalNewPlayer' -or
    $brutalPlayerKit.SelectNodes('Spawn').Count -ne 3 -or
    !$brutalPlayerKit.SelectSingleNode('Spawn[@Id="MillerTideBrutalHuman"]/Species[@Id="Human"]') -or
    $canisters.Count -ne 1 -or $canisters[0].Id -ne 'ItemGasCanisterSmart' -or
    $canisters[0].SelectNodes('Gas').Count -ne 1 -or !$oxygen -or
    [Math]::Abs([single]$oxygen.Moles * 8.3144 * 283.15 / 64 - 18000) -gt 0.001 -or
    $startXml.SelectSingleNode('/GameData/*[@Id="MillerTideBrutalOxygenTank"] | /GameData/StartCondition/Spawn[@Id="MillerTideBrutalOxygenTank"]')) {
    throw 'The Brutal human starting suit must carry one Smart Gas Canister of pure oxygen at 18 MPa and 10 C.'
}

$crate = $startXml.SelectSingleNode('/GameData/Spawn[@Id="MillerTideConstructionItems"]')
$frames = ($crate.SelectNodes('.//Item[@Id="ItemSteelFrames"]/Quantity/@Value').Value | Measure-Object -Sum).Sum
$sheets = ($crate.SelectNodes('.//Item[@Id="ItemSteelSheets"]/Quantity/@Value').Value | Measure-Object -Sum).Sum
if ($frames -ne 60 -or $sheets -ne 144 -or $crate.SelectNodes('.//Item[@Id="ItemKitWallIron"]').Count -ne 0) {
    throw 'The construction crate must supply 60 steel frames and 144 sheets. The battery and door kits carry the other six.'
}
foreach ($crateId in 'MillerTideConstructionSupplies','MillerTideCommunityConstructionSupplies') {
    $container = $startXml.SelectSingleNode("/GameData/Spawn[@Id='$crateId']/DynamicThing[@Id='CrateMkII']")
    if (!$container -or $container.SelectNodes('Spawn[@Id="MillerTideConstructionItems"]').Count -ne 1 -or
        $crate.SelectNodes('Item').Count + $container.SelectNodes('Item').Count -gt 10) {
        throw "Invalid or overfilled construction crate $crateId."
    }
}

[xml]$stockStartXml = Get-Content -LiteralPath (Join-Path $StationeersPath 'rocketstation_Data/StreamingAssets/Data/startconditions.xml') -Raw
$stockBrutalStart = $stockStartXml.SelectSingleNode('/GameData/StartCondition[@Id="Brutal"]')
$stockBrutalCrate = $stockStartXml.SelectSingleNode('/GameData/Spawn[@Id="BrutalCrate"]')
$brutalCargo = $startXml.SelectSingleNode('/GameData/Spawn[@Id="MillerTideBrutalCrate"]')
$brutalCrate = $brutalCargo.SelectSingleNode('DynamicThing[@Id="DynamicCrate"]')
$brutalFrames = ($brutalCrate.SelectNodes('Item[@Id="ItemSteelFrames"]/Quantity/@Value').Value | Measure-Object -Sum).Sum
$brutalSheets = ($brutalCrate.SelectNodes('Item[@Id="ItemSteelSheets"]/Quantity/@Value').Value | Measure-Object -Sum).Sum
if ($brutalFrames -ne 30 -or $brutalSheets -ne 60 -or $brutalCrate.SelectNodes('Item | Spawn').Count -gt 10 -or
    $brutalCrate.SelectSingleNode('Item[@Id="ItemIronFrames" or @Id="ItemIronSheets"]')) {
    throw 'The Brutal crate must fit 30 steel frames and the 60 steel sheets required for their airtight welds.'
}
foreach ($node in @($crate, $brutalCrate)) {
    if ($node.SelectNodes('.//Item[@Id="ItemSteelFrames"]/Quantity[number(@Value) > 30] | .//Item[@Id="ItemSteelSheets"]/Quantity[number(@Value) > 50]').Count -gt 0) {
        throw 'The steel starting cargo must respect native frame and sheet stack limits.'
    }
}
$stockPlayerEvents = @($stockBrutalStart.SelectNodes('Spawn[@Event!="NewWorld" and @Event!="NewPlayerKit"]') | ForEach-Object {
    $event = $_.CloneNode($true)
    if ($event.GetAttribute('Event') -eq 'NewPlayer') {
        $event.SetAttribute('Id', 'MillerTideBrutalLandingCapsule')
    }
    $event.OuterXml
})
$brutalPlayerEvents = @($brutalStart.SelectNodes('Spawn[@Event!="NewWorld" and @Event!="NewPlayerKit"]') | ForEach-Object OuterXml)
$stockCargoWithoutReplacements = @($stockBrutalCrate.SelectNodes('DynamicThing/*[not(self::Item[@Id="ItemIronFrames" or @Id="ItemIronSheets"] or self::Spawn[@Id="SolarPowerPackage" or @Id="CerealBarBox"])] | ./Item') | ForEach-Object OuterXml)
$brutalCargoWithoutReplacements = @($brutalCargo.SelectNodes('DynamicThing/*[not(self::Item[@Id="ItemSteelFrames" or @Id="ItemSteelSheets"] or self::Item[@Id="CardboardBox"][Name[@Key="MillerTideBrutalHatchSuppliesName"]] or self::Spawn[@Id="MillerTideBrutalPowerPackage"])] | ./Item') | ForEach-Object OuterXml)
if (($stockPlayerEvents -join "`n") -ne ($brutalPlayerEvents -join "`n") -or
    ($stockCargoWithoutReplacements -join "`n") -ne ($brutalCargoWithoutReplacements -join "`n")) {
    throw 'The Brutal start must retain the stock player, respawn, supplies and wreckage entries.'
}
$stockNonHumanKits = @($stockStartXml.SelectNodes('/GameData/Spawn[@Id="DefaultNewPlayer"]/Spawn[not(Species[@Id="Human"])]') | ForEach-Object {
    $spawn = $_.CloneNode($true)
    if ($spawn.GetAttribute('Id') -eq 'DefaultZrilian') {
        $spawn.SetAttribute('Id', 'MillerTideBrutalZrilian')
    }
    if ($spawn.GetAttribute('Id') -eq 'DefaultRobot') {
        $spawn.SetAttribute('Id', 'MillerTideBrutalRobot')
    }
    $spawn.OuterXml
})
$brutalNonHumanKits = @($brutalPlayerKit.SelectNodes('Spawn[not(Species[@Id="Human"])]') | ForEach-Object OuterXml)
$stockHumanGear = $stockStartXml.SelectSingleNode('/GameData/Spawn[@Id="DefaultHuman"]').CloneNode($true)
$stockHumanGear.SelectSingleNode('Spawn[@Id="DefaultJumpsuit"]').SetAttribute('Id', 'MillerTideBrutalJumpsuit')
$stockHumanGear.SelectSingleNode('Spawn[@Id="DefaultToolbelt"]').SetAttribute('Id', 'MillerTideBrutalToolbelt')
$brutalHumanGear = $brutalHumanKit.CloneNode($true)
foreach ($gear in $stockHumanGear, $brutalHumanGear) {
    $gear.RemoveAttribute('Id')
    $airTank = $gear.SelectSingleNode('Item[@SlotId="Suit"]/Item[@SlotId="AirTank"]')
    [void]$airTank.ParentNode.RemoveChild($airTank)
}
if (($stockNonHumanKits -join "`n") -ne ($brutalNonHumanKits -join "`n") -or
    $stockHumanGear.OuterXml -ne $brutalHumanGear.OuterXml) {
    throw 'Check the Brutal kit, toolbelt, jumpsuit supplies and human suit air canister.'
}

$stockZrilianGear = $stockStartXml.SelectSingleNode('/GameData/Spawn[@Id="DefaultZrilian"]').CloneNode($true)
$stockZrilianGear.SetAttribute('Id', 'MillerTideBrutalZrilian')
$stockZrilianGear.SelectSingleNode('Spawn[@Id="DefaultJumpsuit"]').SetAttribute('Id', 'MillerTideBrutalJumpsuit')
$stockZrilianGear.SelectSingleNode('Spawn[@Id="DefaultToolbelt"]').SetAttribute('Id', 'MillerTideBrutalToolbelt')
$brutalZrilianGear = $startXml.SelectSingleNode('/GameData/Spawn[@Id="MillerTideBrutalZrilian"]')
if ($stockZrilianGear.OuterXml -ne $brutalZrilianGear.OuterXml) {
    throw 'The Brutal Zrilian must retain stock gear besides the jumpsuit supplies and welder.'
}

$robot = $stockStartXml.SelectSingleNode('/GameData/Spawn[@Id="DefaultRobot"]').CloneNode($true)
$robot.SetAttribute('Id', 'MillerTideBrutalRobot')
$robot.SelectSingleNode('Spawn[@Id="DefaultToolbelt"]').SetAttribute('Id', 'MillerTideBrutalToolbelt')
$belt = $stockStartXml.SelectSingleNode('/GameData/Spawn[@Id="DefaultToolbelt"]/Item[@Id="ItemToolBelt"]').CloneNode($true)
$torch = $belt.SelectSingleNode('Item[@Id="ItemWeldingTorch"]')
$torch.SetAttribute('Id', 'ItemArcWelder')
$torch.InnerXml = '<Item Id="ItemBatteryCellLarge" SlotId="Battery"><Charge State="Full" /></Item>'
if ($robot.OuterXml -ne $startXml.SelectSingleNode('/GameData/Spawn[@Id="MillerTideBrutalRobot"]').OuterXml -or
    $belt.OuterXml -ne $startXml.SelectSingleNode('/GameData/Spawn[@Id="MillerTideBrutalToolbelt"]/Item').OuterXml) {
    throw 'All Brutal toolbelts must replace only the welding torch with a fully charged large-cell Arc Welder.'
}

$stockUniform = $stockStartXml.SelectSingleNode('/GameData/Spawn[@Id="DefaultJumpsuit"]').CloneNode($true)
$stockUniform.SetAttribute('Id', 'MillerTideBrutalJumpsuit')
$uniformFood = $stockUniform.SelectSingleNode('Item/Item[@Id="ItemCerealBar"]')
[void]$uniformFood.ParentNode.RemoveChild($uniformFood)
$brutalUniform = $startXml.SelectSingleNode('/GameData/Spawn[@Id="MillerTideBrutalJumpsuit"]')
$stockCapsule = $stockStartXml.SelectSingleNode('/GameData/Spawn[@Id="LanderCapsuleSmall"]').CloneNode($true)
$stockCapsule.SetAttribute('Id', 'MillerTideBrutalLandingCapsule')
$brutalCapsule = $startXml.SelectSingleNode('/GameData/Spawn[@Id="MillerTideBrutalLandingCapsule"]')
if ($stockUniform.OuterXml -ne $brutalUniform.OuterXml -or $stockCapsule.OuterXml -ne $brutalCapsule.OuterXml) {
    throw 'Brutal must match the Normal landing capsule and omit the loose cereal bar from the jumpsuit.'
}

$brutalPower = $startXml.SelectSingleNode('/GameData/Spawn[@Id="MillerTideBrutalPowerPackage"]/Item[@Id="ItemPortablesPackage"]')
if ($brutalCrate.SelectNodes('Spawn[@Id="MillerTideBrutalPowerPackage"]').Count -ne 1 -or !$brutalPower -or
    $brutalPower.SelectNodes('Item[@Id="ItemKitUprightWindTurbine"]').Count -ne 1 -or
    !$brutalPower.SelectSingleNode('Item[@Id="ItemKitUprightWindTurbine"]/Quantity[@Value="1"]') -or
    $brutalPower.SelectNodes('Spawn | Item').Count -ne 4 -or
    !$brutalPower.SelectSingleNode('Item[@Id="ItemAreaPowerControl"]/Quantity[@Value="1"]') -or
    !$brutalPower.SelectSingleNode('Item[@Id="ItemBatteryCell"]/Charge[@State="Full"]') -or
    !$brutalPower.SelectSingleNode('Item[@Id="ItemBatteryChargerSmall"]')) {
    throw 'The Brutal power package must contain one upright wind turbine, an APC, a charged battery and its charger.'
}

$brutalHatchBoxes = $brutalCrate.SelectNodes('Item[@Id="CardboardBox"][Name[@Key="MillerTideBrutalHatchSuppliesName"]]')
if ($brutalHatchBoxes.Count -ne 1 -or $brutalHatchBoxes[0].SelectNodes('Item | Spawn').Count -ne 2 -or
    !$brutalHatchBoxes[0].SelectSingleNode('Item[@Id="ItemKitDoor"]/Quantity[@Value="1"]') -or
    !$brutalHatchBoxes[0].SelectSingleNode('Item[@Id="ItemIronSheets"]/Quantity[@Value="1"]')) {
    throw 'The Brutal hatch box must contain one door kit and its one iron sheet.'
}

$spawnDefinitions = @{}
foreach ($definition in ($stockStartXml.SelectNodes('/GameData/Spawn') + $startXml.SelectNodes('/GameData/Spawn'))) {
    $spawnDefinitions[$definition.GetAttribute('Id')] = $definition
}
function Assert-ExcludedStartingItems([System.Xml.XmlElement]$node, [string[]]$path, [string]$itemFilter) {
    $unexpected = $node.SelectSingleNode(".//Item[$itemFilter]")
    if ($unexpected) {
        throw "Unexpected starting item $($unexpected.Id) in $($path -join ' > ')."
    }
    foreach ($reference in $node.SelectNodes('.//Spawn[@Id]')) {
        $spawnId = $reference.GetAttribute('Id')
        if ($spawnId -in $path -or !$spawnDefinitions.ContainsKey($spawnId)) {
            throw "Cyclic or unresolved starting cargo reference $spawnId."
        }
        Assert-ExcludedStartingItems $spawnDefinitions[$spawnId] ($path + $spawnId) $itemFilter
    }
}
Assert-ExcludedStartingItems $normalStart @('MillerTideStandard') '@Id="ItemIronFrames" or @Id="ItemIronSheets"'

# Resolve stock and local references together. Stock trader crates add extra steel
# and the standard air conditioner package hides a second source of liquid nitrogen.
function Get-StartingCargo([System.Xml.XmlElement]$node, [string[]]$path) {
    $node.SelectNodes('.//Item | .//DynamicThing')
    foreach ($reference in $node.SelectNodes('.//Spawn[@Id]')) {
        $id = $reference.GetAttribute('Id')
        if ($id -in $path -or !$spawnDefinitions.ContainsKey($id)) { throw "Invalid cargo link $id." }
        Get-StartingCargo $spawnDefinitions[$id] ($path + $id)
    }
}
$hardest = $startXml.SelectSingleNode('/GameData/StartCondition[@Id="MillerTideBrutalBrutal"]')
if ($nativeStarts.Count -ne 6 -or ($nativeStarts.Id -join ',') -ne ($worldNode.StartCondition.Id -join ',') -or
    $hardest.IsBrutal -ne 'true' -or
    !$hardest.SelectSingleNode('Spawn[@Event="NewWorld" and @Id="MillerTideBrutalBrutalCrate"]') -or
    !$hardest.SelectSingleNode('Spawn[@Event="NewPlayer" and @Id="MillerTideBrutalBrutalLandingCapsule"]') -or
    !$hardest.SelectSingleNode('Spawn[@Event="NewPlayerKit" and @Id="MillerTideBrutalBrutalNewPlayer"]') -or
    !$hardest.SelectSingleNode('Spawn[@Event="RespawnPlayerKit" and @Id="MillerTideNoFoodRespawn"]')) {
    throw 'Missing Brutal Brutal loadout or selector entry.'
}
$startLabels = @()
foreach ($condition in $startXml.GameData.StartCondition) {
    $nameKey = $condition.Id + 'Name'
    $records = $english.SelectNodes("/Language/Interface/Record[Key='$nameKey']")
    if ($condition.Name.Key -cne $nameKey -or $records.Count -ne 1 -or
        $records[0].Value -cnotlike "* (Miller's Tide)" -or $records[0].Value -in $startLabels) {
        throw "Use a unique Miller's Tide name for starting supplies $($condition.Id)."
    }
    $startLabels += $records[0].Value
}
foreach ($baseStart in $normalStart, $brutalStart, $hardest) {
    $communityId = $baseStart.Id + 'Community'
    $community = $startXml.SelectSingleNode("/GameData/StartCondition[@Id='$communityId']")
    $expected = $baseStart.CloneNode($true)
    if ($baseStart.Id -eq 'MillerTideStandard') {
        $expected.SelectSingleNode('Spawn[@Id="MillerTideLander"]').SetAttribute('Id', 'MillerTideCommunityLander')
        [void]$expected.RemoveChild($expected.SelectSingleNode('Spawn[@Id="MillerTideStarterAutolathe"]'))
    }
    $expected.SelectSingleNode('Spawn[@Event="NewWorld"]').SetAttribute('Event','NewPlayer')
    if ($communityId -notin $nativeStarts.Id -or !$worldNode.SelectSingleNode("StartCondition[@Id='$communityId']") -or
        $community.IsBrutal -ne $baseStart.IsBrutal -or
        ($community.Spawn.OuterXml -join '') -ne ($expected.Spawn.OuterXml -join '')) {
        throw "$communityId must deliver one personal supply set on first arrival and keep the usual respawn rules."
    }
}
foreach ($start in $startXml.SelectNodes('/GameData/StartCondition[@IsBrutal="true"]')) {
    $doorKits = @(Get-StartingCargo $start @($start.Id) | Where-Object { $_.Id -match '^ItemKit.*(Door|Hatch|Airlock)' })
    if ($doorKits.Count -ne 1 -or $doorKits[0].Id -ne 'ItemKitDoor' -or $doorKits[0].Quantity.Value -ne '1') {
        throw "$($start.Id) must contain exactly one door kit across all starting and replacement supplies."
    }
}
foreach ($start in $startXml.SelectNodes('/GameData/StartCondition[starts-with(@Id,"MillerTideBrutalBrutal")]')) {
    $cargo = @(Get-StartingCargo $start @($start.Id))
    if (($cargo | Where-Object { $_.Id -match 'SeedBag|Cereal|Soup|Tomato|Bread|Edamame|Potato|Food|Cooked|Rice|Burger|Muffin|Soybean|Mushroom|ItemCrop|ItemCanned|WaterPacket|WaterBottleBag|WaterBottlePackage|ActiveVent' }) -or
        @($cargo | Where-Object Id -eq 'DynamicCrate').Count -ne 1) {
        throw "Check the water-only rations for $($start.Id), including nested packages and respawns."
    }
}
# Count the personal bottle once per applicable species, separately from shared supplies and respawns.
$surfaceKit = $spawnDefinitions['MillerTideBrutalBrutalNewPlayer']
$surfaceCrate = $spawnDefinitions['MillerTideBrutalBrutalCrate'].DynamicThing
if ($surfaceCrate.SelectNodes('Spawn | Item').Count -ne 6 -or
    !$surfaceCrate.SelectSingleNode('Item[@Id="ItemSteelFrames"]/Quantity[@Value="20"]') -or
    !$surfaceCrate.SelectSingleNode('Item[@Id="ItemSteelSheets"]/Quantity[@Value="40"]') -or
    !$surfaceCrate.SelectSingleNode('Item[@Id="ItemWaterBottle"]/Percent[@Value="100"]') -or
    !$surfaceCrate.SelectSingleNode('Spawn[@Id="ProductionPackage"]') -or
    !$surfaceCrate.SelectSingleNode('Spawn[@Id="MillerTideBrutalPowerPackage"]') -or
    $surfaceCrate.SelectSingleNode('Item[@Id="CardboardBox"]').OuterXml -ne $brutalHatchBoxes[0].OuterXml -or
    $spawnDefinitions['MillerTideBrutalBrutalLandingCapsule'].SelectSingleNode('.//Spawn | .//Item[@Id="ItemWaterBottle"]')) {
    throw 'Brutal Brutal needs 20 steel frames, 40 sheets, a hatch box, power, production and one emergency bottle.'
}
$surfaceAir = $spawnDefinitions['MillerTideBrutalBrutalHuman'].SelectSingleNode('Item[@SlotId="Suit"]/Item[@SlotId="AirTank"]')
if ($surfaceAir.Id -ne 'ItemGasCanisterSmart' -or $surfaceAir.SelectNodes('Gas').Count -ne 1 -or
    $surfaceAir.Gas.Type -ne 'Oxygen' -or $surfaceAir.Gas.Celsius -ne '10' -or
    [Math]::Abs([single]$surfaceAir.Gas.Moles * 8.3144 * 283.15 / 64 - 12000) -gt 0.001) {
    throw 'Brutal Brutal needs a 12 MPa smart oxygen canister at 10 C.'
}
foreach ($species in 'Human','Zrilian','Robot') {
    $personal = $surfaceKit.CloneNode($true)
    foreach ($other in $personal.SelectNodes("Spawn[Species and not(Species[@Id='$species'])]")) {
        [void]$personal.RemoveChild($other)
    }
    $gear = @(Get-StartingCargo $personal @($personal.Id))
    $bottles = @($gear | Where-Object Id -eq 'ItemWaterBottle')
    $welder = @($gear | Where-Object Id -eq 'ItemArcWelder')
    if (!$personal.SelectSingleNode("Spawn[@Id='MillerTideBrutalBrutal$species']/Species[@Id='$species']") -or
        $bottles.Count -ne [int]($species -ne 'Robot') -or ($bottles | Where-Object { $_.Percent.Value -ne '100' }) -or
        $welder.Count -ne 1 -or !$welder[0].SelectSingleNode('Item[@Id="ItemBatteryCellLarge" and @SlotId="Battery"]/Charge[@State="High"]') -or
        @($gear | Where-Object { $_.Id -in 'ItemMiningDrill','ItemPickaxe','ItemJetpackBasic' }).Count -ne 3) {
        throw "Incorrect personal supplies for Brutal Brutal $species."
    }
}
$nightfallCargo = @(
    Get-StartingCargo $spawnDefinitions['MillerTideNightfallBrutalBrutalCrate'] @('NightfallCrate')
    Get-StartingCargo $spawnDefinitions['MillerTideNightfallBrutalBrutalLandingCapsule'] @('NightfallPod')
)
if (@($nightfallCargo | Where-Object Id -eq 'ItemWaterPacket').Count -ne 8 -or
    @($nightfallCargo | Where-Object Id -eq 'ItemActiveVent').Count -ne 1 -or
    ($nightfallCargo | Where-Object { $_.Id -match 'Cereal|SeedBag' }) -or
    ($nightfallCargo | Where-Object Id -eq 'ItemSteelFrames').Quantity.Value -ne '30' -or
    (($nightfallCargo | Where-Object Id -eq 'ItemSteelSheets').Quantity.Value | Measure-Object -Sum).Sum -ne 60) {
    throw 'Nightfall must keep its original Brutal Brutal crate and water-only capsule.'
}
$hydroponics = $spawnDefinitions['MillerTideHydroponicsSupplies'].DynamicThing
$expectedHydroponics = $spawnDefinitions['HydroponicsSuppliesVulcan'].DynamicThing.CloneNode($true)
$expectedHydroponics.SelectNodes('Item[@Id="SeedBag_Switchgrass"]')[1].SetAttribute('Id','SeedBag_Soybean')
if ($hydroponics.OuterXml -ne $expectedHydroponics.OuterXml -or $hydroponics.SelectNodes('Item | Spawn').Count -ne 10) {
    throw 'Keep the green crate intact except for replacing one Switchgrass bag with five Soybean seeds.'
}
foreach ($landerId in 'MillerTideLander','MillerTideCommunityLander') {
    $delivery = $spawnDefinitions[$landerId].SelectSingleNode('DynamicThing[@Id="LanderMkII"]')
    $community = $landerId -eq 'MillerTideCommunityLander'
    $supplies = if ($community) { 'MillerTideCommunityConstructionSupplies' } else { 'MillerTideConstructionSupplies' }
    $expectedIds = 'OxygenTankInsulated', $supplies, 'MillerTideElectricalSupplies', 'MillerTideAirlockSupplies',
        'AtmosphericsSuppliesVulcan', 'MillerTideSurvivalSupplies', 'MillerTideHydroponicsSupplies'
    if (!$delivery.SelectSingleNode('SpawnPosition[@Rule="Radial"]') -or ($delivery.Spawn.Id -join ',') -ne ($expectedIds -join ',')) {
        throw "$landerId must carry one oxygen tank and six crates."
    }
    $cargo = @(Get-StartingCargo $delivery @($landerId))
    $steelFrames = ($cargo | Where-Object Id -eq 'ItemSteelFrames' | ForEach-Object { [int]$_.Quantity.Value } | Measure-Object -Sum).Sum
    $steelSheets = ($cargo | Where-Object Id -eq 'ItemSteelSheets' | ForEach-Object { [int]$_.Quantity.Value } | Measure-Object -Sum).Sum
    $water = @($cargo | Where-Object { $_.Gas.Type -contains 'Water' })
    $turbines = @($cargo | Where-Object Id -eq 'ItemKitUprightWindTurbine')
    if ($turbines.Count -ne 2 -or ($turbines | Where-Object { $_.Quantity.Value -ne '3' }) -or
        ($cargo | Where-Object Id -like 'ItemKitSolarPanel*')) {
        throw "$landerId must have two stacks of three upright wind turbines and zero solar panels."
    }
    if ($steelFrames -ne 60 -or $steelSheets -ne 150 -or $water.Count -ne 1 -or $water[0].Id -ne 'ItemLiquidCanisterEmpty' -or
        $water[0].Gas.Litres -ne '12' -or ($cargo | Where-Object { $_.Gas.Type -contains 'LiquidNitrogen' }) -or
        @($cargo | Where-Object Id -eq 'ItemKitAutolathe').Count -ne [int]$community -or
        @($cargo | Where-Object { $_.Id -eq 'ItemIronSheets' -and $_.Quantity.Value -eq '2' }).Count -ne [int]$community) {
        throw "Check the total steel, water, coolant and printer supplies on $landerId."
    }
}
foreach ($event in $brutalStart.SelectNodes('Spawn[@Event="NewWorld" or @Event="NewPlayer" or @Event="NewPlayerKit"]')) {
    $spawn = $event.GetAttribute('Id')
    if ($spawn -eq 'MillerTideBrutalLandingCapsule') {
        $cargo = @(Get-StartingCargo $spawnDefinitions[$spawn] @($spawn))
        if (@($cargo | Where-Object Id -eq 'ItemCerealBarBag').Count -ne 1 -or
            @($cargo | Where-Object Id -eq 'ItemCerealBar').Count -ne 6) {
            throw 'Each Brutal arrival capsule must contain one standard bag of six cereal bars.'
        }
        continue
    }
    Assert-ExcludedStartingItems $spawnDefinitions[$spawn] @('MillerTideBrutal', $spawn) 'starts-with(@Id, "ItemCerealBar")'
}

$starterLathe = $nativeSpawns | Where-Object Id -eq 'MillerTideStarterAutolathe'
if (!$starterLathe -or $starterLathe.Structures.Count -ne 1 -or $starterLathe.Structures[0].PrefabId -ne 'StructureAutolathe' -or
    $starterLathe.Structures[0].SpawnPositionData.SpawnPositionRule -ne 'Explicit' -or
    $starterLathe.Structures[0].Actions.Count -ne 1 -or $starterLathe.Structures[0].Actions[0].Index -ne 1 -or
    $crate.SelectSingleNode('.//Item[@Id="ItemKitAutolathe"]') -or
    !$crate.SelectSingleNode('Item[@Id="ItemPlasticSheets"]/Quantity[number(@Value) >= 2]') -or
    !$startXml.SelectSingleNode('/GameData/Spawn[@Id="MillerTideElectricalSupplies"]/DynamicThing/Item[@Id="ItemCableCoil"]/Quantity[number(@Value) >= 2]')) {
    throw 'The Normal start must replace its loose autolathe kit with one prewelded printer and provide the remaining construction materials.'
}

$battery = $startXml.SelectSingleNode('/GameData/Spawn[@Id="MillerTideElectricalSupplies"]/DynamicThing/Item[@Id="CardboardBox"][Name[@Key="MillerTideStationBatterySupplies"]]')
if (!$battery -or !$battery.SelectSingleNode('Item[@Id="ItemKitBattery"]') -or
    [int]$battery.SelectSingleNode('Item[@Id="ItemSteelSheets"]/Quantity/@Value').Value -lt 2 -or
    !$startXml.SelectSingleNode('/GameData/Spawn[@Id="MillerTideLander"]/DynamicThing/Spawn[@Id="MillerTideElectricalSupplies"]')) {
    throw 'The Normal lander must include a station battery and at least two steel sheets in the electrical crate.'
}

$lander = $startXml.SelectSingleNode('/GameData/Spawn[@Id="MillerTideLander"]/DynamicThing')
$airlock = $startXml.SelectSingleNode('/GameData/Spawn[@Id="MillerTideAirlockSupplies"]/DynamicThing[@Id="CrateMkII"]')
if (!$lander.SelectSingleNode('Spawn[@Id="MillerTideAirlockSupplies"]') -or
    $lander.SelectSingleNode('Spawn[@Id="AdvancedAirlockSuppliesVulcan"]') -or
    !$airlock -or $airlock.SelectNodes('Item').Count -ne 10 -or
    $airlock.SelectSingleNode('Item[@Id="ItemKitDoor"]') -or
    !$airlock.SelectSingleNode('Item[@Id="ItemKitAirlock"]/Quantity[@Value="2"]') -or
    !$airlock.SelectSingleNode('Item[@Id="ItemSteelSheets"]/Quantity[@Value="4"]') -or
    !$airlock.SelectSingleNode('Item[@Id="ItemPlasticSheets"]/Quantity[@Value="4"]') -or
    !$airlock.SelectSingleNode('Item[@Id="CircuitboardAdvAirlockControl"]')) {
    throw 'The Normal lander must include two native airlock kits, their build materials, and the advanced airlock controller in a single crate.'
}

$dawn = $worldNode.CelestialConstants.TimeOffset
if ($dawn.GetAttribute('Minutes') -ne '12' -or $dawn.GetAttribute('Seconds') -ne '49') {
    throw 'Preserve the dawn reference for saved orbital clocks. WorldStart sets the phase for new worlds.'
}

$oreDefinitions = @{}
foreach ($vein in $veins) {
    if ($vein.Id -notlike 'MillerTide*' -or !$vein.IsValid() -or $oreDefinitions.ContainsKey($vein.Id)) {
        throw "Invalid or duplicate Miller's Tide vein $($vein.Id)."
    }
    $oreDefinitions[$vein.Id] = $vein
}
foreach ($group in $minables) {
    foreach ($vein in $group.VeinData) {
        if (!$oreDefinitions.ContainsKey($vein.Id)) { throw "Unresolved custom vein $($vein.Id)." }
    }
}
foreach ($group in $world.MinablesData) {
    if ($group.Id -notin $minables.Id) { throw "Unresolved custom mineables group $($group.Id)." }
}
foreach ($group in $world.DeepMinablesData) {
    if ($group.Id -notin $deepMinables.Id) { throw "Unresolved custom deep mineables group $($group.Id)." }
}
$geographicRegionSet = $world.GeographicRegionData.RegionSet
$deepRegionSet = $world.DeepMinablesRegionData.RegionSet
$deepRegions = $world.RegionSets | Where-Object { $_.Id -eq $deepRegionSet.Id }
if (!$geographicRegionSet -or !$deepRegionSet -or $geographicRegionSet.Id -ne $deepRegionSet.Id -or
    !$deepRegions -or !$deepRegions.IsValid()) {
    throw 'The deep-miner cartridge and deposits must resolve the same declared region texture.'
}
$mappedRegions = @($world.DeepMinablesData | ForEach-Object {
    if ($_.Conditions.Count -ne 1) { throw "Deep mining profile $($_.Id) must select one survey region." }
    $_.Conditions[0].Id
} | Sort-Object)
if ($mappedRegions.Count -ne $deepRegions.Regions.Count -or
    (Compare-Object $mappedRegions @($deepRegions.Regions.Id | Sort-Object)) -or
    ($deepRegions.Regions | Where-Object { !$_.Name })) {
    throw 'Each named survey region must resolve exactly one custom deep deposit profile.'
}

$activeVeinIds = @($oresXml.SelectNodes('/GameData/Minables/OreVein/@Id').Value | Sort-Object -Unique)
$activeVeins = @($oresXml.GameData.OreVein | Where-Object { $_.Id -in $activeVeinIds })
$retiredVeins = @($oresXml.GameData.OreVein | Where-Object { $_.Id -notin $activeVeinIds })
$allowedOres = 'Iron', 'Copper', 'Silicon', 'Gold', 'Nickel', 'Lead', 'Silver', 'Cobalt', 'Uranium'
$asteroidVeinIds = @($allowedOres | ForEach-Object { "MillerTideAsteroid$_" } | Sort-Object)
$iceSource = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../runtime/TideAsteroidIce.Generated.cs') -Raw
$iceIds = @([regex]::Matches($iceSource, '\["(MillerTideAsteroid[A-Za-z0-9]+)"\] = new\(') |
    ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
if ($iceIds.Count -ne 69) { throw 'Incomplete asteroid ice catalog.' }
$asteroidVeinIds += $iceIds
$iceTypes = 'Ice','Oxite','Volatiles','Nitrice'
$orbitalLayout = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../runtime/TideAsteroidLayout.Generated.cs') -Raw
$lunarLayout = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../runtime/TideLunarLayout.Generated.cs') -Raw
$lunarIds = @([regex]::Matches($lunarLayout, '"(MillerTide[A-Za-z0-9]+)"') | ForEach-Object { $_.Groups[1].Value })
$permanentLunarIds = @($asteroidVeinIds | Where-Object { $_ -ne 'MillerTideAsteroidCobalt' }) + 'MillerTideLunarCoal'
if ($lunarIds.Count -ne 2524 -or @($lunarIds | Where-Object { $_ -eq 'MillerTideLunarCoal' }).Count -ne 176 -or
    ($lunarIds | Where-Object { $_ -notin $permanentLunarIds }) -or
    $orbitalLayout.Contains('"MillerTideLunarCoal"') -or !$orbitalLayout.Contains('"MillerTideAsteroidCobalt"') -or
    !($orbitalDeep | Where-Object { $_.ReagentAction.Cobalt -gt 0 })) {
    throw 'Permanent lunar seams must use coal while hand-mined and deep orbital cobalt remain available.'
}
$siteIds = @([regex]::Matches($orbitalLayout, '"(?<id>MillerTideOrbit[A-Za-z]+)"') |
    ForEach-Object { $_.Groups['id'].Value })
if ($siteIds.Count -ne 48 -or @($siteIds | Sort-Object -Unique).Count -ne 48 -or
    $orbitalDeep.Count -ne 48 -or (Compare-Object $siteIds @($orbitalDeep.Id)) -or
    ($orbitalDeep | Where-Object { !$_.IsValid() -or $_.Id -in $deepMinables.Id })) {
    throw 'Each asteroid needs one unique deep mining profile outside the planetary basins.'
}
foreach ($profile in $orbitalDeepXml.GameData.DeepMinables) {
    $mix = $profile.ReagentMix
    $fractions = @($mix.Attributes | ForEach-Object { [double]$_.Value })
    if ($fractions.Count -lt 3 -or $fractions.Count -gt 5 -or
        ($mix.Attributes | Where-Object LocalName -NotIn $allowedOres) -or
        @($fractions | Where-Object { $_ -le 0 }).Count -or
        [Math]::Abs(($fractions | Measure-Object -Sum).Sum - 1) -gt 0.00001 -or
        $profile.Quantity.Min -ne '10' -or $profile.Quantity.Max -ne '12' -or
        $profile.Time.Min -ne '100' -or $profile.Time.Max -ne '120') {
        throw "Invalid orbital ore mix or mining rate in $($profile.Id)."
    }
}
$orbitalVeinIds = @([regex]::Matches($orbitalLayout, '"(?<id>MillerTideAsteroid[A-Za-z0-9]+)"') |
    ForEach-Object { $_.Groups['id'].Value } | Sort-Object -Unique)
if ($asteroidVeins.Count -ne $asteroidVeinIds.Count -or
    (Compare-Object $asteroidVeinIds @($asteroidVeins.Id | Sort-Object)) -or
    (Compare-Object $asteroidVeinIds $orbitalVeinIds) -or
    ($asteroidVeins | Where-Object { !$_.IsValid() }) -or
    ($asteroidOresXml.GameData.OreVein | Where-Object { $_.Weight -ne '0' -or
        ($_.Id -in $iceIds -and $_.Type -notin $iceTypes) -or
        ($_.Id -notin $iceIds -and ($_.Type -notin $allowedOres -or $_.Id -ne ('MillerTideAsteroid' + $_.Type))) }) -or
    ($asteroidOresXml.SelectNodes('/GameData/Minables | /GameData/DeepMinables').Count -ne 0)) {
    throw 'The physical asteroid layout must match its metal and ice veins without registering surface groups.'
}
$legacyVeinTypes = @{
    MillerTideShoreCoal = 'Coal'
    MillerTideShoreWater = 'Ice'
    MillerTideShoreOxite = 'Oxite'
    MillerTideShoreVolatiles = 'Volatiles'
    MillerTideShoreNitrice = 'Nitrice'
    MillerTideShelfCoal = 'Coal'
    MillerTideShelfCobalt = 'Gold'
}
if ($activeVeins.Count -ne 12 -or $retiredVeins.Count -ne $legacyVeinTypes.Count -or
    ($activeVeins | Where-Object { $_.Type -notin $allowedOres -or $_.Type -eq 'Cobalt' })) {
    throw 'Only the 12 active metal veins may generate on the planet.'
}
foreach ($vein in $retiredVeins) {
    if ($vein.Type -cne $legacyVeinTypes[$vein.Id] -or $vein.Weight -ne '0' -or
        [int]$vein.MinDropQuantity -le 0 -or [int]$vein.MaxDropQuantity -le [int]$vein.MinDropQuantity) {
        throw "Retired vein $($vein.Id) must retain its renderable ore type and drops with zero generation weight."
    }
}
$stockDropRanges = @{
    Ice = 15, 20; Oxite = 15, 20; Volatiles = 15, 20; Nitrice = 15, 16
    Iron = 3, 6; Silicon = 3, 6; Copper = 3, 5; Cobalt = 3, 5; Gold = 2, 4
    Nickel = 5, 10; Silver = 5, 10; Lead = 5, 10; Uranium = 2, 3
}
foreach ($vein in @($veins | Where-Object { $_.Id -in $activeVeinIds -or $_.Id -eq 'MillerTideShelfCobalt' }) + $asteroidVeins) {
    $range = $stockDropRanges[[string]$vein.Type]
    if ($vein.Id -in $iceIds -and $vein.Id -ne ('MillerTideAsteroid' + $vein.Type)) { $range = 3, 6 }
    if (!$range -or $vein.MinDropQuantity -ne $range[0] -or $vein.MaxDropQuantity -ne $range[1]) {
        throw "Unexpected stock-calibrated drop quantity for $($vein.Id)."
    }
}
foreach ($profile in $oresXml.SelectNodes('/GameData/DeepMinables')) {
    if (!$profile.SelectSingleNode('Quantity[@Min="10"][@Max="12"]') -or
        !$profile.SelectSingleNode('Time[@Min="100"][@Max="120"]')) {
        throw "Unexpected stock-calibrated Deep Miner throughput for $($profile.Id)."
    }
}
$basins = @{
    Iron     = @{ Cobalt = 0.05; Ores = 'Iron', 'Silicon', 'Copper' }
    Sulphide = @{ Cobalt = 0.10; Ores = 'Copper', 'Nickel' }
    Dense    = @{ Cobalt = 0.15; Ores = 'Lead', 'Silver', 'Gold', 'Uranium' }
    Cobalt   = @{ Cobalt = 0.60; Ores = @('Nickel') }
}
if ($deepMinables.Count -ne $basins.Count -or $mappedRegions.Count -ne $basins.Count) {
    throw 'Expected four deep mining basins.'
}
foreach ($basin in $basins.Keys) {
    $profileId = "MillerTide${basin}Beds"
    $region = @($world.DeepMinablesData | Where-Object Id -CEQ $profileId)
    $deposit = @($deepMinables | Where-Object Id -CEQ $profileId)
    if ($region.Count -ne 1 -or $region[0].Conditions[0].Id -cne "MillerTide${basin}Basin" -or
        $deposit.Count -ne 1 -or !$deposit[0].IsValid()) {
        throw "Missing or mismatched deep deposit for $basin Basin."
    }
    # Verify the mix Stationeers deserialized, including the absence of other regions' metals.
    $mix = $deposit[0].ReagentAction
    $expected = $basins[$basin].Ores + 'Cobalt'
    $attributes = $oresXml.SelectSingleNode("/GameData/DeepMinables[@Id='$profileId']/ReagentMix").Attributes
    if (!$attributes -or (Compare-Object $expected @($attributes.LocalName)) -or
        $mix.Cobalt -ne $basins[$basin].Cobalt -or ($basin -ne 'Cobalt' -and $mix.Cobalt -gt 0.50)) {
        throw "Unexpected metals or cobalt fraction in $profileId."
    }
    $total = 0.0
    foreach ($ore in $allowedOres) {
        $value = $mix.$ore
        if (![double]::IsFinite($value) -or ($ore -in $expected -and $value -le 0) -or
            ($ore -notin $expected -and $value -ne 0)) {
            throw "Unexpected $ore fraction in $profileId."
        }
        $total += $value
    }
    if ([Math]::Abs($total - 1) -gt 0.00001) { throw "$profileId does not total 100 percent." }
}

foreach ($path in $worldNode.SelectNodes('.//@Path').Value) {
    if (!(Test-Path -LiteralPath (Join-Path $mod $path))) { throw "Missing world asset $path." }
}
foreach ($key in $worldNode.SelectNodes('.//@Key').Value + $orbitXml.SelectNodes('.//@Key').Value + $startXml.SelectNodes('.//@Key').Value) {
    if ($key -notlike 'MillerTide*') { continue }
    if ($key -notin $english.Language.Interface.Record.Key) { throw "Missing English localization $key." }
}

$gas = $worldNode.GlobalAtmosphere.Gas.Gas
$composition = @{}
$moles = 0d
foreach ($species in $gas) {
    $quantity = [decimal]::Parse($species.Quantity, [Globalization.CultureInfo]::InvariantCulture)
    $composition.Add($species.Type, $quantity)
    $moles += $quantity
}
$o2 = $composition['Oxygen']
if ($composition.Count -ne 7 -or $moles -ne 297.92d -or
    $composition['Nitrogen'] / $moles -ne 0.9255d -or
    $o2 / $moles -ne 0.02d -or $composition['Steam'] / $moles -ne 0.002d -or
    $composition['HydrochloricAcid'] / $moles -ne 0.005d -or
    $composition['Ozone'] / $moles -ne 0.0075d -or
    $composition['CarbonDioxide'] / $moles -ne 0.03d -or
    $composition['Pollutant'] / $moles -ne 0.01d) {
    throw 'The starting atmosphere must contain 92.55% nitrogen, 2% oxygen, 0.2% steam, 0.5% hydrochloric acid, 0.75% ozone, 3% carbon dioxide and 1% pollutant at the intended density.'
}
$keys = @($worldNode.GlobalAtmosphere.Temperature.Key)
$angles = @($keys | ForEach-Object { [double]$_.Time })
$temperatures = @($keys | ForEach-Object { [double]$_.Value })
if (($angles -join ',') -ne '0,45,135,180' -or ($temperatures -join ',') -ne '423.15,423.15,283.15,283.15') {
    throw 'The 150 °C to 10 °C temperature transition must span 90 degrees centered on the horizon.'
}
if ($keys.Where({ [double]$_.InTangent -ne 0 -or [double]$_.OutTangent -ne 0 }).Count -ne 0) {
    throw 'Temperature curve tangents must preserve the day and night plateaus.'
}
foreach ($kelvin in $temperatures | Select-Object -Unique) {
    $pressure = 8.314462618 * $kelvin / 8000
    if ($moles * $pressure -lt 86 -or $moles * $pressure -gt 132 -or $o2 * $pressure -lt 1.75 -or $o2 * $pressure -gt 2.63) {
        throw "The outdoor atmosphere falls outside design pressure limits at $kelvin K."
    }
}

# Compare with a stock survival map from this installation. Keep Miller's own node IDs for saved routes.
$assets = Join-Path $StationeersPath 'rocketstation_Data/StreamingAssets'
[xml]$marsXml = Get-Content -LiteralPath (Join-Path $assets 'Worlds/Mars2/Mars2.xml') -Raw
[xml]$routesXml = Get-Content -LiteralPath (Join-Path $assets 'Data/rocketlocations.xml') -Raw
$mars = $marsXml.GameData.WorldSettings.World
$stockChart = $routesXml.SelectSingleNode("/GameData/SpaceMap[@Id='$($mars.SpaceMap.Id)']")
$worldSize = [int]$worldNode.TerrainSettings.WorldSize
if (!$stockChart -or $worldSize -ne 4096 -or $worldSize -ne [int]$mars.TerrainSettings.WorldSize) {
    throw "Miller's Tide and stock Mars must use the same 4096 m world size and have a rocket chart."
}
foreach ($path in '@OrbitDistance', 'Entry/@IsCharted', 'Entry/Deploy/@Type', 'LowOrbitHub/@IsCharted') {
    $expected = $stockChart.SelectNodes($path)
    $actual = $rocketChart.SelectNodes($path)
    if ($expected.Count -ne 1 -or $actual.Count -ne 1 -or $expected[0].Value -cne $actual[0].Value) {
        throw "Low Orbit chart differs from stock Mars at $path."
    }
}
# Miller's chart has Endurance to the left. Mars' leftward panel can cover it.
# Preserve the standard orbit and hub coordinates while growing mounts above Miller.
$hubDisplay = $rocketChart.SelectSingleNode('LowOrbitHub/MapDisplay')
if ($hubDisplay.X -ne $rocketChart.Entry.MapDisplay.X -or $hubDisplay.Y -ne $rocketChart.Entry.MapDisplay.Y -or
    !$hubDisplay.SelectSingleNode("DynamicPanel[@Orientation='2' and @Offset='64' and @Grow='true']") -or
    $rocketChart.Entry.MapDisplay.DynamicPanel.Orientation -ne '0') {
    throw 'Keep the Low Orbit mounts above Miller and surface mounts below, clear of Endurance.'
}
[xml]$factoryXml = Get-Content -LiteralPath (Join-Path $assets 'Data/rocketmanufactory.xml') -Raw
foreach ($kit in 'ItemKitLaunchMountOrbital', 'ItemKitOrbitalLaunchMountPayload') {
    if (!$factoryXml.SelectSingleNode("/GameData/RocketManufactoryRecipes/RecipeData[PrefabName='$kit']/Recipe")) {
        throw "Missing stock orbital mount recipe for $kit."
    }
}

# Ask the installed game for its unpatched bounds. The higher lunar flight ceiling is for movement only.
$previousSize = [TerrainSystem.VoxelConstants]::Size
try {
    [TerrainSystem.VoxelConstants]::SetWorldSizeOffset($worldSize)
    $nativeOrbit = [Objects.Rockets.Rocket]::LowOrbitPlayableBounds
} finally {
    [TerrainSystem.VoxelConstants]::SetWorldSizeOffset($previousSize)
}
$fields = [regex]::Matches($orbitalLayout, 'new Bounds\(new Vector3\(([^)]+)\), new Vector3\(([^)]+)\)\)')
if ($fields.Count -ne 48) { throw 'Expected 48 generated asteroid bounds.' }
for ($i = 0; $i -lt $fields.Count; $i++) {
    $center = [double[]]$fields[$i].Groups[1].Value.Replace('f', '').Split(',')
    $size = [double[]]$fields[$i].Groups[2].Value.Replace('f', '').Split(',')
    for ($j = 0; $j -lt 3; $j++) {
        $axis = ('x', 'y', 'z')[$j]
        if ($size[$j] -le 0 -or $center[$j] - $size[$j] / 2 -lt $nativeOrbit.min.$axis -or
            $center[$j] + $size[$j] / 2 -gt $nativeOrbit.max.$axis) {
            throw "Asteroid $($siteIds[$i]) falls outside native Low Orbit on the $axis axis."
        }
    }
}
Write-Host "Verified stock Low Orbit hub, deployment, recipes and $($fields.Count) asteroid bounds in a $worldSize m world."
Write-Host "Verified Stationeers XML, asset paths and atmosphere for Miller's Tide ($($activeVeins.Count) active veins, $($retiredVeins.Count) retired veins, $($deepMinables.Count) planetary and $($orbitalDeep.Count) orbital deep profiles)."
