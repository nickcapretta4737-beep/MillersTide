using System;
using System.Collections.Generic;
using System.Linq;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Pipes;
using Assets.Scripts.Serialization;
using UnityEngine;

namespace MillersTide;

internal static class TideStationRetrofit
{
    private const string LegacyCable = "StructureCableJunction6";
    private const string LegacyPipe = "StructurePipeCrossJunction6";
    private const string RoundedCladding = "StructureCompositeCladdingRounded";
    private const string CableStraight = "StructureCableStraight";
    private const string CableJunction = "StructureCableJunction";
    private static readonly (string Prefab, string Name, float X)[] WorkshopPrinters =
    {
        ("StructureAutolathe", "Workshop autolathe", -55f),
        ("StructureElectronicsPrinter", "Workshop electronics printer", -51f),
        ("StructureHydraulicPipeBender", "Workshop hydraulic pipe bender", -47f)
    };

    internal static bool IsLegacyAuxiliaryFitting(string prefab, Vector3 position) =>
        (prefab == LegacyCable || prefab == LegacyPipe) && InAuxiliaryBay(position);

    private static bool InAuxiliaryBay(Vector3 position) => position.x >= -26 && position.x <= -20 &&
        position.y >= 2002 && position.y <= 2004 && position.z >= 15 && position.z <= 24.5f;

    internal static void UpgradeUtilityFittings(XmlSaveLoad.WorldData world)
    {
        List<ThingSaveData> things = world.GetThings();
        if (things == null || !HasStationDock(things))
            return;

        SpawnData plan = DataCollection.Get<SpawnData>(TideOrbitalOutpost.StationSpawnId);
        if (plan == null)
            return;

        // Restore the existing network IDs, gas, and saved things with different fitting geometry.
        // Retain a whole network if a player already extended or replaced any of its branches.
        int cables = UpgradeNetwork(things.OfType<CableSaveSaveData>(),
            static cable => cable.CableNetworkId, LegacyCable, "StructureCable", plan);
        int pipes = UpgradeNetwork(things.OfType<PipeSaveData>(),
            static pipe => pipe.PipeNetworkId, LegacyPipe, "StructurePipe", plan);
        if (cables + pipes > 0)
            Debug.Log($"Miller's Tide refitted {cables} Endurance cables and {pipes} pipes in its saved auxiliary bay.");
    }

    internal static bool CorrectOrientations(XmlSaveLoad.WorldData world)
    {
        List<ThingSaveData> things = world.GetThings();
        if (things == null || !HasStationDock(things))
            return true;

        SpawnData plan = DataCollection.Get<SpawnData>(TideOrbitalOutpost.StationSpawnId);
        if (plan == null)
            return false;

        var structures = things.OfType<StructureSaveData>().ToLookup(piece => piece.RegisteredWorldPosition);
        var cables = new Dictionary<Vector3, StructureSpawnData>();
        int cladding = 0;
        foreach (StructureSpawnData part in plan.Structures)
        {
            if (part.SpawnPositionData?.Offset == null)
                continue;
            Vector3 position = part.SpawnPositionData.Offset.ToVector3();
            if (part.PrefabId.StartsWith("StructureCable", StringComparison.Ordinal))
                cables.Add(position, part);
            if (part.PrefabId == RoundedCladding && (position.y == 2007f || position.y == 2013f) &&
                CorrectCladding(structures[position], part))
                cladding++;
        }

        int printers = 0;
        foreach (var printer in WorkshopPrinters)
        {
            if (CorrectPrinter(things, structures, cables, printer.Prefab, printer.Name, printer.X))
                printers++;
        }
        if (cladding + printers > 0)
            Debug.Log($"Miller's Tide reoriented {cladding} Endurance cladding pieces and {printers} workshop printers in the save.");
        return true;
    }

    private static bool HasStationDock(List<ThingSaveData> things) => things.Any(static thing =>
        thing != null && TideOrbitalOutpost.IsStationDock(thing.PrefabName, thing.CustomName, thing.WorldPosition));

    private static bool CorrectCladding(IEnumerable<StructureSaveData> parts, StructureSpawnData blueprint)
    {
        Vector3 angles = blueprint.SpawnPositionData.Rotation?.ToVector3() ?? Vector3.zero;
        Quaternion oldRotation = Quaternion.Euler(180f, angles.y, 0f);
        foreach (StructureSaveData part in parts)
        {
            if (!IsOriginalPart(part, RoundedCladding, oldRotation) || part.IsCustomName)
                continue;
            SetRotation(part, Quaternion.Euler(angles));
            return true;
        }
        return false;
    }

