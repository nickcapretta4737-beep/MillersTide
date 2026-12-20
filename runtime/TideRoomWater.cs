using System;
using System.Collections.Generic;
using System.Threading;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

internal sealed partial class TideRoomWater : IDisposable
{
    private const double FillFraction = 0.98d;
    private const double PrinterFloodFraction = 0.65d;
    private const double MinimumCellLitres = 100d;
    private const double MinimumRefillLitres = 1d;
    private const double MinimumFillIncrement = .01d;
    private readonly Harmony patches = new(TidePlugin.ModId + ".roomwater");
    private FloodSelection selection;
    private LeakBatch pendingLeaks;
    // Only the simulation worker touches the room snapshots and search buffers.
    private readonly HashSet<Grid3> previouslySealed = new();
    private readonly HashSet<Room> existingRooms = new();
    private RoomController roomsBeforeCheck;
    private FloodSelection waveBeforeCheck;
    private RoomController indexedRooms;
    private readonly HashSet<WorldGrid> submerged = new();
    private readonly TideFloodFlow flow = new();
    private sealed class Discharge
    {
        internal readonly GridController World;
        internal readonly TideSpillStream[] Streams;
        internal Discharge(GridController world, TideSpillStream[] streams) { World = world; Streams = streams; }
    }
    private Discharge discharge;
    private int loggedFailure;
    private static TideRoomWater instance;

