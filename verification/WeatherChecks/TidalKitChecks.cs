using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using MillersTide;
using UnityEngine;
using UnityEngine.Rendering;

internal static class TidalKitChecks
{
    private const string Kit = "ItemKitWeatherStation";
    private static MultiConstructor NewKit() => new() { PrefabName = Kit, PrefabHash = Animator.StringToHash(Kit) };

    public static void Run()
    {
        Check(headless: false);
        Check(headless: true);
        Check(false, station => station.BuildStates.RemoveAt(1));
        Check(false, station => station.BuildStates[0].Tool.ToolEntry.PrefabName = "ItemOtherKit");
        Check(true, station => station.BuildStates[0].Tool.ToolEntry.PrefabHash++);
        Check(true, station => station.OpenEnds[0].ConnectionType = NetworkType.Power);
        Console.WriteLine("PASS real Tidal Weather Station registration, client/server kit indexes, map changes and bad donors");
    }

    private static void Check(bool headless, Action<WeatherStation> corrupt = null)
    {
        void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message + " " + Debug.Error);
        }

        // Prefab.Register instantiates each asset separately. An external kit
        // reference in the structure therefore differs from the registered kit.
        var original = NewKit();
        var donor = new WeatherStation
        {
            BuildStates = [new(new(original, 1)), new(new(new Item { PrefabName = "ItemWeldingTorch" }, 0,
                new Item { PrefabName = "ItemPlasticSheets" }, 3))],
            OpenEnds = [new(NetworkType.Data), new(NetworkType.Power)]
        };
        donor.GridController.RoomController.InRoom = true;
        foreach (var port in donor.OpenEnds) port.Parent = donor;
        corrupt?.Invoke(donor);
        var kit = NewKit();
        kit.Constructables.Add(donor);
        var stack = NewKit();
        stack.Constructables.Add(donor);
        Prefab.AllPrefabs.AddRange([kit, donor]);
        SystemInfo.graphicsDeviceType = headless ? GraphicsDeviceType.Null : GraphicsDeviceType.Direct3D11;
        Debug.Error = null;
        UnityEngine.Object.Destroyed = false;
        string prior = WorldManager.CurrentWorldId;
        try
        {
            WorldManager.CurrentWorldId = null; // Stationpedia builds before picking a map.
            TideTidalStation.Install();
            Prefab.Loaded();
            var tidal = Prefab.Find<WeatherStation>(TideTidalStation.StructureName);
            if (corrupt != null)
            {
                Require(!tidal && Debug.Error != null && UnityEngine.Object.Destroyed &&
                    kit.Constructables.SequenceEqual([donor]), "Invalid donor left a variant or leaked the clone");
                return;
            }
            Require(tidal && Debug.Error == null && tidal.Visuals == !headless, "Missing station or incorrect graphics path");
            Require(!tidal.HideInStationpedia && kit.Constructables.SequenceEqual([donor]),
                "Startup must expose the guide without enabling construction");
            WorldManager.CurrentWorldId = TidePlugin.WorldId;
            TideTidalStation.Tick();
            Require(tidal.BuildStates[0].Tool.ToolEntry == kit && donor.BuildStates[0].Tool.ToolEntry == original &&
                tidal.BuildStates[1].Tool.EntryQuantity2 == 3 && tidal.OpenEnds.All(port => port.Parent == tidal) &&
                donor.OpenEnds.All(port => port.Parent == donor), "Donor changed or construction links lost");
            Prefab.Loaded();
            Require(Prefab.AllPrefabs.Count == 3 && kit.Constructables.SequenceEqual([donor, tidal]),
                "Repeated registration changed build index");
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
            var panel = typeof(TideTidalStation).GetMethod("PreparePanel", flags).CreateDelegate<Action<MultiConstructor>>();
            var build = typeof(TideTidalStation).GetMethod("PrepareBuild", flags).CreateDelegate<Func<MultiConstructor, int, bool>>();
            if (!headless) panel(stack);
            Require(build(stack, 1) && stack.Constructables.SequenceEqual([donor, tidal]) &&
                !build(stack, -1) && !build(stack, 2), "Sealed room variant or construction bounds");
            stack.LastSelectedIndex = 1;
            WorldManager.CurrentWorldId = "Mars";
            TideTidalStation.Tick();
            Require(!build(stack, 1) && build(stack, 0) && stack.LastSelectedIndex == 0 &&
                kit.Constructables.SequenceEqual([donor]) && stack.Constructables.SequenceEqual([donor]),
                "Variant persisted off map");
        }
        finally
        {
            TideTidalStation.Dispose();
            Prefab.AllPrefabs.Clear();
            WorldManager.CurrentWorldId = prior;
            Debug.Error = null;
        }
    }
}