    private static bool CorrectPrinter(List<ThingSaveData> things, ILookup<Vector3, StructureSaveData> structures,
        Dictionary<Vector3, StructureSpawnData> cables, string prefab, string name, float x)
    {
        const float Floor = 2002f;
        var machinePosition = new Vector3(x, Floor, -7.5f);
        Quaternion backwards = Quaternion.Euler(0f, 180f, 0f);
        StructureSaveData machine = structures[machinePosition].FirstOrDefault(part =>
            IsOriginalPart(part, prefab, backwards) && part.CustomName == name);
        if (machine == null)
            return false;

        // The original wall pieces share a network. Refit them only if all three remain
        // in their authored state and no player has extended the north-facing side branches.
        Quaternion alongWall = Quaternion.Euler(0f, 90f, 0f);
        var oldCables = new List<(CableSaveSaveData Saved, StructureSpawnData Blueprint)>(3);
        long network = 0;
        for (int offset = -1; offset <= 1; offset++)
        {
            float atX = x + offset * 0.5f;
            var position = new Vector3(atX, Floor, -8f);
            var existing = structures[position].OfType<CableSaveSaveData>().ToArray();
            string oldPrefab = offset == 0 ? CableStraight : CableJunction;
            if (existing.Length != 1 || !IsOriginalPart(existing[0], oldPrefab, alongWall) || existing[0].IsCustomName ||
                existing[0].CableNetworkId == 0 || (network != 0 && existing[0].CableNetworkId != network) ||
                !cables.TryGetValue(position, out StructureSpawnData blueprint) ||
                (offset != 0 && structures[new Vector3(atX, Floor, -8.5f)].OfType<CableSaveSaveData>().Any()))
                return false;

            network = existing[0].CableNetworkId;
            oldCables.Add((existing[0], blueprint));
        }

        var newCables = new List<CableSaveSaveData>(4);
        foreach (Vector3 position in new[] { machinePosition, new Vector3(x, Floor, -7f),
            new Vector3(x - 0.5f, Floor, -7f), new Vector3(x + 0.5f, Floor, -7f) })
        {
            if (structures[position].Any(part => part != machine) || !cables.TryGetValue(position, out StructureSpawnData blueprint))
                return false;

            // ReferenceId defaults to zero, requesting a new native ID during normal save loading.
            var cable = new CableSaveSaveData
            {
                WorldPosition = position,
                RegisteredWorldPosition = position,
                CableNetworkId = network,
                CustomColorIndex = oldCables[1].Saved.CustomColorIndex
            };
            ApplyFitting(cable, blueprint);
            newCables.Add(cable);
        }

        foreach (var (saved, blueprint) in oldCables)
            ApplyFitting(saved, blueprint);
        things.AddRange(newCables);
        SetRotation(machine, Quaternion.identity);
        return true;
    }

    private static bool IsOriginalPart(StructureSaveData part, string prefab, Quaternion rotation) =>
        part.PrefabName == prefab && part.OwnerSteamId == 0 && Quaternion.Angle(part.RegisteredWorldRotation, rotation) < 0.1f;

    private static void ApplyFitting(StructureSaveData piece, StructureSpawnData blueprint)
    {
        piece.PrefabName = blueprint.PrefabId;
        SetRotation(piece, Quaternion.Euler(blueprint.SpawnPositionData.Rotation?.ToVector3() ?? Vector3.zero));
    }

    private static void SetRotation(StructureSaveData piece, Quaternion rotation)
    {
        piece.WorldRotation = rotation;
        piece.RegisteredWorldRotation = rotation;
    }

    private static int UpgradeNetwork<T>(IEnumerable<T> things, Func<T, long> networkId, string legacy, string prefix,
        SpawnData plan) where T : StructureSaveData
    {
        var replacements = new Dictionary<Vector3, StructureSpawnData>();
        foreach (StructureSpawnData part in plan.Structures)
        {
            if (!part.PrefabId.StartsWith(prefix, StringComparison.Ordinal) || part.SpawnPositionData?.Offset == null)
                continue;
            Vector3 position = part.SpawnPositionData.Offset.ToVector3();
            if (InAuxiliaryBay(position))
                replacements.Add(position, part);
        }

        int count = 0;
        foreach (IGrouping<long, T> network in things.GroupBy(networkId))
        {
            if (network.Key == 0 || !network.All(piece => piece.PrefabName == legacy && !piece.IsCustomName &&
                piece.OwnerSteamId == 0 && Quaternion.Angle(piece.RegisteredWorldRotation, Quaternion.identity) < 0.1f &&
                replacements.ContainsKey(piece.RegisteredWorldPosition)))
                continue;

            foreach (T piece in network)
            {
                ApplyFitting(piece, replacements[piece.RegisteredWorldPosition]);
                count++;
            }
        }
        return count;
    }
}
