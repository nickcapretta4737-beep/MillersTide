using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Util;
using MillersTide;
using static Assets.Scripts.Atmospherics.Chemistry.GasType;

namespace MillersTide
{
    internal static class TidePlugin
    {
        internal const string ModId = "miller", WorldId = "MillerTide";
        internal static bool IsWorldSession() => WorldManager.CurrentWorldId == WorldId &&
            GameManager.GameState is GameState.Running or GameState.Paused;
    }
}

namespace Assets.Scripts
{
    public static class GameManager
    {
        public static bool RunSimulation = true;
        public static GameState GameState = GameState.Running;
        public static float GameTickSpeedSeconds = 0.5f;
    }
    public static class WorldManager
    {
        public static string CurrentWorldId = TidePlugin.WorldId;
        public static bool HasGravityAtHeight(float y) => y < 500f;
        public static float WorldGravity = -12.75f;
    }
    public class AtmosphericsController
    {
        public static AtmosphericsController World = new();
        public readonly Dictionary<WorldGrid, Atmosphere> Atmospheres = new();
        public void DoAtmosphereMixJobs() { }
        public int LocalLookups;
        public Atmosphere GetAtmosphereLocal(WorldGrid grid, bool allowCrewModules)
        {
            LocalLookups++;
            return Atmospheres.GetValueOrDefault(grid);
        }
        public Atmosphere CloneGlobalAtmosphere(WorldGrid grid, bool allowCrewModules) =>
            Atmospheres[grid] = new Atmosphere(GridController.World, 8000d, 350d, 280d) { WorldGrid = grid };
    }
    public static class PlanetaryAtmosphereSimulation
    {
        public static bool IsInSpaceAtmosphere(WorldGrid grid) => grid.Value.y >= 4500;
        public static TemperatureKelvin AggregateTemperature;
        public static double Vented;
        public static Atmosphere ReadOnlyGlobal(WorldGrid grid) => new(GridController.World, 8000, 350, 280);
        public static void GiveToGlobal(GasMixture gas) => Vented += gas.GetTotalMolesGasses.ToDouble();
    }
    public static class AtmosphericEventInstance
    {
        public static readonly HashSet<WorldGrid> Pending = new();
        public static bool IsGridAwaiting(WorldGrid grid) => Pending.Contains(grid);
    }
}

namespace Assets.Scripts.Networking
{
    public static class NetworkManager { public static bool IsClient; }
}

