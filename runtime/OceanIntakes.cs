using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

internal sealed class OceanIntakes : IDisposable
{
    private readonly Harmony patches = new Harmony(TidePlugin.ModId + ".intakes");

    internal OceanIntakes()
    {
        var inlet = AccessTools.DeclaredMethod(typeof(FloorDrain), "DrainFlatNeighborsToPipe",
            new[] { typeof(Atmosphere), typeof(VolumeLitres).MakeByRefType() });
        var vacuum = AccessTools.DeclaredMethod(typeof(LiquidVacuum), nameof(LiquidVacuum.OnAtmosphericTick),
            Type.EmptyTypes);
        var inletTick = AccessTools.DeclaredMethod(typeof(FloorDrain), nameof(FloorDrain.OnAtmosphericTick),
            Type.EmptyTypes);
        var shell = AccessTools.DeclaredMethod(typeof(FloorDrain), "DrainFromNextShell",
            new[] { typeof(VolumeLitres).MakeByRefType() });
        if (inlet == null || vacuum == null || inletTick == null || shell == null)
            throw new MissingMethodException("Stationeers liquid intake ticks could not be found.");

        try
        {
            patches.Patch(inlet, prefix: new HarmonyMethod(typeof(OceanIntakes), nameof(BeforeSweep)),
                postfix: new HarmonyMethod(typeof(OceanIntakes), nameof(FillInlet)));
            patches.Patch(inletTick, transpiler: new HarmonyMethod(typeof(OceanIntakes), nameof(PatchInletGasMix)));
            patches.Patch(shell, transpiler: new HarmonyMethod(typeof(OceanIntakes), nameof(PatchInletTransfers)));
            patches.Patch(vacuum, transpiler: new HarmonyMethod(typeof(OceanIntakes), nameof(PatchVacuumTransfers)));
            TideAirlockDrain.Register(patches);
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    private static IEnumerable<CodeInstruction> PatchInletGasMix(IEnumerable<CodeInstruction> instructions)
    {
        var nativeMix = AccessTools.DeclaredMethod(typeof(AtmosphereHelper), nameof(AtmosphereHelper.Mix),
            new[] { typeof(Atmosphere), typeof(Atmosphere), typeof(AtmosphereHelper.MatterState) });
        var shorelineMix = AccessTools.DeclaredMethod(typeof(OceanIntakes), nameof(MixInletGas));
        var result = new List<CodeInstruction>();
        int matches = 0;
        foreach (CodeInstruction instruction in instructions)
        {
            if (!instruction.Calls(nativeMix))
            {
                result.Add(instruction);
                continue;
            }

            instruction.opcode = OpCodes.Ldarg_0;
            instruction.operand = null;
            result.Add(instruction);
            result.Add(new CodeInstruction(OpCodes.Call, shorelineMix));
            matches++;
        }

        if (matches != 1)
            throw new InvalidOperationException("Stationeers changed the passive inlet gas mixing path.");
        return result;
    }

    private static void MixInletGas(Atmosphere source, Atmosphere target, AtmosphereHelper.MatterState state, FloorDrain inlet)
    {
        if (!IsOpenOcean(source, inlet.Position) && TidePassiveDrain.AllowGasMix(source, target))
            AtmosphereHelper.Mix(source, target, state);
    }

    // Skip only the liquid search. The native tick still reaches MixInletGas,
    // so releasing backpressure can let this inlet collect again next tick.
    internal static bool BeforeSweep(FloorDrain __instance, out bool __state)
    {
        __state = WorldManager.CurrentWorldId == TidePlugin.WorldId &&
            !TidePassiveDrain.CanSweep(__instance.PipeNetwork?.Atmosphere);
        return !__state;
    }

    private static void FillInlet(FloorDrain __instance, Atmosphere __0, ref VolumeLitres __1, bool __state)
    {
        if (__state) return;
        double worldLitres = __1.ToDouble();
        if (worldLitres < 0.10d || !IsOpenOcean(__0, __instance.Position))
            return;

        Atmosphere pipe = __instance.PipeNetwork?.Atmosphere;
        if (pipe == null || pipe.Mode != AtmosphereHelper.AtmosphereMode.Network)
            return;

        // Only the leftover budget can draw from the sea. Debit the world
        // volume of the actual blend admitted after pipe safety limits.
        double oceanScale = TideSeawater.WorldScale;
        if (oceanScale > 0d)
        {
            double collected = TidePassiveDrain.CollectOcean(__0, pipe, __1,
                TideVentTemperature.At(__instance.Position));
            __1 = new VolumeLitres(Math.Max(0d, worldLitres - collected * oceanScale));
        }
    }

    private static IEnumerable<CodeInstruction> PatchInletTransfers(IEnumerable<CodeInstruction> instructions) =>
        PatchTransfers(instructions, nameof(TransferInletLiquid), 1, passInlet: true);

    private static IEnumerable<CodeInstruction> PatchVacuumTransfers(IEnumerable<CodeInstruction> instructions) =>
        PatchTransfers(instructions, nameof(TransferVacuumLiquid), 2, passInlet: false);

    private static IEnumerable<CodeInstruction> PatchTransfers(IEnumerable<CodeInstruction> instructions,
        string method, int expected, bool passInlet)
    {
        var vanilla = AccessTools.DeclaredMethod(typeof(AtmosphereHelper), nameof(AtmosphereHelper.DrainLiquids),
            new[] { typeof(Atmosphere), typeof(Atmosphere), typeof(VolumeLitres), typeof(float) });
        var wrapper = AccessTools.DeclaredMethod(typeof(OceanIntakes), method);
        if (vanilla == null || wrapper == null)
            throw new MissingMethodException("Stationeers liquid transfer could not be found.");

        var result = new List<CodeInstruction>();
        int matches = 0;
        foreach (CodeInstruction instruction in instructions)
        {
            if (!instruction.Calls(vanilla))
            {
                result.Add(instruction);
                continue;
            }
            instruction.opcode = passInlet ? OpCodes.Ldarg_0 : OpCodes.Call;
            instruction.operand = passInlet ? null : wrapper;
            result.Add(instruction);
            if (passInlet) result.Add(new CodeInstruction(OpCodes.Call, wrapper));
            matches++;
        }

        if (matches != expected)
            throw new InvalidOperationException($"Stationeers changed the liquid transfer path for {method}.");

        return result;
    }

    private static void TransferInletLiquid(Atmosphere source, Atmosphere pipe, VolumeLitres limit,
        float safetyRatio, FloorDrain inlet)
    {
        double moved = TidePassiveDrain.CollectLiquid(source, pipe, limit, safetyRatio);
        // Shells can draw from several neighboring cells. They all flow
        // toward the same inlet. The separate infinite sea feed never counts.
        if (moved > 0d && !IsOpenOcean(source, inlet.Position))
            TideRoomWater.RecordInlet(source.ParentGridController, inlet.WorldGrid, moved);
    }

    private static void TransferVacuumLiquid(Atmosphere source, Atmosphere target, VolumeLitres limit,
        float safetyRatio)
    {
        // The stock tick reaches this call only while the vacuum is operable, powered and active.
        // Its own atmosphere is the destination only in intake mode.
        if (target?.Thing is not LiquidVacuum vacuum || target.Mode != AtmosphereHelper.AtmosphereMode.Thing ||
            vacuum.ParentSlot?.Parent is not Human holder ||
            (vacuum.ParentSlot != holder.LeftHandSlot && vacuum.ParentSlot != holder.RightHandSlot) ||
            !IsOpenOcean(source, vacuum.RootParent.Position))
        {
            AtmosphereHelper.DrainLiquids(source, target, limit, safetyRatio);
            return;
        }

        double realLimit = limit.ToDouble() / source.LiquidWorldVolumeScale;
        double contentsBefore = target.TotalVolumeLiquids.ToDouble();
        AtmosphereHelper.DrainLiquids(source, target, limit, safetyRatio);
        double realLiquidCollected = Math.Max(0d, target.TotalVolumeLiquids.ToDouble() - contentsBefore);
        StoreWater(target, realLimit - realLiquidCollected, safetyRatio, vacuum.RootParent.Position);
    }

    private static bool IsOpenOcean(Atmosphere source, Vector3 intake)
    {
        if (source == null || source.BeingDestroyed || source.Room != null ||
            source.Mode != AtmosphereHelper.AtmosphereMode.World ||
            intake.y >= TideSchedule.SeaLevelAt(intake.x) || !GameManager.RunSimulation ||
            GameManager.GameState != GameState.Running || WorldManager.CurrentWorldId != TidePlugin.WorldId)
            return false;

        GridController world = GridController.World;
        RoomController rooms = RoomController.World;
        WorldGrid grid = source.WorldGrid;
        var intakeGrid = new WorldGrid(intake);
        return world != null && rooms != null && source.ParentGridController == world &&
               rooms.GetRoom(grid) == null && (grid.Equals(intakeGrid) || rooms.GetRoom(intakeGrid) == null) &&
               world.CanContainAtmos(grid, allowCrewModules: false) && !Cell.IsInCrewModule(grid, out _) &&
               TideOpenOcean.Connected(world, intakeGrid);
    }

    private static double StoreWater(Atmosphere destination, double realLitres, float safetyRatio, Vector3 position)
    {
        if (!(realLitres > 0d) || double.IsInfinity(realLitres) || destination.BeingDestroyed)
            return 0d;

        double fullLimit = Math.Min(destination.Volume.ToDouble() * safetyRatio,
            (destination.Volume - Atmosphere.GetMinimumGasVolume(destination.Mode)).ToDouble());
        double capacity = fullLimit - destination.TotalVolumeLiquids.ToDouble();
        double litres = Math.Min(realLitres, capacity);
        if (!(litres > 0d))
            return 0d;

        var mixture = GasMixtureHelper.Create();
        TideSeawater.Add(ref mixture, litres / TideSeawater.MolarVolume, TideVentTemperature.At(position));
        destination.Add(mixture);
        return litres;
    }

    public void Dispose() => patches.UnpatchSelf();
}
