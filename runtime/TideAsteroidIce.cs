using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using HarmonyLib;
using Objects.Rockets.Mining;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

internal static partial class TideAsteroidIce
{
    private const string LunarCoal = "MillerTideLunarCoal";
    private const string LegacyCobalt = "MillerTideAsteroidCobalt";
    private static readonly HashSet<Vector3Int> CoalRoots = new(
        TideLunarLayout.OrePatches.Where(p => p.VeinId == LunarCoal).Select(p => p.Root));

    private sealed class Deposit
    {
        internal readonly string PrefabName;
        internal readonly string Label;
        private readonly DepositMaterialGasData mix;

        internal Deposit(string prefabName, string label, DepositMaterialGasData composition)
        {
            PrefabName = prefabName;
            Label = label;
            mix = composition;
        }

        internal Ice Configure(Ice ice)
        {
            if (ice == null || mix == null)
                return ice;

            // Match MineableDeposit.SetPrefabValues. Each Space Ice stack must own
            // its contents so splitting or blending one stack cannot change another.
            mix.Cache();
            ice.SpawnContents.Clear();
            mix.Populate(ice.SpawnContents);
            ice.temperature = ice.meltTemperature = mix.Temperature.ToFloat();
            return ice;
        }
    }

    internal static string[] DeepIds(int siteIndex) => Deep[siteIndex];
    internal static string Label(string veinId) => Deposits[veinId].Label;

    internal static Ice CreateAt(string veinId, Transform location)
    {
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId || !GameManager.RunSimulation ||
            !Deposits.TryGetValue(veinId, out var deposit))
            return null;
        Ice prefab = Prefab.Find<Ice>(deposit.PrefabName);
        return prefab ? deposit.Configure(Thing.Create<Ice>(prefab, location)) : null;
    }

    internal static void Register(Harmony patches)
    {
        var mine = AccessTools.DeclaredMethod(typeof(Vein), nameof(Vein.TryMineServer),
            new[] { typeof(Vector3Int), typeof(Ore).MakeByRefType(), typeof(Vector3) })
            ?? throw new MissingMethodException("Stationeers' vein mining method could not be found.");
        patches.Patch(mine, transpiler: new HarmonyMethod(typeof(TideAsteroidIce), nameof(RouteDrops)));
        var restore = AccessTools.DeclaredConstructor(typeof(Vein),
            new[] { typeof(VeinGenerationData), typeof(Vector3Int), typeof(Vector3Int), typeof(byte) })
            ?? throw new MissingMethodException("Stationeers' saved vein constructor could not be found.");
        patches.Patch(restore, prefix: new HarmonyMethod(typeof(TideAsteroidIce), nameof(RestoreLunarCoal)));
    }

    // Save loading and multiplayer joins restore the active nodes separately.
    // Replace only the data for a former lunar seam, leaving its mined holes intact.
    private static void RestoreLunarCoal(ref VeinGenerationData __0, Vector3Int __1)
    {
        if (__0?.Id == LegacyCobalt && CoalRoots.Contains(TideLunarSite.LayoutRoot(__1)) &&
            DataCollection.TryGet<VeinGenerationData>(LunarCoal, out var coal))
            __0 = coal;
    }

    // Leave depletion, difficulty, quantity, position, networking and save handling to the game.
    private static IEnumerable<CodeInstruction> RouteDrops(IEnumerable<CodeInstruction> instructions)
    {
        var result = new List<CodeInstruction>(instructions);
        var replacement = AccessTools.DeclaredMethod(typeof(TideAsteroidIce), nameof(CreateDrop));
        int count = 0;
        for (int i = 0; i < result.Count; i++)
        {
            var call = result[i];
            if (call.opcode != OpCodes.Call || call.operand is not MethodInfo method ||
                method.DeclaringType != typeof(Thing) || method.Name != nameof(Thing.Create) ||
                method.ReturnType != typeof(Ore) || method.GetParameters() is not
                    [{ ParameterType: var hash }, { ParameterType: var point }, { ParameterType: var rotation }, { ParameterType: var id }] ||
                hash != typeof(int) || point != typeof(Vector3) || rotation != typeof(Quaternion) || id != typeof(long))
                continue;
            var vein = new CodeInstruction(OpCodes.Ldarg_0);
            vein.labels.AddRange(call.labels);
            call.labels.Clear();
            call.operand = replacement;
            result.Insert(i++, vein);
            count++;
        }
        if (count != 1)
            throw new InvalidOperationException("Stationeers changed how a mined vein creates its drop.");
        return result;
    }

    private static Ore CreateDrop(int hash, Vector3 point, Quaternion rotation, long id, Vein vein)
    {
        // Already-loaded 0.2.0 veins may predate the save constructor patch.
        // New seams use the game's native coal drop without an override.
        if (WorldManager.CurrentWorldId == TidePlugin.WorldId &&
            vein.Data.Id == LegacyCobalt && CoalRoots.Contains(TideLunarSite.LayoutRoot(vein.VeinWorldPosition)))
            return Thing.Create<Ore>(Prefab.Find<Ore>("ItemCoalOre"), point, rotation, id);

        if (vein.VeinWorldPosition.y >= 1500 && WorldManager.CurrentWorldId == TidePlugin.WorldId &&
            Deposits.TryGetValue(vein.Data.Id, out var deposit))
        {
            Ice prefab = Prefab.Find<Ice>(deposit.PrefabName);
            if (prefab)
                return deposit.Configure(Thing.Create<Ice>(prefab, point, rotation, id));
        }
        return Thing.Create<Ore>(hash, point, rotation, id);
    }
}
