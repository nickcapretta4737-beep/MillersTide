using System;
using System.Collections.Generic;
using System.Reflection;

// Model only the API surface consumed by the linked production code. The driver invokes
// Harmony callbacks in native order and controls external pumps, valves and pressure.
public static class PlanetaryAtmosphereSimulation { public const float SpaceHeight = 1600; }

namespace MillersTide
{
    internal static class TidePlugin { internal const string ModId = "test"; internal const string WorldId = "MillerTide"; }
    internal static class TideSchedule { internal const float SeaLevel = 18; }
    internal static class TidePipeOverflow { internal static double LiquidLimit(double volume) => Math.Min(.95d * volume, volume - .11d); }
    internal static class TideOverflowBuildable
    {
        internal static bool IsEmitter(Assets.Scripts.Objects.Pipes.FloorDrain drain) => drain.Emitter;
    }
    internal static class TideTidalTurbineBuildable
    {
        internal const string StructureName = "StructureMillerTideTidalTurbine";
        internal const int Inlet = 1;
        internal const int Outlet = 2;
    }
}

namespace HarmonyLib
{
    sealed class Harmony(string id)
    {
        internal string Id => id;
        internal void Patch(MethodInfo target, HarmonyMethod prefix = null, HarmonyMethod postfix = null, HarmonyMethod finalizer = null) { }
        internal void UnpatchSelf() { }
    }
    sealed class HarmonyMethod(Type type, string method)
    {
        internal Type Type => type;
        internal string Method => method;
    }
    static class AccessTools
    {
        internal static MethodInfo DeclaredMethod(Type type, string name, Type[] args) => type.GetMethod(name, args);
    }
}

namespace Assets.Scripts
{
    public static class GameManager { public static bool RunSimulation = true; public static float GameTickSpeedSeconds = 1; }
    public static class WorldManager { public static string CurrentWorldId = MillersTide.TidePlugin.WorldId; }
    public sealed class GridController { public static GridController World = new(); }
}

namespace Assets.Scripts.Networking
{
    public static class NetworkManager { public static bool IsClient; }
}

namespace Assets.Scripts.GridSystem
{
    using Objects.Pipes;
    public sealed class SmallCell
    {
        public Pipe Pipe;
        public Device Device;
        public object Other;
    }
}

namespace Assets.Scripts.Networks
{
    using Atmospherics;
    using Objects.Pipes;
    public sealed class CableNetwork
    {
        public bool BeingDestroyed;
        public readonly List<Device> PowerDeviceList = new();
    }
    public sealed class PipeNetwork
    {
        public readonly Atmosphere Atmosphere = new();
        public Pipe.ContentType NetworkContentType = Pipe.ContentType.Liquid;
        public readonly List<Device> DeviceList = new();
        public readonly List<Member> StructureList = new();
        public bool IsAwaitingEvent;
    }
    public sealed class Member(object thing) { public object GetAsThing { get; } = thing; }
    public static class ElectricityManager { public static void ElectricityTick() { } }
}

namespace Assets.Scripts.Atmospherics
{
    public static class Chemistry { public enum GasType { Water, PollutedWater } }
    public static class AtmosphereHelper { public enum AtmosphereMode { Network, Thing } }
    public readonly record struct VolumeLitres(double Value) { public double ToDouble() => Value; }
    public readonly record struct MoleQuantity(double Value) { public double ToDouble() => Value; }
    public readonly record struct Mole(MoleQuantity Quantity)
    {
        // Intentionally distinct test volumes to catch treating litres as moles.
        public static VolumeLitres MolarVolume(Chemistry.GasType type) => new(type == Chemistry.GasType.Water ? .018 : .020);
    }
    public record struct GasMixture(double WaterMoles, double ThermalJoules = 0,
        double PollutedMoles = 0, double PollutedJoules = 0, double OtherLitres = 0)
    {
        public readonly Mole GetMoleValue(Chemistry.GasType type) =>
            new(new(type == Chemistry.GasType.Water ? WaterMoles : PollutedMoles));
    }
    public sealed class Atmosphere
    {
        public GasMixture GasMixture;
        public VolumeLitres Volume = new(1000);
        public VolumeLitres PressureGassesAndLiquids;
        public VolumeLitres TotalVolumeLiquids => new(GasMixture.WaterMoles * .018 +
            GasMixture.PollutedMoles * .020 + GasMixture.OtherLitres);
        public AtmosphereHelper.AtmosphereMode Mode;
        public bool BeingDestroyed;
        public static VolumeLitres GetMinimumGasVolume(AtmosphereHelper.AtmosphereMode mode) => new(0.1f);
        public GasMixture Remove(MoleQuantity amount, Chemistry.GasType type)
        {
            double stock = GasMixture.GetMoleValue(type).Quantity.Value;
            if (stock <= 0 || amount.Value <= 0) throw new Exception("Attempted to remove absent liquid.");
            double moles = Math.Min(amount.Value, stock);
            bool polluted = type == Chemistry.GasType.PollutedWater;
            double energy = moles / stock * (polluted ? GasMixture.PollutedJoules : GasMixture.ThermalJoules);
            if (polluted)
            {
                GasMixture.PollutedMoles -= moles;
                GasMixture.PollutedJoules -= energy;
                return new GasMixture(0, 0, moles, energy);
            }
            GasMixture.WaterMoles -= moles;
            GasMixture.ThermalJoules -= energy;
            return new GasMixture(moles, energy);
        }
        public void Add(GasMixture liquid) => GasMixture = new GasMixture(GasMixture.WaterMoles + liquid.WaterMoles,
            GasMixture.ThermalJoules + liquid.ThermalJoules, GasMixture.PollutedMoles + liquid.PollutedMoles,
            GasMixture.PollutedJoules + liquid.PollutedJoules, GasMixture.OtherLitres + liquid.OtherLitres);
    }
}