namespace Assets.Scripts.Atmospherics
{
    public static class AtmosphericsManager
    {
        public static readonly Pool AllAtmospheres = new();
        public static int WorldAtmospheresCount => AtmosphericsController.World.Atmospheres.Count;
        public static Atmosphere CloneGlobalAtmosphereThreadSafe(WorldGrid grid, bool setStateActive = false) =>
            AtmosphericsController.World.GetAtmosphereLocal(grid, false) ??
            AtmosphericsController.World.CloneGlobalAtmosphere(grid, false);
        public sealed class Pool
        {
            public IEnumerable<Atmosphere> Active() => AtmosphericsController.World.Atmospheres.Values;
        }
    }
    [Flags]
    public enum LiquidFlowDirection : byte
    {
        None = 0, LeftFlowIn = 1, RightFlowIn = 2, ForwardFlowIn = 4, BackFlowIn = 8,
        LeftFlowOut = 16, RightFlowOut = 32, ForwardFlowOut = 64, BackFlowOut = 128
    }
    public static class Chemistry { public enum GasType { Water, PollutedWater, LiquidOxygen, LiquidHydrochloricAcid, Nitrogen, Steam } }
    public static class LiquidSolver { public const double LiquidRenderThresholdLitres = .3; }
    public static class AtmosphereHelper
    {
        public static bool CanWriteAccess = true;
        public enum AtmosphereMode { World, Thing, Global, Network }
        public enum MatterState { Gas, Liquid, All }
        public static Quantity GetWorldVolume(UnityEngine.Vector3 point) =>
            new(point.y * 10f <= GridController.World.GroundY ? 0d : 8000d);
    }
    public readonly record struct Quantity(double Value) { public double ToDouble() => Value; }
    public readonly record struct TemperatureKelvin(double Value) { public double ToDouble() => Value; }
    public readonly record struct MoleQuantity(double Value)
    {
        public static MoleQuantity Zero => new(0d);
        public double ToDouble() => Value;
        public static MoleQuantity operator *(MoleQuantity lhs, double rhs) => new(lhs.Value * rhs);
        public static bool operator >(MoleQuantity a, MoleQuantity b) => a.Value > b.Value;
        public static bool operator <(MoleQuantity a, MoleQuantity b) => a.Value < b.Value;
    }
    public readonly record struct MoleEnergy(double Value);
    public record struct Mole(Chemistry.GasType Type, MoleQuantity Quantity, MoleEnergy Energy)
    {
        public bool WillFreeze() => Quantity.Value > 0d && Energy.Value / Quantity.Value <= 276.15d;
        public void Clear() => this = new(Type, default, default);
        public static double SpecificHeat(Chemistry.GasType type) => 1d;
        public static Quantity MolarVolume(Chemistry.GasType type) =>
            new(type is Water or PollutedWater ? .018d : type == LiquidHydrochloricAcid ? .028d : .03d);
        public static Mole Combine(Mole a, Mole b) => new(b.Type, new(a.Quantity.Value + b.Quantity.Value),
            new(a.Energy.Value + b.Energy.Value));
    }
    public static class MoleHelper
    {
        public static double GetInWorldVolumeMultiplier(Chemistry.GasType type) => type == LiquidOxygen ? 20d : 50d;
    }
    public static class IdealGas
    {
        public static MoleEnergy Energy(TemperatureKelvin temperature, double specificHeat, MoleQuantity moles) =>
            new(temperature.Value * specificHeat * moles.Value);
    }
    public struct GasMixture
    {
        public Mole Water, PollutedWater, LiquidOxygen, LiquidHydrochloricAcid, Gas;
        private double AllWater => Water.Quantity.Value + PollutedWater.Quantity.Value;
        public Quantity VolumeLiquids => new(AllWater * Mole.MolarVolume(Chemistry.GasType.Water).Value +
            LiquidHydrochloricAcid.Quantity.Value * Mole.MolarVolume(Chemistry.GasType.LiquidHydrochloricAcid).Value +
            LiquidOxygen.Quantity.Value * Mole.MolarVolume(Chemistry.GasType.LiquidOxygen).Value);
        public MoleQuantity GetTotalMolesLiquids => new(AllWater + LiquidOxygen.Quantity.Value + LiquidHydrochloricAcid.Quantity.Value);
        public MoleQuantity GetTotalMolesGasses => Gas.Quantity;
        public TemperatureKelvin Temperature => new((Gas.Energy.Value + Water.Energy.Value + PollutedWater.Energy.Value +
            LiquidOxygen.Energy.Value + LiquidHydrochloricAcid.Energy.Value) /
            Math.Max(1e-5d, GetTotalMolesGasses.Value + GetTotalMolesLiquids.Value));
        public double InWorldLiquidVolumeMultiplier() => GetTotalMolesLiquids.Value == 0d ? 1d :
            ((AllWater + LiquidHydrochloricAcid.Quantity.Value) * MoleHelper.GetInWorldVolumeMultiplier(Chemistry.GasType.Water) +
            LiquidOxygen.Quantity.Value * MoleHelper.GetInWorldVolumeMultiplier(Chemistry.GasType.LiquidOxygen)) / GetTotalMolesLiquids.Value;
        public void Add(Mole addition)
        {
            if (addition.Type == Chemistry.GasType.Water)
                Water = Mole.Combine(Water, addition);
            else if (addition.Type == Chemistry.GasType.PollutedWater)
                PollutedWater = Mole.Combine(PollutedWater, addition);
            else if (addition.Type == Chemistry.GasType.LiquidOxygen)
                LiquidOxygen = Mole.Combine(LiquidOxygen, addition);
            else if (addition.Type == Chemistry.GasType.LiquidHydrochloricAcid)
                LiquidHydrochloricAcid = Mole.Combine(LiquidHydrochloricAcid, addition);
            else
                Gas = Mole.Combine(Gas, addition);
        }
        public void Add(GasMixture addition)
        {
            if (addition.Gas.Quantity.Value != 0d) Add(addition.Gas);
            if (addition.Water.Quantity.Value != 0d) Add(addition.Water);
            if (addition.PollutedWater.Quantity.Value != 0d) Add(addition.PollutedWater);
            if (addition.LiquidOxygen.Quantity.Value != 0d) Add(addition.LiquidOxygen);
            if (addition.LiquidHydrochloricAcid.Quantity.Value != 0d) Add(addition.LiquidHydrochloricAcid);
        }
        private static Mole Take(ref Mole source, double fraction)
        {
            var part = new Mole(source.Type, source.Quantity * fraction, new(source.Energy.Value * fraction));
            source = new(source.Type, new(source.Quantity.Value - part.Quantity.Value),
                new(source.Energy.Value - part.Energy.Value));
            return part;
        }
        public GasMixture Remove(MoleQuantity amount, AtmosphereHelper.MatterState state)
        {
            bool gas = state != AtmosphereHelper.MatterState.Liquid;
            bool liquid = state != AtmosphereHelper.MatterState.Gas;
            double total = (gas ? Gas.Quantity.Value : 0d) + (liquid ? GetTotalMolesLiquids.Value : 0d);
            double fraction = total <= 0d ? 0d : Math.Clamp(amount.Value / total, 0d, 1d);
            var taken = new GasMixture();
            if (gas) taken.Gas = Take(ref Gas, fraction);
            if (liquid)
            {
                taken.Water = Take(ref Water, fraction);
                taken.PollutedWater = Take(ref PollutedWater, fraction);
                taken.LiquidOxygen = Take(ref LiquidOxygen, fraction);
                taken.LiquidHydrochloricAcid = Take(ref LiquidHydrochloricAcid, fraction);
            }
            return taken;
        }
    }
    public static class GasMixtureHelper { public static GasMixture Create() => default; }
    public enum AtmosLifeState { Active, MarkedForRemoval }
    public class Atmosphere
    {
        public readonly GridController ParentGridController;
        public WorldGrid WorldGrid { get; init; }
        public LiquidFlowDirection LiquidFlow { get; set; }
        public AtmosLifeState AtmosLifeState = AtmosLifeState.Active;
        public readonly List<Grid3> OpenNeighbors = new();
        public readonly List<Grid3> ClosedNeighbors = new();
        public bool BeingDestroyed;
        public AtmosphereHelper.AtmosphereMode Mode = AtmosphereHelper.AtmosphereMode.World;
        public readonly Quantity Volume;
        public GasMixture GasMixture;
        public double LiquidWorldVolumeScale => GasMixture.InWorldLiquidVolumeMultiplier();
        public int VolumeReads;
        public Quantity TotalVolumeLiquids
        {
            get
            {
                VolumeReads++;
                return new(LiquidWorldVolumeScale * GasMixture.VolumeLiquids.Value);
            }
        }
        public float LiquidVolumeRatio => (float)(TotalVolumeLiquids.Value / Volume.Value);
        public Quantity PressureGasses => new(Pressure);
        public double Pressure => GasMixture.GetTotalMolesGasses.Value * GasMixture.Temperature.Value / GetGasVolume().Value;
        public Atmosphere(GridController world, double volume, double gas, double kelvin)
        {
            ParentGridController = world;
            Volume = new(volume);
            GasMixture.Gas = new(Nitrogen, new(gas), new(gas * kelvin));
        }
        public static Quantity GetMinimumGasVolume(AtmosphereHelper.AtmosphereMode mode) =>
            new((double)0.1f * (mode == AtmosphereHelper.AtmosphereMode.World ? 100d : 1d));
        public Quantity GetGasVolume() => new(Math.Max(GetMinimumGasVolume(Mode).Value, Volume.Value - TotalVolumeLiquids.Value));
        public void GetOpenAirNeighbors(Span<Grid3> bufClosed, Span<Grid3> bufOpen)
        {
            OpenNeighbors.Clear();
            ClosedNeighbors.Clear();
            Span<UnityEngine.Vector3> samples = stackalloc UnityEngine.Vector3[4];
            foreach (var direction in Grid3.Cardinal)
            {
                Grid3 other = WorldGrid.Value + direction;
                if (ParentGridController.SparseOutdoorGrid)
                {
                    var face = WorldGrid.Value.Middle(other);
                    if (ParentGridController.GetCell(WorldGrid)?.IsOpenAir(false) != false &&
                        ParentGridController.GetCell(other)?.IsOpenAir(false) != false &&
                        ParentGridController.GetFaceStructures(face).All(p => p.CanAirPass) &&
                        ParentGridController.IsVoxelFaceOpen(WorldGrid.Value, other, face, samples))
                        OpenNeighbors.Add(other);
                    else
                        ClosedNeighbors.Add(other);
                    continue;
                }
                var adjacent = AtmosphericsController.World.GetAtmosphereLocal(new WorldGrid(other), false);
                if (adjacent?.OpenNeighbors.Contains(WorldGrid.Value) == true)
                    OpenNeighbors.Add(other);
            }
        }
        public int CacheUpdates;
        public double CachedLitres;
        public void UpdateCache()
        {
            CacheUpdates++;
            CachedLitres = TotalVolumeLiquids.Value;
        }
    }
}

namespace HarmonyLib
{
    public sealed class Harmony
    {
        public Harmony(string _) { }
        public void Patch(MethodInfo original, HarmonyMethod prefix = null, HarmonyMethod postfix = null)
        {
            ArgumentNullException.ThrowIfNull(original);
        }
        public void UnpatchSelf() { }
    }
    public sealed class HarmonyMethod { public HarmonyMethod(Type type, string method) { } }
    public static class AccessTools
    {
        public static MethodInfo DeclaredMethod(Type type, string name) => type.GetMethod(name);
    }
}
namespace UnityEngine
{
    public static class Debug { public static void LogWarning(string message) => throw new Exception(message); }
}
