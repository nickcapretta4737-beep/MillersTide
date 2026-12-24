using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Pipes;
using BepInEx;
using HarmonyLib;
using Objects.Structures;
using TerrainSystem;
using TMPro;
using Unity.Collections;
using UnityEngine;

// Standalone probe in a disposable offline game/profile. Never included in the mod archive.
[BepInPlugin("local.millerstide.orbitcheck", "Orbit verification", "1.0.0")]
public class OrbitProbe : BaseUnityPlugin
{
    void Awake()
    {
        if (!Application.isBatchMode || !Environment.GetCommandLineArgs().Contains("-tide-orbit-test")) return;
        Debug.Log("ORBIT_TEST started");
        WorldManager.OnGameDataLoaded += Run;
        Invoke(nameof(Exit), 130f);
    }
    void Exit() => Application.Quit();

    static void Require(bool ok, string expected) { if(!ok) throw new Exception(expected); }
    static TextMeshProUGUI NewLabel() => new GameObject("Probe label").AddComponent<TextMeshProUGUI>();
    static T Instance<T>(string name) where T: Thing
    {
        var clone = UnityEngine.Object.Instantiate(Prefab.Find<T>(name));
        clone.ThingTransform = clone.transform;
        return clone;
    }

    void Run()
    {
        try
        {
            WorldSetting.SetCurrent(WorldSetting.Find("MillerTide"));
            if (GridController.World == null) GridController.InitializeWorldController();
            DifficultySetting.SetCurrent("Normal");
            Require(DifficultySetting.Current != null,"missing difficulty");
            var layout = AccessTools.TypeByName("MillersTide.TideAsteroidLayout");
            var lunarLayout = AccessTools.TypeByName("MillersTide.TideLunarLayout");
            var moon = AccessTools.TypeByName("MillersTide.TideLunarSite");
            var mining = AccessTools.TypeByName("MillersTide.TideAsteroidDeepMining");
            var sites = ((string Name,string ProfileId)[])AccessTools.Field(layout,"DeepSites").GetValue(null);
            var centers = (Vector3Int[])AccessTools.Field(layout,"Centers").GetValue(null);
            var field = (Bounds[])AccessTools.Field(layout,"Fields").GetValue(null);
            var tiles = (int[])AccessTools.Field(layout,"Tiles").GetValue(null);
            var old = (int[])AccessTools.Field(layout,"PreviousTileChecksums").GetValue(null);
            var bore = AccessTools.Method(mining,"FindBore");
            Require(sites.Length==48 && WorldSetting.Current.Data.DeepMinablesData.Count==4,"profiles");
            sites = sites.Concat(new[]{(Name:"Miller's Moon",ProfileId:"MillerTideLunarRegolith")}).ToArray();
            centers = centers.Concat(new[]{Vector3Int.RoundToInt((Vector3)AccessTools.Field(moon,"Center").GetValue(null))}).ToArray();
            field = field.Concat(new[]{(Bounds)AccessTools.Field(moon,"Terrain").GetValue(null)}).ToArray();
            Require(sites.All(s=>DataCollection.Get<DeepMinablesGenerationData>(s.ProfileId)?.IsValid()==true),"native data registration");
            var lunarMix = DataCollection.Get<DeepMinablesGenerationData>("MillerTideLunarRegolith").ReagentAction;
            Require(lunarMix.Hydrocarbon == .20 && lunarMix.Carbon == 0 && lunarMix.Cobalt == 0, "lunar regolith coal and cobalt");
            Require(sites.Take(48).Any(s => DataCollection.Get<DeepMinablesGenerationData>(s.ProfileId).ReagentAction.Cobalt > 0),
                "missing orbital deep cobalt");
            Debug.Log("ORBIT_TEST 48 asteroid profiles, lunar regolith and 4 planet basins registered");
            var path = Path.Combine(Path.GetDirectoryName(Application.dataPath),"mods","MillerTide","GameData","Worlds","MillerTide","Terrain");
            Require(Directory.Exists(path),"terrain folder "+path);
            VoxelConstants.SetWorldSizeOffset(4096);
            var oct = new OctTreeCluster(4096);
            VoxelTerrain.ReadOnlyOctree = oct;
            VoxelTerrain.SetMaxDepth(oct);
            using (var scratch = new NativeArray<byte>(LoadTerrainWorker.WORKING_ARRAY_SIZE, Allocator.Persistent, NativeArrayOptions.UninitializedMemory))
                for(int n=0;n<oct.Octrees.Length;n++) oct.Octrees[n].Deserialize(Path.Combine(path,$"Terrain{n}.dat"),scratch);
            VoxelTerrain.Octree = new VoxelOctree(oct);
            VoxelTerrain.Octree.PrepareOctree();
            var saved = oct.GetTerrainChecksums();
            foreach (int tile in (int[])AccessTools.Field(lunarLayout,"Tiles").GetValue(null)) saved[tile]=0;
            Require(VoxelTerrain.IsChecksumValid(saved),"pre-lunar checksum");
            for (int i=0;i<tiles.Length;i++) saved[tiles[i]]=old[i];
            Require(VoxelTerrain.IsChecksumValid(saved),"previous orbital checksum");
            saved[tiles[0]] ^= 1;
            Require(!VoxelTerrain.IsChecksumValid(saved),"unknown orbital checksum rejected");
            Debug.Log("ORBIT_TEST native 4096m terrain loaded, known migration accepted and unknown rejected");
            var ice = AccessTools.TypeByName("MillersTide.TideAsteroidIce");
            var iceIds = AccessTools.Method(ice,"DeepIds");
            var iceLabel = AccessTools.Method(ice,"Label");
            var catalog = (System.Collections.IDictionary)AccessTools.Field(ice,"Deposits").GetValue(null);
            Require(catalog.Count == 69, "ice count");
            var create = AccessTools.Method(ice,"CreateAt");
            var layoutPatches = ((Vector3Int Root, string Id, string Packed)[])AccessTools.Field(layout,"OrePatches").GetValue(null);
            const string coal = "MillerTideLunarCoal", cobalt = "MillerTideAsteroidCobalt";
            var lunarPatches = ((Vector3Int Root,string Id,string Packed)[])AccessTools.Field(lunarLayout,"OrePatches").GetValue(null);
            Require(lunarPatches.Count(p=>p.Id==coal)==176 && !lunarPatches.Any(p=>p.Id.Contains("Cobalt")) &&
                layoutPatches.Any(p=>p.Id==cobalt) && !layoutPatches.Any(p=>p.Id==coal), "lunar and orbital seam separation");
            var patches = layoutPatches.Concat(lunarPatches).Where(p => catalog.Contains(p.Id) || p.Id==coal || p.Id==cobalt).ToArray();
            var legacyRoot = lunarPatches.First(p=>p.Id==coal).Root;
            int tested = 0;
            foreach (string id in catalog.Keys)
            {
                var data = DataCollection.Get<VeinGenerationData>(id);
                var item = catalog[id];
                var name = (string)AccessTools.Field(item.GetType(),"PrefabName").GetValue(item);
                var prefab = Prefab.Find<Ice>(name);
                Require(data != null && data.IsValid() && prefab && patches.Any(p=>p.Id==id), id+" or prefab unavailable "+name);
                if (name.StartsWith("ItemPureIce")) Require(prefab is PureIce && prefab.SpawnContents.Count > 0 && prefab.SpawnContents[0].GetQuantity().ToDouble()>0, name+" missing content");
            }
            Debug.Log("ORBIT_TEST 69 ice definitions and stock prefabs available");
            var scan = Instance<DeepMinerCartridge>("CartridgeDeepMiner");
            scan.Tablet = Instance<Tablet>("ItemTablet");
            scan.PositionTextX ??= NewLabel();
            scan.PositionTextY ??= NewLabel();
            scan.PositionTextZ ??= NewLabel();
            scan.RegionText ??= NewLabel();
            scan.InfoText ??= NewLabel();
            var miners = new[]{Instance<DeepMiner>("StructureDeepMiner"), Instance<DeepMiner>("StructureCombustionDeepMiner")};
            var reset = AccessTools.Method(typeof(DeepMiner),"ResetSpawnTime");
            var deep = AccessTools.Field(typeof(DeepMiner),"_deepMinables");
            var bitField = AccessTools.Field(typeof(DeepMiner),"_drillBit");
            var reached = AccessTools.Field(typeof(DeepMiner),"_isReachedBedRock");
            var resize = AccessTools.Method(typeof(DeepMiner),"UpdateDrillShaftScale");
            var info = AccessTools.Method(typeof(DeepMiner),"GetInfoPanelOperationText");
            for(int i=0;i<sites.Length;i++)
            {
                var site = sites[i];
                var ids = i == 48 ? new[]{"MillerTideAsteroidIce","MillerTideAsteroidOxite","MillerTideAsteroidVolatiles"}
                    : (string[])iceIds.Invoke(null,new object[]{i});
                var iceNames = ids.Select(id => (string)iceLabel.Invoke(null,new object[]{ id })).ToArray();
                Require(iceNames.Length == 3 && iceNames.Distinct().Count()==3, "labels "+site.Name);
                var expected = DataCollection.Get<DeepMinablesGenerationData>(site.ProfileId);
                var p=centers[i];
                p.y=(int)Math.Ceiling(field[i].max.y)+1;
                while(p.y>centers[i].y && VoxelTerrain.GetDensityAtSize(p,2)<0.25f) p.y--;
                object[] args = {p,0};
                int found=(int)bore.Invoke(null,args);
                int core=(int)args[1];
                Require(found==i && core>field[i].min.y && core<p.y,site.Name+" invalid bore at "+p+" got "+found+" "+core);
                var tooltip = new StringBuilder();
                expected.ReagentAction.ToolTip(tooltip,0);
                scan.ThingTransformPosition = p + Vector3.up * 2;
                scan.Redraw();
                if(i==0) Debug.Log($"ORBIT_TEST scanner at {p}: {scan.RegionText.text} / {scan.InfoText.text}");
                Require(scan.RegionText.text.Contains(site.Name) && !string.IsNullOrWhiteSpace(scan.InfoText.text) && scan.InfoText.text.StartsWith(tooltip.ToString()) && iceNames.All(scan.InfoText.text.Contains),site.Name+" scanner output "+scan.RegionText.text+" / "+scan.InfoText.text);
                foreach(var miner in miners)
                {
                    miner.ThingTransformPosition = p;
                    reset.Invoke(miner,null);
                    Require(ReferenceEquals(expected,deep.GetValue(miner)),site.Name+" miner deposit");
                    var output=Instance<DirtyOre>("ItemDirtyOre");
                    output.CreatedReagentMixture ??=new Reagents.ReagentMixture();
                    ((DeepMinablesGenerationData)deep.GetValue(miner)).SetValues(output);
                    Require(output.Quantity>=10 && output.Quantity<=11,site.Name+" ore stack "+output.Quantity);
                    var batch=output.CentrifugeProcessUnit();
                    Require(Math.Abs(batch.TotalReagents-1d)<0.00001,site.Name+" total "+batch.TotalReagents);
                    foreach(var metal in new[]{"Iron","Nickel","Silicon","Copper","Gold","Silver","Lead","Cobalt","Uranium","Carbon","Hydrocarbon"})
                    {
                        double share=(double)AccessTools.Field(typeof(Reagents.ReagentAction),metal).GetValue(expected.ReagentAction);
                        double actual=((Reagents.Reagent)AccessTools.Field(typeof(Reagents.ReagentMixture),metal).GetValue(batch)).Quantity;
                        Require(Math.Abs(share-actual)<0.00001,site.Name+" "+metal+" got "+actual+" expected "+share);
                    }
                    Transform bit = (Transform)bitField.GetValue(miner);
                    bit.position = new Vector3(p.x, core+0.45f,p.z);
                    reached.SetValue(miner,false);
                    resize.Invoke(miner,null);
                    Require((bool)reached.GetValue(miner) && Math.Abs(bit.position.y-core-0.5f)<0.01f,site.Name+" drill depth");
                    var label = (string)info.Invoke(miner,null);
                    Require(label.Contains(site.Name) && label.Contains(tooltip.ToString()) && iceNames.All(label.Contains),site.Name+" panel "+label);
                }
                Debug.Log($"ORBIT_TEST PASS {site.Name} at {p} depth {p.y-core}m both miners, cartridge and centrifuged Dirty Ore");
            }
            scan.ThingTransformPosition=new Vector3(0,2001,0);
            scan.Redraw();
            Require(string.IsNullOrEmpty(scan.InfoText.text),"Endurance must have no deposit");
            var point = new GameObject("Ice test slot").transform;
            point.position = new Vector3(0, 2000, 0);
            foreach (string id in catalog.Keys)
            {
                var item = catalog[id];
                var name = (string)AccessTools.Field(item.GetType(),"PrefabName").GetValue(item);
                var result = (Ice)create.Invoke(null, new object[]{id, point});
                Require(result && result.PrefabName==name && result.SpawnContents.Count>0, "bad drop "+id);
                result.SetQuantity(4);
                Require(result.Quantity==4, "stack size "+id);
                if(name=="ItemSpaceIce")
                {
                    var expected=(Objects.Rockets.Mining.DepositMaterialGasData)AccessTools.Field(item.GetType(),"mix").GetValue(item);
                    var src=expected.SpawnGases;
                    Require(src.Count>0 && result.SpawnContents.Count==src.Count && result.meltTemperature==expected.Temperature.ToFloat(), id+" wrong ice");
                    for(int j=0;j<src.Count;j++)
                        Require(src[j].Type==result.SpawnContents[j].Type && src[j].GetQuantity().ToDouble()==result.SpawnContents[j].GetQuantity().ToDouble(),id+" wrong gas");
                }
                tested++;
            }
            Debug.Log("ORBIT_TEST "+tested+" deep ice stacks created");
            var wave=AccessTools.TypeByName("MillersTide.WaveImpact");
            var check=AccessTools.Method(wave,"IsRocketHardware");
            int hardware=0;
            foreach(var part in Prefab.AllPrefabs.OfType<Structure>().Where(p=>System.Text.RegularExpressions.Regex.IsMatch(p.PrefabName,"Rocket|Fuselage|Umbilical|CrewModule|Launch|LandingPad|Payload|Avionics|^Structure(BatteryMedium|BatterySmall|CapsuleTank|CargoStorage|EngineMount|Fairing|GovernedGasEngine|PressureFed|PumpedLiquidEngine)")))
            {
                bool rocket=(bool)check.Invoke(null,new object[]{part,null});
                Require(rocket == (part.PrefabName!="StructureShuttleLandingPad"), "classification "+part.PrefabName);
                if(rocket) hardware++;
            }
            Require(hardware==109, "rocket inventory "+hardware);
            Debug.Log($"ORBIT_TEST {hardware} rocket structures recognized");
            int failures=0, nodes=0;
            foreach (var patch in patches)
            {
                var root = patch.Root;
                var origin = new Vector3Int(root.x & ~31,root.y & ~31,root.z & ~31);
                VeinCluster.Generate(origin);
                Require(Vein.TryGetVeinsAtPosition(root,out var veins),patch.Id+" not seeded");
                var vein=veins.Single(x=>x.VeinWorldPosition==root);
                var item=catalog[patch.Id];
                bool frozen = catalog.Contains(patch.Id);
                var expected = frozen ? (string)AccessTools.Field(item.GetType(),"PrefabName").GetValue(item)
                    : patch.Id==coal ? "ItemCoalOre" : "ItemCobaltOre";
                Require(vein.Data.Id==patch.Id,"wrong initial vein "+patch.Id);
                // Simulate one already loaded pre-update lunar vein. Exercise the
                // fallback drop and save its old data ID for the reload check below.
                if (root==legacyRoot)
                    AccessTools.Field(typeof(Vein), "Data").SetValue(vein, DataCollection.Get<VeinGenerationData>(cobalt));
                var offsets=Convert.FromBase64String(patch.Packed);
                for (int j=0; j<offsets.Length; j+=3)
                {
                    var voxel=Minable.WorldPositionInt(offsets[j],offsets[j+1],offsets[j+2],root);
                    Require(vein.HasActivePosition(voxel, out _),patch.Id+" missing voxel "+voxel);
                    nodes++;
                }
                bool active = vein.HasActivePosition(root, out _);
                bool mined = vein.TryMineServer(root, out Ore ore, point.position);
                if (!mined || !ore || ore.PrefabName!=expected || (frozen && (!(ore is Ice) || ore.SpawnContents.Count==0)))
                {
                    if (++failures<=10)
                        Debug.Log($"ORE_BAD {patch.Id} root={root} active={active} density={VoxelTerrain.GetDensityWorldSpace(root)} readonly={VoxelTerrain.GetReadonlyDensityWorldSpace(root)} data={vein.Data.Id} mined={mined} got={ore?.PrefabName} expected={expected}");
                    continue;
                }
                Require(ore.Quantity >= 3 && ore.Quantity <= (frozen ? 19 : 4), "invalid quantity "+patch.Id+" "+ore.Quantity);
                Require(!vein.TryMineServer(root,out _,point.position),"duplicate drop "+patch.Id);
            }
            Debug.Log($"ORBIT_TEST {nodes} voxels, {patches.Length-failures} native vein drops and depletion passed, {failures} failed");
            var spawn = AccessTools.Method(mining, "TrySpawnIce");
            foreach (var miner in miners)
            {
                var roll = new System.Random(1);
                Require(miner.ExportSlot != null && miner.ExportSlot.Location, "uninitialized export slot "+miner.PrefabName);
                Require((bool)spawn.Invoke(null, new object[]{miner,roll}) && miner.ExportSlot.Get() is Ice, "ice batch "+miner.PrefabName);
                Debug.Log("ORBIT_TEST ice in export slot "+miner.PrefabName);
            }
            Require(failures==0,"vein mining failures");
            using (var memory = new MemoryStream())
            {
                using(var writer = new BinaryWriter(memory, Encoding.UTF8, true)) Vein.SerializeSave(writer);
                memory.Position=0;
                VeinCluster.ClearAll();
                Vein.ClearAll();
                using(var reader = new BinaryReader(memory, Encoding.UTF8, true)) Vein.DeserializeSave(reader);
                foreach (var patch in patches)
                {
                    var root=patch.Root;
                    VeinCluster.Generate(new Vector3Int(root.x & ~31,root.y & ~31,root.z & ~31));
                    Require(Vein.TryGetVeinsAtPosition(root,out var veins),"missing on load "+patch.Id);
                    var restored=veins.Single(x=>x.VeinWorldPosition==root);
                    var offsets=Convert.FromBase64String(patch.Packed);
                    var neighbor=Minable.WorldPositionInt(offsets[3],offsets[4],offsets[5],root);
                    Require(restored.Data.Id==patch.Id && !restored.HasActivePosition(root,out _) &&
                        restored.HasActivePosition(neighbor,out _),"bad saved state "+patch.Id);
                    if(root==legacyRoot)
                        Require(restored.TryMineServer(neighbor,out Ore next,point.position) && next && next.PrefabName=="ItemCoalOre",
                            "legacy lunar seam failed to produce coal after reload");
                }
                Debug.Log($"ORBIT_TEST {patches.Length} mined outcrops preserved after native save and reload");
            }
            var touches=AccessTools.Method(wave,"TouchesSealedFrame");
            var frame=Instance<Frame>("StructureFrame");
            var state=AccessTools.Field(typeof(Structure),"_currentBuildState");
            state.SetValue(frame,frame.BuildStates.Count-1);
            var center=new Vector3(1,1,1);
            frame.ThingTransformPosition=center;
            var world=GridController.World;
            var grid=new WorldGrid(center);
            var cell=new Cell(grid.Value,world);
            Require(cell.Add(frame,grid.Value) && world.GridCells.TryAdd(grid.Value,cell) &&
                world.Get<Frame>(grid)==frame && !frame.CanAirPass,"sealed steel frame fixture");
            bool Protected(Vector3 p) => (bool)touches.Invoke(null,new object[]{p});
            for(int x=-1;x<=1;x++)
            for(int y=-1;y<=1;y++)
            for(int z=-1;z<=1;z++)
            {
                var sign=new Vector3(x,y,z);
                if (sign==Vector3.zero) continue;
                Require(Protected(center+sign*1.2f) && Protected(center+sign*1.25f) &&
                    !Protected(center+sign*1.30f),"outside wire "+sign);
            }
            state.SetValue(frame,0);
            Require(!Protected(new Vector3(2.2f,2,1)),"unwelded frame");
            Debug.Log("ORBIT_TEST native frame and grid, 26 outside directions and gaps passed");
            Debug.Log("ORBIT_TEST SUCCESS");
        }
        catch(Exception ex) {Debug.LogError("ORBIT_TEST FAILED "+ex);}
        finally { Application.Quit(); }
    }
}