namespace Assets.Scripts.Objects.Pipes
{
    using Atmospherics;
    using Networks;
    public sealed class Port(PipeNetwork network)
    {
        public PipeNetwork PipeNetwork = network;
        public Port GetINetworkedPipe(bool requireConnected) => this;
    }
    public readonly record struct Vector(float y);
    public class Device
    {
        public long ReferenceId = 99;
        public string PrefabName = "Other";
        public bool IsCursor;
        public bool IsBeingDestroyed;
        public bool IsBroken;
        public bool IsStructureCompleted = true;
        public bool OnOff;
        public int Error;
        public bool HasPowerState;
        public bool Powered;
        public bool HasOpenGrid = true;
        public GridSystem.SmallCell SmallCell;
        public Vector Position;
        public GridController GridController = Assets.Scripts.GridController.World;
        public CableNetwork PowerCableNetwork;
        public List<Port> OpenEnds = new();
        public List<PipeNetwork> ConnectedPipeNetworks = new();
        public virtual void OnAtmosphericTick() { }
        public static implicit operator bool(Device device) => device is not null;
    }
    public class Pipe
    {
        public enum ContentType { Gas, Liquid }
        public Vector Position;
        public GridSystem.SmallCell SmallCell;
    }
    public sealed class FloorDrain : Pipe
    {
        public bool IsStructureCompleted = true, HasOpenGrid = true;
        public bool Emitter, IsBeingDestroyed, IsBroken, IsCursor;
        public PipeNetwork PipeNetwork;
    }
    public sealed class StructureInLineTank : Pipe { }
    public sealed class InLineTank : Pipe { }
    public sealed class Tank : Device
    {
        public Pipe.ContentType ContentType = Pipe.ContentType.Liquid;
        public PipeNetwork ConnectedPipeNetwork;
        public Atmosphere InternalAtmosphere = new() { Mode = AtmosphereHelper.AtmosphereMode.Thing };
    }
    public sealed class Valve : Device { }
    public class DeviceInputOutput : Device
    {
        public PipeNetwork InputNetwork;
        public PipeNetwork OutputNetwork;
        public bool IsInputValid => InputNetwork != null && !InputNetwork.IsAwaitingEvent;
        public bool IsOutputValid => OutputNetwork != null && !OutputNetwork.IsAwaitingEvent;
    }
    public sealed class OneWayValve : DeviceInputOutput { }
    public sealed class OneWayValveLever : DeviceInputOutput { }
    public sealed class PipeAnalysizer : Device { }
}

namespace Assets.Scripts.Objects.Electrical
{
    using Networks;
    using Pipes;
    public sealed class RadioscopicThermalGenerator : Device
    {
        public float GetGeneratedPower(CableNetwork network) => 0;
    }
}

namespace Objects.Pipes
{
    public enum VolumePumpFlowDirection { Right = 0, Left = 1 }
    public class VolumePump : Assets.Scripts.Objects.Pipes.DeviceInputOutput
    {
        public VolumePumpFlowDirection PumpDirection { get; set; }
        public float OutputSetting = 1f;
    }
    public sealed class TurboVolumePump : VolumePump { }
    public sealed class PassiveLiquidDrain : Assets.Scripts.Objects.Pipes.Device
    {
        public Assets.Scripts.Atmospherics.Atmosphere NetworkAtmosphere;
    }
}

namespace Objects.Electrical
{
    public sealed class LiquidDrain : Assets.Scripts.Objects.Pipes.Device
    {
        public Assets.Scripts.Networks.PipeNetwork ConnectedPipeNetwork;
    }
}
