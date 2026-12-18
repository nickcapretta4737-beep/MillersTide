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
        if (inlet == null || vacuum == null || inletTick == null)
            throw new MissingMethodException("Stationeers liquid intake ticks could not be found.");

        try
        {
            patches.Patch(inlet, postfix: new HarmonyMethod(typeof(OceanIntakes), nameof(FillInlet)));
            patches.Patch(inletTick, transpiler: new HarmonyMethod(typeof(OceanIntakes), nameof(PatchInletGasMix)));
            patches.Patch(vacuum, transpiler: new HarmonyMethod(typeof(OceanIntakes), nameof(PatchVacuumTransfers)));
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
        if (!IsOpenOcean(source, inlet.Position))
            AtmosphereHelper.Mix(source, target, state);
    }

    private static void FillInlet(FloorDrain __instance, Atmosphere __0, ref VolumeLitres __1)
    {
        double worldLitres = __1.ToDouble();
        if (worldLitres < 0.10d || !IsOpenOcean(__0, __instance.Position))
            return;

        Atmosphere pipe = __instance.PipeNetwork?.Atmosphere;
        if (pipe == null || pipe.Mode != AtmosphereHelper.AtmosphereMode.Network)
            return;

        // The inlet has already drained real world liquid, and its native budget is in world-litres.
        double oceanScale = TideSeawater.WorldScale;
        if (oceanScale > 0d)
        {
            double collected = StoreWater(pipe, worldLitres / oceanScale, 0.99f, __instance.Position);
            __1 = new VolumeLitres(Math.Max(0d, worldLitres - collected * oceanScale));
        }
    }

    private static IEnumerable<CodeInstruction> PatchVacuumTransfers(IEnumerable<CodeInstruction> instructions)
    {
        var vanilla = AccessTools.DeclaredMethod(typeof(AtmosphereHelper), nameof(AtmosphereHelper.DrainLiquids),
            new[] { typeof(Atmosphere), typeof(Atmosphere), typeof(VolumeLitres), typeof(float) });
        var wrapper = AccessTools.DeclaredMethod(typeof(OceanIntakes), nameof(TransferVacuumLiquid));
        if (vanilla == null || wrapper == null)
            throw new MissingMethodException("Stationeers liquid transfer could not be found.");

        var result = new List<CodeInstruction>(instructions);
        int matches = 0;
        foreach (CodeInstruction instruction in result)
        {
            if (instruction.Calls(vanilla))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = wrapper;
                matches++;
            }
        }

        if (matches != 2)
            throw new InvalidOperationException("Stationeers changed the liquid vacuum transfer paths.");

        return result;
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
               world.CanContainAtmos(grid, allowCrewModules: false) && !Cell.IsInCrewModule(grid, out _);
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
