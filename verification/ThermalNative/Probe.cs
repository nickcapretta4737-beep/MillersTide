// Disposable offline BepInEx test. Never loaded by the release mod.
using System;
using System.IO;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using BepInEx;
using HarmonyLib;
using Objects;
using TerrainSystem;
using Unity.Collections;
using UnityEngine;

[BepInPlugin("local.millerstide.thermalcheck", "Thermal integration check", "1.0.0")]
internal sealed class ThermalCheck : BaseUnityPlugin
{
    private void Awake()
    {
        var args = Environment.GetCommandLineArgs();
        int start = Array.IndexOf(args, "-tide-thermal-check");
        string root = Path.GetDirectoryName(Application.dataPath);
        if (!Application.isBatchMode || start < 0 || !File.Exists(Path.Combine(root, "isolated-lunar-test.txt"))) return;
        string tag = args[start + 1], order = args[start + 2];
        if (tag is not ("7b53d28" or "83cdc93" or "standalone" or "baseline") ||
            order is not ("thermal" or "miller")) return;
        string log = Path.Combine(root, $"heat-{tag}-{order}.txt");
        File.WriteAllText(log, $"Checking {tag}, {order} first\n");
        try
        {
            bool baseline = tag == "baseline";
            bool withThermo = tag is "7b53d28" or "83cdc93";
            var tide = Assembly.LoadFrom(Path.Combine(root, baseline ? "Baseline031.dll" : "MillersTide.dll"));
            IDisposable Install(string name) => (IDisposable)Activator.CreateInstance(tide.GetType("MillersTide." + name, true), true);
            var hooks = new Harmony("StructureThermodynamicsOverhaul");
            Assembly LoadThermo()
            {
                var plugin = Assembly.LoadFrom(Path.Combine(root, $"Thermo-{tag}.dll"));
                var type = plugin.GetType("StructureThermodynamicsOverhaul.scripts.StructureThermodynamicsOverhaul", true);
                hooks.CreateClassProcessor(type).Patch();
                return plugin;
            }
            var sto = withThermo && order == "thermal" ? LoadThermo() : null;
            using var wind = Install("TideWind");
            if (withThermo) sto ??= LoadThermo();
            AccessTools.Field(typeof(WorldSetting), "<Current>k__BackingField").SetValue(null,
                new WorldSetting { Id = "MillerTide", Data = new WorldSettingData { Gravity = -9.81f } });
            AccessTools.Field(typeof(GameManager), "_gameState").SetValue(null, GameState.Running);
            AccessTools.Field(typeof(GameManager), "<IsBatchMode>k__BackingField").SetValue(null, true);
            NetworkManager.NetworkRole = NetworkRole.Server;
            using var compatibility = baseline ? null : Install("TideThermalCompatibility");
            if (withThermo) RoomCheck.Run(sto, tide, log);
            if (withThermo && order == "miller")
            {
                AccessTools.Method(tide.GetType("MillersTide.TideLunarSite", true), "SelectLayout")
                    .Invoke(null, new object[] { true });
                hooks.Patch(AccessTools.DeclaredConstructor(typeof(LoadTerrainJob),
                    new[] { typeof(string), typeof(ReadonlyVoxelOctree) }),
                    prefix: new HarmonyMethod(tide.GetType("MillersTide.TideLunarLayoutLoader", true), "SelectTile"));
            }
            WindCheck(wind, log, baseline);
            hooks.UnpatchSelf();
            File.AppendAllText(log, "PASS complete\n");
        }
        catch (Exception e) { File.AppendAllText(log, $"FAIL {e}\n"); }
        finally { Application.Quit(); }
    }

