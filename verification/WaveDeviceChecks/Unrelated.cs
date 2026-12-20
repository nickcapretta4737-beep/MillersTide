// Unrelated partials and game systems. Flood membership and water depth are controlled independently.
using UnityEngine;
namespace MillersTide
{
    internal static class TidePlugin { public const string WorldId = "MillerTide"; }
    internal static class TideFirstLanding
    {
        internal static Structure Ghost;
        internal static bool IsGhost(Structure target) => Ghost == target;
    }
    internal static class TideArrivalProtection
    {
        internal static readonly HashSet<long> Ids = [];
        internal static bool Protects(Thing target) => target && Ids.Contains(target.ReferenceId);
    }
    internal static class TideRoomWater
    {
        public static readonly Dictionary<WorldGrid, float> Held = [], Surface = [];
        public static bool IsFlooded(GridController world, WorldGrid grid) =>
            Held.ContainsKey(grid) && Surface.ContainsKey(grid);
    }
    internal static class TideWaterMotion
    {
        public static float LiquidSurface(AtmosphericsController atmos, Grid3 grid) =>
            TideRoomWater.Surface.GetValueOrDefault(new WorldGrid(grid), float.NegativeInfinity);
    }
    internal static class TideFloodPrinterDamage
    {
        public static bool IsPrinter(Structure structure) => structure.PrefabName == "StructureAutolathe";
        public static void Apply(Structure s, GridController w, HashSet<long> ids) => ids.Add(s.ReferenceId);
    }
    internal class TideShoreForage { public void Deposit(long pass, Vector3 n, float start, float end, float sea) { } }
    internal static class TideCoastalSalvage { public const string CratePrefab = "Crate"; }
    internal static class TideDiveRuins
    {
        internal static Structure SiteLocker;
        internal static bool IsSiteLocker(Structure locker) => locker == SiteLocker;
    }
    internal static class TideWind
    {
        internal static Vector3 GetRotorPosition(WindTurbineGenerator turbine) => turbine.Rotor ?? turbine.CenterPosition;
    }
    internal class TideWindAirflow
    {
        public TideWindAirflow(int limit = 192) { }
        public static bool DoorOpen;
        public bool HasOutdoorAir(GridController w, Vector3 p) => DoorOpen;
    }
    internal sealed partial class WaveImpact
    {
        private const float FloodDoorSearchMargin = 12f, FloodShellSearchMargin = 64f;
        internal WaveImpact(Action<Human, Vector3, float, long> notify = null) => _notifyPlayerHit = notify;
        readonly HashSet<long> _floodDamagedPrinterIds = [];
        readonly HashSet<WorldGrid> _surgeWaterCells = [];
        readonly Dictionary<WorldGrid, float> _floodedCells = TideRoomWater.Held;
        internal bool CheckWashIn(WorldGrid grid) => TryWashIn(grid);
        void ResetStructureContacts() { }
        void ResetSurgePools() { }
        void StopRoomFlooding() { }
        void RestoreRoomFlooding(TidePersistedWaveState state) { }
        object CaptureFloodedCells() => null;
        object CaptureFloodDamagedPrinterIds() => _floodDamagedPrinterIds.ToArray();
        bool BeginFloodSearch(float front) => false;
        void ReleaseRoomFlooding(float front) { }
        void CollectStructureImpactWitnesses(Vector3 n, float start, float end) { }
        void CollectCableContacts(Cable c, Vector3 n, float start, float end, float top) { }
        void CollectFloodEntrance(Door d, float dist, float front, float y, float top) { }
        void CollectFloodSupport(Structure s, float dist, float front, float y, float top) { }
        void ApplyCableHit(Cable cable, Vector3 p, Vector3 n) { }
        float RecordStructureContact(Structure s, Vector3 p, Vector3 n, Vector3 a, float sea, float height, float psi) => -1;
        void NotifyStructureImpactWitnesses(long pass) { }
        void ApplyRoomFlooding(Vector3 n, float front, float top, bool refresh) { }
        bool InsideBreach(Vector3 point) => _floodedCells.ContainsKey(new WorldGrid(point));
        void RetainSurgePools(Vector3 n, float start, float end, float sea, float height) { }
    }
    internal record TidePersistedCell(int X, int Y, int Z);
    internal record TidePersistedBreach(TidePersistedCell Cell, int AttemptsLeft);
    internal class TidePersistedWaveState
    {
        public long[] PlayerSeenIds, PlayerHitIds;
        public long[] LockerDropIds = [];
        public TidePersistedCell[] WetCells, SurgeCells;
        public TidePersistedBreach[] PendingBreaches;
        public object FloodedCells, FloodDamagedPrinterIds;
    }
}
internal class SolarPanelArm
{
    public Transform Cells;
    public static implicit operator bool(SolarPanelArm obj) => obj != null;
}
namespace HarmonyLib
{
    internal static class AccessTools
    {
        public static System.Reflection.FieldInfo DeclaredField(Type type, string field) => null;
    }
}
internal static class OrbitalSimulation { public static class System { public static double TotalRealTimeSeconds; } }
internal class AtmosphericsController
{
    public static readonly AtmosphericsController World = new();
    public readonly Dictionary<WorldGrid, Atmosphere> Cells = [];
    public Atmosphere GetAtmosphereLocal(WorldGrid grid, bool allowCrewModules) => Cells.GetValueOrDefault(grid);
    public Atmosphere CloneGlobalAtmosphere(WorldGrid grid, bool allowCrewModules) => null;
}
internal class Atmosphere
{
    public bool BeingDestroyed;
    public bool IsAwaitingEvent;
    public float PressureGassesAndLiquids;
    public AtmosphereHelper.AtmosphereMode Mode;
    public Room Room;
    public Unit Volume, TotalVolumeLiquids;
    public GasMixture LastAdded;
}
internal static class AtmosphereHelper
{
    public enum AtmosphereMode { World }
    public static Unit GetWorldVolume(Vector3 p) =>
        AtmosphericsController.World.Cells.GetValueOrDefault(new WorldGrid(p))?.Volume ?? default;
}
internal readonly record struct Unit(double Value)
{
    public float ToFloat() => (float)Value;
    public double ToDouble() => Value;
    public static Unit operator -(Unit a, Unit b) => new(a.Value - b.Value);
}
internal static class Chemistry { public enum GasType { Water, PollutedWater } }
internal record MoleQuantity(double Value)
{
    public static readonly MoleQuantity Zero = new(0d);
    public static bool operator >(MoleQuantity a, MoleQuantity b) => a.Value > b.Value;
    public static bool operator <(MoleQuantity a, MoleQuantity b) => a.Value < b.Value;
}
internal readonly record struct MoleEnergy(double Value);
internal record struct Mole(Chemistry.GasType Gas, MoleQuantity Amount, MoleEnergy Energy)
{
    public MoleQuantity Quantity => Amount ?? MoleQuantity.Zero;
    public void Clear() => this = new(Gas, MoleQuantity.Zero, default);
    public static Unit MolarVolume(Chemistry.GasType gas) => new(.018d);
    public static double SpecificHeat(Chemistry.GasType gas) => gas == Chemistry.GasType.Water ? 75d : 74d;
}
internal readonly record struct TemperatureKelvin(double Value) { public double ToDouble() => Value; }
internal static class PlanetaryAtmosphereSimulation
{
    public static TemperatureKelvin AggregateTemperature;
    public static bool IsInSpaceAtmosphere(WorldGrid grid) => grid.Value.y >= 4500;
}
internal static class MoleHelper { public static double GetInWorldVolumeMultiplier(Chemistry.GasType type) => 500d; }
internal class GasMixture
{
    public Mole Water, PollutedWater;
    public double TotalEnergy => Water.Energy.Value + PollutedWater.Energy.Value;
    public double HeatCapacity => Water.Amount.Value * 75d + PollutedWater.Amount.Value * 74d;
    public void Add(Mole mole)
    {
        if (mole.Gas == Chemistry.GasType.Water) Water = mole;
        else PollutedWater = mole;
    }
}
internal static class GasMixtureHelper { public static GasMixture Create() => new(); }
internal static class IdealGas
{
    public static MoleEnergy Energy(TemperatureKelvin t, double specificHeat, MoleQuantity amount) =>
        new(t.Value * specificHeat * amount.Value);
}
internal static class AtmosphericEventInstance { public static void CreateAdd(Atmosphere a, GasMixture mix) => a.LastAdded = mix; }