    internal TideRoomWater()
    {
        var checks = AccessTools.DeclaredMethod(typeof(Rooms.RoomEvaluator), nameof(Rooms.RoomEvaluator.ThreadedWork))
            ?? throw new MissingMethodException("Stationeers' room evaluation step could not be found.");
        var mix = AccessTools.DeclaredMethod(typeof(AtmosphericsController), nameof(AtmosphericsController.DoAtmosphereMixJobs))
            ?? throw new MissingMethodException("Stationeers' world atmosphere mixing step could not be found.");
        try
        {
            patches.Patch(checks, prefix: new HarmonyMethod(typeof(TideRoomWater), nameof(BeforeRoomChecks)));
            patches.Patch(mix, prefix: new HarmonyMethod(typeof(TideRoomWater), nameof(BeforeMixing)),
                postfix: new HarmonyMethod(typeof(TideRoomWater), nameof(RefillAfterMixing)));
            Volatile.Write(ref instance, this);
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    internal void Publish(GridController world, ICollection<WorldGrid> heldCells, Dictionary<Grid3, double> inlets = null)
    {
        var current = Volatile.Read(ref selection);
        FloodSelection next = world != null && heldCells is { Count: > 0 }
            ? new FloodSelection(world, heldCells, inlets, current?.World == world ? current.Surge : new SurgeState())
            : null;
        Volatile.Write(ref selection, next);
    }

    internal void Clear()
    {
        Volatile.Write(ref selection, null);
    }

    // Unlike an open doorway, a crack supplies a finite dose to just its inside
    // cell. Never publish it as a wave compartment or a permanent refill target.
    internal readonly struct Leak
    {
        internal readonly WorldGrid Inside, Outside;
        internal readonly IndestructableDamageState Damage;
        internal readonly double Litres;

        internal Leak(WorldGrid inside, WorldGrid outside, IndestructableDamageState damage, double litres)
        {
            Inside = inside;
            Outside = outside;
            Damage = damage;
            Litres = litres;
        }
    }

    private sealed class LeakBatch
    {
        internal readonly GridController World;
        internal readonly Leak[] Leaks;
        internal LeakBatch(GridController world, List<Leak> leaks)
        {
            World = world;
            Leaks = leaks.ToArray();
        }
    }

    internal void PublishLeaks(GridController world, List<Leak> leaks) =>
        Volatile.Write(ref pendingLeaks, leaks.Count == 0 ? null : new LeakBatch(world, leaks));

    internal void ResetSession()
    {
        Clear();
        Interlocked.Exchange(ref discharge, null);
        Interlocked.Exchange(ref drains, new DrainSession());
        Volatile.Write(ref pendingLeaks, null);
        Volatile.Write(ref indexedRooms, null);
    }

    internal static TideSpillStream[] TakeSpills(GridController world)
    {
        var owner = Volatile.Read(ref instance);
        if (owner == null) return null;
        var batch = Interlocked.Exchange(ref owner.discharge, null);
        return batch != null && batch.World == world ? batch.Streams : null;
    }

    internal static bool IsFlooded(GridController world, WorldGrid grid)
    {
        TideRoomWater owner = Volatile.Read(ref instance);
        FloodSelection current = owner == null ? null : Volatile.Read(ref owner.selection);
        if (current == null || current.World != world || current.World != GridController.World || !current.Cells.Contains(grid))
            return false;

        var atmosphere = AtmosphericsController.World?.GetAtmosphereLocal(grid, allowCrewModules: false);
        if (atmosphere == null || atmosphere.BeingDestroyed || atmosphere.Mode != AtmosphereHelper.AtmosphereMode.World ||
            atmosphere.LiquidVolumeRatio < PrinterFloodFraction)
            return false;

        double capacity = atmosphere.Volume.ToDouble();
        double waterLitres = (atmosphere.GasMixture.Water.Quantity.ToDouble() +
            atmosphere.GasMixture.PollutedWater.Quantity.ToDouble()) * TideSeawater.MolarVolume * atmosphere.LiquidWorldVolumeScale;
        return capacity >= MinimumCellLitres && waterLitres >= capacity * PrinterFloodFraction;
    }

    private static bool CanSimulate => GameManager.GameState == GameState.Running && GameManager.RunSimulation && !NetworkManager.IsClient &&
        AtmosphereHelper.CanWriteAccess && WorldManager.CurrentWorldId == TidePlugin.WorldId;

    // Rooms are indexed when topology changes. The waterline can move between
    // evaluations, so cache the high-water footprint and test depth each mix.
    private static double SeaFraction(Grid3 position)
    {
        var center = position.ToVector3();
        return Math.Clamp((TideSchedule.SeaLevelAt(center.x) - center.y + 1d) / 2d, 0d, 1d);
    }

    private static bool BelowSea(Grid3 position) => SeaFraction(position) > 0d;

    private static void BeforeRoomChecks(Rooms.RoomEvaluator __instance)
    {
        TideRoomWater owner = Volatile.Read(ref instance);
        if (owner == null)
            return;

        owner.roomsBeforeCheck = null;
        owner.waveBeforeCheck = null;
        if (__instance.Pause || __instance.PendingCount == 0 || !CanSimulate)
            return;

        RoomController rooms = GridController.World?.RoomController;
        if (rooms == null)
            return;

        try
        {
            // The evaluator can replace a whole Room on a harmless wall edit. Compare
            // occupied positions so existing rooms (including loaded ones) stay drained.
            owner.previouslySealed.Clear();
            foreach (var entry in rooms.RoomLookup)
                if (RoomController.IsRoomValid(entry.Value))
                    owner.previouslySealed.Add(entry.Key);
            owner.waveBeforeCheck = Volatile.Read(ref owner.selection);
            owner.roomsBeforeCheck = rooms;
        }
        catch (Exception exception)
        {
            owner.LogFailure(exception);
        }
    }

    // Sample before the game's own redistribution. A neighboring full cell can
    // wet a new cell before the postfix, especially below an open roof hatch.
    private static void BeforeMixing(AtmosphericsController __instance)
    {
        var owner = Volatile.Read(ref instance);
        if (owner == null || __instance != AtmosphericsController.World || !CanSimulate) return;
        var current = Volatile.Read(ref owner.selection);
        if (current == null || current.World != GridController.World) return;
        var surge = current.Surge;
        surge.Unreached.Clear();
        try
        {
            foreach (var grid in current.Cells)
            {
                if (surge.Crossing.ContainsKey(grid)) continue;
                // Preserve the original level until this branch arrives, even
                // if native mixing runs several times before the crossing.
                if (!surge.Before.TryGetValue(grid, out float initial))
                    initial = __instance.GetAtmosphereLocal(grid, false)?.LiquidVolumeRatio ?? 0f;
                surge.Unreached.Add(grid, initial);
            }
            (surge.Before, surge.Unreached) = (surge.Unreached, surge.Before);
        }
        catch (Exception ex)
        {
            owner.LogFailure(ex);
        }
    }

    private static void RefillAfterMixing(AtmosphericsController __instance)
    {
        TideRoomWater owner = Volatile.Read(ref instance);
        if (owner == null || __instance != AtmosphericsController.World)
            return;

        var previousRooms = owner.roomsBeforeCheck;
        var previousWave = owner.waveBeforeCheck;
        owner.roomsBeforeCheck = null;
        owner.waveBeforeCheck = null;

        var current = Volatile.Read(ref owner.selection);
        var world = GridController.World;
        if (world?.RoomController == null || !CanSimulate)
            return;

        bool evaluated = previousRooms == world.RoomController;
        bool refresh = evaluated || Volatile.Read(ref owner.indexedRooms) != world.RoomController;
        var leaks = Interlocked.Exchange(ref owner.pendingLeaks, null);
        var drains = Volatile.Read(ref owner.drains);
        var wave = current?.World == world ? current.Cells : null;
        // Finite water keeps moving between room evaluations, including after
        // the wave has receded and above the ocean's high-water mark.
        try
        {
            var streams = owner.flow.Step(__instance, world, wave);
            Interlocked.Exchange(ref owner.discharge, new Discharge(world, streams));
        }
        catch (Exception exception)
        {
            owner.LogFailure(exception);
        }
        if (!refresh && owner.submerged.Count == 0 && current == null && leaks == null)
        {
            owner.PublishCurrents(__instance, world, wave, drains);
            return;
        }

        // Mixing is complete. Native reactions, submersion, machines and saves will
        // all see the same finite supply in the room's own atmospheres.
        var displacedGas = GasMixtureHelper.Create();
        try
        {
            if (refresh)
                owner.RefreshRooms(__instance, world, evaluated, previousWave, current, ref displacedGas);
            if (owner.submerged.Count > 0)
                owner.RefillConnected(__instance, world, owner.submerged, null, ref displacedGas);
            if (current?.World == world)
                owner.RefillConnected(__instance, world, current.Cells, current, ref displacedGas);
            if (leaks?.World == world)
                foreach (var leak in leaks.Leaks)
                {
                    // Repairs and topology changes can precede this worker tick.
                    if (WaveImpact.LeakRate(leak.Damage) > 0d &&
                        RoomController.IsRoomValid(world.RoomController.GetRoom(leak.Inside)) &&
                        world.RoomController.GetRoom(leak.Outside) == null)
                        owner.TryFill(__instance, world, leak.Inside, ref displacedGas, full: true, limitLitres: leak.Litres);
                }
        }
        catch (Exception exception)
        {
            owner.LogFailure(exception);
        }

        owner.PublishCurrents(__instance, world, wave, drains);
        if (displacedGas.GetTotalMolesGasses > MoleQuantity.Zero)
        {
            try
            {
                PlanetaryAtmosphereSimulation.GiveToGlobal(displacedGas);
            }
            catch (Exception exception)
            {
                owner.LogFailure(exception);
            }
        }
    }

    private void RefreshRooms(AtmosphericsController atmospheres, GridController world, bool evaluated,
        FloodSelection previousWave, FloodSelection current, ref GasMixture displacedGas)
    {
        var rooms = world.RoomController;
        // Removing a frame inside a sealed base adds an air cell to an existing
        // room. It never contained ocean water. Real wave water is tracked separately.
        existingRooms.Clear();
        if (evaluated)
            foreach (Grid3 position in previouslySealed)
            {
                var room = rooms.GetRoom(position);
                if (RoomController.IsRoomValid(room))
                    existingRooms.Add(room);
            }

        submerged.Clear();
        foreach (var entry in rooms.RoomLookup)
        {
            if (!RoomController.IsRoomValid(entry.Value))
                continue;

            var grid = new WorldGrid(entry.Key);
            if (entry.Key.y <= (TideSchedule.SeaLevel - 1f) * 10f)
                submerged.Add(grid);
            if (!evaluated || previouslySealed.Contains(entry.Key))
                continue;

            if ((previousWave?.World == world && previousWave.Cells.Contains(grid)) ||
                (current?.World == world && current.Cells.Contains(grid)))
            {
                // Closing the breach traps what arrived. A dry back room
                // must not suddenly fill just because it is now sealed.
                if (atmospheres.GetAtmosphereLocal(grid, allowCrewModules: false)?.LiquidVolumeRatio >= .97f)
                    TryFill(atmospheres, world, grid, ref displacedGas, full: true);
            }
            else if (!existingRooms.Contains(entry.Value))
            {
                double fraction = SeaFraction(entry.Key);
                if (fraction > 0d)
                    TryFill(atmospheres, world, grid, ref displacedGas, full: true, fraction: fraction);
            }
        }
        existingRooms.Clear();
        Volatile.Write(ref indexedRooms, rooms);
    }


    private void TryFill(AtmosphericsController atmospheres, GridController world, WorldGrid grid,
        ref GasMixture displacedGas, bool full, double fraction = 1d, double limitLitres = double.PositiveInfinity)
    {
        try
        {
            FillCell(atmospheres, world, grid, ref displacedGas, full, fraction, limitLitres);
        }
        catch (Exception exception)
        {
            LogFailure(exception);
        }
    }

    private static double Capacity(double cellVolume, double minimumGas) =>
        cellVolume - minimumGas - HeadspaceRoundingMargin;

    private static double FillTarget(double cellVolume, double minimumGas, bool full, double fraction) =>
        Math.Min(Capacity(cellVolume, minimumGas), cellVolume * (full ? fraction : Math.Min(FillFraction, fraction)));

    private static void FillCell(AtmosphericsController atmospheres, GridController world, WorldGrid grid,
        ref GasMixture displacedGas, bool full, double fraction, double limitLitres)
    {
        // Don't allocate air or expel room gas to replace water that
        // would be absorbed at the next mix.
        if (TideSoil.Touches(world, grid)) return;
        Atmosphere atmosphere = atmospheres.GetAtmosphereLocal(grid, allowCrewModules: false);
        bool needsCellCheck = atmosphere != null;
        if (!needsCellCheck)
        {
            if (!CanFillCell(world, grid) || AtmosphereHelper.GetWorldVolume(grid.Value.ToVector3()).ToDouble() < MinimumCellLitres)
                return;
            atmosphere = atmospheres.CloneGlobalAtmosphere(grid, allowCrewModules: false);
        }
        if (atmosphere == null || atmosphere.BeingDestroyed || atmosphere.Mode != AtmosphereHelper.AtmosphereMode.World ||
            atmosphere.ParentGridController != world)
            return;

        double cellVolume = atmosphere.Volume.ToDouble();
        double minimumGas = Atmosphere.GetMinimumGasVolume(atmosphere.Mode).ToDouble();
        double liquidVolume = atmosphere.GasMixture.VolumeLiquids.ToDouble();
        double scale = atmosphere.LiquidWorldVolumeScale;
        double existingLiquids = liquidVolume * scale;
        double targetLiquids = Math.Min(FillTarget(cellVolume, minimumGas, full, fraction), existingLiquids + limitLitres);
        // A partial step can leave a fraction of a litre to fill. Finish
        // that last increment while still ignoring floating-point noise.
        if (!double.IsFinite(cellVolume) || cellVolume < MinimumCellLitres ||
            targetLiquids - existingLiquids < MinimumFillIncrement)
            return;
        if (needsCellCheck && !CanFillCell(world, grid))
            return;

        GasMixture mix = atmosphere.GasMixture;
        double waterMoles = WaterMolesToFill(targetLiquids, liquidVolume, mix.GetTotalMolesLiquids.ToDouble(),
            scale, TideSeawater.MolarVolume, TideSeawater.WorldScale);
        if (waterMoles <= 0d)
            return;

        var waterTemperature = TideOceanTemperature.Current;
        double originalTemperature = mix.Temperature.ToDouble();
        double oldHeadspace = Math.Max(minimumGas, cellVolume - existingLiquids);
        TideSeawater.Add(ref mix, waterMoles, waterTemperature);

        double filledLitres = mix.VolumeLiquids.ToDouble() * mix.InWorldLiquidVolumeMultiplier();
        if (!double.IsFinite(filledLitres) || filledLitres <= existingLiquids || filledLitres > targetLiquids + HeadspaceRoundingMargin ||
            filledLitres > cellVolume - minimumGas)
            return;

        // Let the incoming water displace air instead of squeezing it into the remaining headspace.
        double gasRatio = GasRetention(oldHeadspace, cellVolume - filledLitres, originalTemperature, waterTemperature.ToDouble());
        GasMixture expelled = mix.Remove(mix.GetTotalMolesGasses * (1d - gasRatio), AtmosphereHelper.MatterState.Gas);
        atmosphere.GasMixture = mix;
        atmosphere.UpdateCache();
        displacedGas.Add(expelled);
    }

    private static bool CanFillCell(GridController world, WorldGrid grid)
    {
        Cell cell = world.GetCell(grid);
        return !Cell.IsInCrewModule(cell, out _) && cell?.IsOpenAir(allowCrewModules: false) != false;
    }

    internal static double GasRetention(double oldHeadspace, double newHeadspace, double originalTemperature,
        double waterTemperature)
    {
        if (!(oldHeadspace > 0d) || !double.IsFinite(originalTemperature) || originalTemperature <= 0d)
            return 0d;
        return Math.Clamp(newHeadspace / oldHeadspace * (originalTemperature / Math.Max(originalTemperature, waterTemperature)), 0d, 1d);
    }

    private void LogFailure(Exception exception)
    {
        if (Interlocked.Exchange(ref loggedFailure, 1) == 0)
            Debug.LogWarning($"Miller's Tide skipped a flooded cell. {exception}");
    }

    public void Dispose()
    {
        ResetSession();
        Interlocked.CompareExchange(ref instance, null, this);
        patches.UnpatchSelf();
    }

    private sealed class FloodSelection
    {
        internal readonly GridController World;
        internal readonly HashSet<WorldGrid> Cells;
        internal readonly Dictionary<Grid3, double> Inlets;
        internal readonly HashSet<Grid3> InletCells;
        internal readonly double FirstInlet;

        internal readonly SurgeState Surge;

        internal FloodSelection(GridController world, ICollection<WorldGrid> heldCells, Dictionary<Grid3, double> inlets, SurgeState surge)
        {
            World = world;
            Cells = new HashSet<WorldGrid>(heldCells);
            Inlets = inlets == null ? null : new Dictionary<Grid3, double>(inlets);
            FirstInlet = double.PositiveInfinity;
            if (Inlets != null)
            {
                // Sparse openings often feed hundreds of interior cells.
                // Index the possible first cells once per published crest.
                // The worker still validates live doors and air links.
                if (Inlets.Count * 2 < Cells.Count) InletCells = new HashSet<Grid3>();
                foreach (var inlet in Inlets)
                {
                    if (double.IsFinite(inlet.Value)) FirstInlet = Math.Min(inlet.Value, FirstInlet);
                    if (InletCells == null) continue;
                    if (TideFloodEntrances.TryGetSides(inlet.Key, out var a, out var b))
                    {
                        InletCells.Add(a);
                        InletCells.Add(b);
                    }
                    else InletCells = null;
                }
            }
            Surge = surge;
        }
    }
}
