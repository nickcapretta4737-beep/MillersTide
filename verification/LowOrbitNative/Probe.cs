using System;
using System.IO;
using System.Linq;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.UI;
using BepInEx;
using HarmonyLib;
using UnityEngine;

// Loaded only alongside a mod in the throwaway offline profile. Never create a world.
[BepInPlugin("local.millerstide.orbitprobe", "Low Orbit integration checks", "1.0.0")]
public sealed class OrbitProbe : BaseUnityPlugin
{
    private void Awake()
    {
        if (!Application.isBatchMode || !Environment.GetCommandLineArgs().Contains("-tide-orbit-probe") ||
            !File.Exists(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "local-offline-probe.txt"))) return;
        Debug.Log("ORBIT_CHECK waiting for real Stationeers prefabs");
        WorldManager.OnGameDataLoaded += Check;
        Invoke(nameof(Quit), 95f);
    }

    private void Quit() => Application.Quit();

    private static void Require(bool valid, string reason)
    {
        if (!valid) throw new InvalidOperationException(reason);
    }

    private static void Select(string world)
    {
        WorldSetting.SetCurrent(WorldSetting.Find(world));
        Require(WorldManager.CurrentWorldId == world, "Missing " + world);
    }

    private static void Check()
    {
        try
        {
            var printer = Prefab.Find<RocketManufactory>("StructureRocketManufactory");
            var electronics = Prefab.Find<ElectronicsPrinter>("StructureElectronicsPrinter");
            var build = AccessTools.Field(typeof(Structure), "_currentBuildState");
            build.SetValue(printer, printer.BuildStates.Count - 1);
            build.SetValue(electronics, electronics.BuildStates.Count - 1);
            Select("Mars2");
            printer.RefreshDynamicThings();
            var native = printer.Recipes;
            var baseline = printer.ValidDynamicThings.ToArray();
            Debug.Log($"ORBIT_CHECK stock {baseline.Length} rocket products, {native.Count} recipes, {printer.CurrentTier}");
            Debug.Log("ORBIT_CHECK stock order " + string.Join(",", baseline.Select(p => p.PrefabName)));
            var byHash = AccessTools.Method(typeof(SimpleFabricatorBase), "SetRecipeFromHash");
            var crew = new[] { "ItemKitCrewModule", "ItemKitCrewModuleElectronics", "ItemKitCrewModuleCableConnector",
                "ItemKitCrewModuleChair", "ItemKitCrewModuleScreen", "ItemKitLaunchMountOrbital", "ItemKitOrbitalLaunchMountPayload" };

            var laser = Prefab.Find<DynamicThing>("ItemMillerTideLunarDefenseKit");
            Require(laser && electronics.Recipes.ContainsKey(laser), "Missing lunar defense recipe");
            for (int cycle = 0; cycle < 21; cycle++)
            {
                string world = cycle % 2 == 0 ? "MillerTide" : "Mars2";
                Select(world);
                printer.RefreshDynamicThings();
                var menu = printer.ValidDynamicThings;
                if (!menu.SequenceEqual(baseline)) Debug.Log($"ORBIT_CHECK {world} order " + string.Join(",", menu.Select(p => p.PrefabName)));
                Require(menu.SequenceEqual(baseline), $"{world} changed stock indices ({menu.Count} items, {printer.Recipes.Count} recipes)");
                Require(printer.Recipes.Count == native.Count && RocketManufactory.RecipeComparable.AllRecipes.Count == native.Count,
                    world + " changed stock recipe count");
                foreach (string name in crew)
                {
                    var kit = Prefab.Find<DynamicThing>(name);
                    Require(kit && menu.Count(x => x == kit) == 1, "Missing or duplicate " + name);
                    int i = menu.IndexOf(kit);
                    Require(printer.GetProduct(i) == kit && printer.GetRecipe(i).Equals(native[kit]), name + " changed price");
                    byHash.Invoke(printer, new object[] { kit.PrefabHash });
                    Require(printer.CurrentIndex == i && printer.CurrentProduct == kit, name + " IC lookup");
                    Require(kit is IConstructionKit constructor && constructor.GetConstructedPrefabs().Any(x => x),
                        name + " has no construction target");
                    if (world == "Mars2") Debug.Log($"ORBIT_CHECK {name} index {i} raw tier {kit.RecipeTier}");
                }
                electronics.RefreshDynamicThings();
                Require(electronics.ValidDynamicThings.Count(x => x == laser) == (world == "MillerTide" ? 1 : 0),
                    "Lunar defense kit availability after world switch " + cycle);
                foreach (string name in new[] { "ItemKitPylonMicrowaveOrbital", "ItemKitForge" })
                {
                    var kit = Prefab.Find<DynamicThing>(name);
                    Require(kit && electronics.Recipes.ContainsKey(kit) &&
                        electronics.DynamicThings[MachineTier.TierTwo].Count(k => k == kit) == 1, name + " lost from Tier Two");
                }
                Debug.Log("ORBIT_CHECK " + world + " stock crew, orbital mounts, forge and microwave pylon passed");
            }
            var connector = Prefab.Find<MultiMergeConstructor>("ItemKitCrewModuleCableConnector");
            foreach (var prefab in connector.Constructables)
            {
                var placement = UnityEngine.Object.Instantiate(prefab);
                placement.SetPrefab(prefab);
                Debug.Log($"ORBIT_CHECK {prefab.PrefabName} tool {prefab.BuildStates[0].Tool.ToolEntry.PrefabName} -> {placement.BuildStates[0].Tool.ToolEntry.PrefabName}, null exit {connector.ToolExit == null}");
                Require(placement.BuildStates[0].Tool.ToolEntry == connector, "Wrong connector refund");
                UnityEngine.Object.Destroy(placement.gameObject);
            }
            Debug.Log("ORBIT_CHECK PASS complete, 21 world selections with laser, crew and orbital recipes");
        }
        catch (Exception ex) { Debug.LogError("ORBIT_CHECK FAIL " + ex); }
        finally { Application.Quit(); }
    }
}
