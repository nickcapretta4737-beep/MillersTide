using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Items;
using HarmonyLib;

namespace MillersTide;

internal static class TideStillWater
{
    // Atmosphere.StateChange checks a room's small deposits, then its frozen
    // inventory, then this cell. Never change the inventory check or the actual
    // removal and native ice spawning that follow the final check.
    internal static bool PatchIceChecks(List<CodeInstruction> code)
    {
        var room = typeof(GasMixture).GetMethod(nameof(GasMixture.CheckForFreezing), new[] { typeof(PressurekPa) });
        var ice = typeof(GasMixture).GetMethod(nameof(GasMixture.CheckForIceFormation),
            new[] { typeof(PressurekPa), typeof(MoleQuantity) });
        var freeze = typeof(AtmosphereHelper).GetMethod(nameof(AtmosphereHelper.FreezeWorldAtmosphere),
            new[] { typeof(Atmosphere), typeof(GasMixture) });
        if (room == null || ice == null || freeze == null) return false;
        int first = code.FindIndex(i => i.Calls(room));
        int inventory = code.FindIndex(i => i.Calls(ice));
        int last = code.FindLastIndex(i => i.Calls(ice));
        if (first < 0 || first != code.FindLastIndex(i => i.Calls(room)) || inventory <= first || last <= inventory ||
            code.FindIndex(inventory + 1, i => i.Calls(ice)) != last || code.FindIndex(i => i.Calls(freeze)) <= last)
            return false;

        void PassCell(int index, string method)
        {
            var call = code[index];
            var cell = new CodeInstruction(OpCodes.Ldarg_0);
            cell.labels.AddRange(call.labels);
            call.labels.Clear();
            code.Insert(index, cell);
            call.opcode = OpCodes.Call;
            call.operand = typeof(TideStillWater).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static);
        }

        PassCell(last, nameof(CheckCell));
        PassCell(first, nameof(CheckRoom));
        return true;
    }

    private static TideStillWaterBudget Budget(Atmosphere cell)
    {
        if (cell.BeingDestroyed || cell.Mode != AtmosphereHelper.AtmosphereMode.World ||
            cell.ParentGridController?.RoomController == null)
            return null;
        var budget = TideRoomWater.WinterFor(cell.ParentGridController);
        return budget != null && !PlanetaryAtmosphereSimulation.IsInSpaceAtmosphere(cell.WorldGrid) &&
            !Cell.IsInCrewModule(cell.WorldGrid, out _) ? budget : null;
    }

    // Keep dry cells and other seasons on the direct return path. GasMixture
    // is a large value type and these checks run for every world cell.
    private static bool ColdWater(ref GasMixture mix) =>
        TideClimate.WinterActive && (mix.Water.WillFreeze() || mix.PollutedWater.WillFreeze());

    // Even a tiny dose can be removed into Room.FrozenContents before the
    // regular ice test. Only block this for cells with a live external supply.
    private static GasMixture CheckRoom(ref GasMixture mix, PressurekPa pressure, Atmosphere cell)
    {
        if (!ColdWater(ref mix) || Budget(cell)?.Supplied(cell.WorldGrid) != true)
            return mix.CheckForFreezing(pressure);
        var result = mix.CheckForFreezing(pressure);
        result.Water.Clear();
        result.PollutedWater.Clear();
        return result;
    }

    private static GasMixture CheckCell(ref GasMixture mix, PressurekPa pressure, MoleQuantity minimum, Atmosphere cell)
    {
        if (!TideClimate.WinterActive || (!mix.Water.WillFreeze() && !mix.PollutedWater.WillFreeze() &&
            (mix.Steam.Quantity < minimum || !mix.Steam.WillFreeze())))
            return mix.CheckForIceFormation(pressure, minimum);
        var result = mix.CheckForIceFormation(pressure, minimum);
        var budget = Budget(cell);
        if (budget == null) return result;
        bool supplied = budget.Supplied(cell.WorldGrid);
        if (!supplied && (cell.Room != null || budget.World.RoomController.GetRoom(cell.WorldGrid) != null))
            return result;

        bool moving = supplied || cell.IsAwaitingEvent || cell.LiquidFlow != LiquidFlowDirection.None ||
            cell.LiquidParticleDirection != LiquidParticleDirection.None;
        float depth = !moving && TideStillWaterBudget.MiningEnabled && mix.PollutedWater.Quantity > MoleQuantity.Zero
            ? 2f * cell.LiquidVolumeRatio : 0f;
        SelectWater(ref result, in mix, budget, moving, cell.WorldGrid, depth);
        return result;
    }

    // Work exclusively on Stationeers' proposed frozen mixture, a value copy.
    // Deferred water stays liquid and keeps its energy in the original cell.
    internal static void SelectWater(ref GasMixture result, in GasMixture mix, TideStillWaterBudget budget, bool moving,
        WorldGrid grid = default, float depth = 0f)
    {
        result.Water.Clear();
        result.PollutedWater.Clear();
        // Hold visible shallow ice in the original cell. The water remains
        // finite across saves, drainage and thaw. Only a successful mining
        // request can make the native worker debit it and create PureIce.
        if (!moving && VisibleIce(mix.PollutedWater))
        {
            if (depth > 0f && depth <= .5f && budget.Patch(grid, depth, out bool harvest))
            {
                if (harvest)
                {
                    var dirty = mix.PollutedWater;
                    const double batch = 5 * PureIce.DESIRED_MOLES_PER_ICE;
                    double amount = dirty.Quantity.ToDouble();
                    result.PollutedWater = amount <= batch ? dirty :
                        dirty.Remove(new MoleQuantity(Math.Min(batch, amount - PureIce.DESIRED_MOLES_PER_ICE)));
                }
            }
            else if (budget.TryReserve()) result.PollutedWater = OneStack(mix.PollutedWater);
        }
        // A vent or a loaded exterior cell can still supply steam. Limit only
        // what the game already approved at its own pressure and mole threshold.
        if (result.Steam.Quantity > MoleQuantity.Zero)
        {
            if (budget.TryReserve()) result.Steam = OneStack(result.Steam);
            else result.Steam.Clear();
        }
        if (!moving && VisibleIce(mix.Water) && budget.TryReserve()) result.Water = OneStack(mix.Water);
    }

    private static bool VisibleIce(Mole source)
    {
        // Native outdoor ice starts at 50 mol. Let a smaller visible puddle
        // form a partial stack, without turning traces of humidity into items.
        double amount = source.Quantity.ToDouble();
        return amount * Mole.MolarVolume(source.Type).ToDouble() > LiquidSolver.LiquidRenderThresholdLitres &&
            double.IsFinite(amount) && source.WillFreeze();
    }

    private static Mole OneStack(Mole source)
    {
        // Leave at least one full unit for the last pass. The exact mole cap
        // prevents the native async spawner from scheduling a second stack.
        const double unit = PureIce.DESIRED_MOLES_PER_ICE;
        const double stack = PureIce.STACK_SIZE * unit;
        double amount = source.Quantity.ToDouble();
        return amount <= stack ? source : source.Remove(new MoleQuantity(Math.Min(stack, amount - unit)));
    }
}