    private static void WindCheck(IDisposable wind, string log, bool baseline)
    {
        var type = wind.GetType();
        var world = new GridController();
        AccessTools.Field(typeof(GridController), "World").SetValue(null, world);
        AccessTools.Field(typeof(RoomController), "World").SetValue(null, world.RoomController);
        AccessTools.Field(typeof(GridController), "<IsWorld>k__BackingField").SetValue(world, true);
        VoxelConstants.SetWorldSizeOffset(4096);
        var oct = new OctTreeCluster(4096);
        VoxelTerrain.ReadOnlyOctree = oct;
        VoxelTerrain.SetMaxDepth(oct);
        using (var scratch = new NativeArray<byte>(LoadTerrainWorker.WORKING_ARRAY_SIZE, Allocator.Persistent, NativeArrayOptions.UninitializedMemory))
        {
            for (int i = 0; i < oct.Octrees.Length; ++i)
            {
                var job = new LoadTerrainJob(Path.Combine(Path.GetDirectoryName(log), "WindTerrain", $"Terrain{i}.dat"), oct.Octrees[i]);
                job.DoWork(scratch);
            }
        }
        GameObject Create(string name)
        {
            var obj = new GameObject(name);
            obj.SetActive(false);
            return obj;
        }
        var holder = Create("Test terrain");
        VoxelTerrain.Instance = holder.AddComponent<VoxelTerrain>();
        VoxelTerrain.Octree = new VoxelOctree(oct);
        VoxelTerrain.Octree.PrepareOctree();
        var track = AccessTools.Method(type, "TrackTurbine");
        WindTurbineGenerator Make(int id)
        {
            var obj = Create("Turbine " + id);
            obj.transform.position = new Vector3(id * 12 + 1, 31, 5);
            WindTurbineGenerator device = id == 1 ? obj.AddComponent<WindTurbineGenerator>() : obj.AddComponent<LargeWindTurbineGenerator>();
            device.ThingTransform = obj.transform;
            device.Position = obj.transform.position;
            device.BuildStates = new() { new BuildState() };
            AccessTools.Field(typeof(Structure), "_currentBuildState").SetValue(device, 0);
            AccessTools.Field(typeof(Thing), "_referenceId").SetValue(device, (long)id);
            AccessTools.Field(typeof(WindTurbineGenerator), "bladesTransform").SetValue(device, obj.transform);
            track.Invoke(null, new object[] {device});
            return device;
        }
        var small = Make(1);
        var large = Make(2);
        var bank = new CableNetwork();
        var other = new CableNetwork();
        var cable = Create("Bank cable").AddComponent<Cable>();
        AccessTools.Field(typeof(Cable), "_cableNetwork").SetValue(cable, bank);
        foreach (var turbine in new[] { small, large })
            AccessTools.Field(typeof(WindTurbineGenerator), "<PowerCable>k__BackingField").SetValue(turbine, cable);
        AccessTools.Field(type, "dailyDownwind").SetValue(null, Vector3.right);
        void Air(double temp, double mol)
        {
            var air = new Atmosphere { Mode = AtmosphereHelper.AtmosphereMode.Global,
                Volume = Chemistry.GridVolume, GasMixture = GasMixtureHelper.Create() };
            if (mol > 0) air.GasMixture.Nitrogen.AddAtTemperature(new TemperatureKelvin(temp), new MoleQuantity(mol));
            air.GasMixture.SetReadOnly(true);
            AccessTools.Field(typeof(PlanetaryAtmosphereSimulation), "_readOnlyGlobal").SetValue(null, air);
        }
        void Expect(float speed, float a, float b)
        {
            AccessTools.Field(type, "surfaceWindSpeed").SetValue(null, speed);
            AccessTools.Field(type, "dryWindSpeed").SetValue(null, speed);
            AccessTools.Field(type, "nextAirflowRefresh").SetValue(wind, 0f);
            AccessTools.Method(type, "RefreshOutdoorAir").Invoke(wind, null);
            float first = small.CalculateGenerationRate(), second = large.CalculateGenerationRate();
            if (!float.IsFinite(first + second) || Mathf.Abs(first-a) > .01f || Mathf.Abs(second-b) > .01f)
                throw new Exception($"Outdoor generation at {speed} m/s: {first}/{second} W, expected {a}/{b} W. Rotor pressure {small.GetWorldAtmospherePressure()}");
            if (small.GetGeneratedPower(other) != 0 || large.GetGeneratedPower(null) != 0 ||
                small.GetGeneratedPower(bank) != first || large.GetGeneratedPower(bank) != second)
                throw new Exception("Generation not delivered to the connected cable network");
        }
        try
        {
            foreach (double kelvin in new[] {283.15, 300, 423.15})
            {
                Air(kelvin, 300);
                Expect(6, 350, 875);
                Expect(12, 500, 1000);
                Expect(16.8f, 700, 1400);
                Expect(36, 800, 16000);
            }
            Air(0, 0);
            Expect(60, 0, 0);
            File.AppendAllText(log, "PASS native upright and large wind generation in open air, three temperatures, clear/rain/gale, vacuum cutoff\n");
            File.AppendAllText(log, "PASS matching network gets rated output, unconnected and mismatched networks get zero\n");
            var belowMoon = new Vector3(-769, 31, -769);
            small.transform.position = small.Position = belowMoon;
            large.transform.position = large.Position = belowMoon + Vector3.right * 12;
            VoxelTerrain.Instance.OctreeRaycast(belowMoon, Vector3.up, out Vector3? hit);
            if (!hit.HasValue || hit.Value.y < 2000) throw new Exception($"Missing lunar layer at {belowMoon}, found {hit}");
            Air(300, 300);
            if (baseline)
            {
                Expect(12, 0, 0);
                File.AppendAllText(log, $"PASS reproduced 0 W on 0.3.1 beneath lunar terrain at {hit} without thermal mod\n");
            }
            else
            {
                Expect(12, 500, 1000);
                File.AppendAllText(log, $"PASS clear air beneath lunar terrain at {hit}, full output on both devices\n");
            }
        }
        finally { oct.Clear(); }
    }
}
