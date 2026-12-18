using System.Reflection;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects.Electrical;

namespace MillersTide
{
    internal static class TidePlugin { internal const string ModId = "test", WorldId = "MillerTide"; }
    internal static class TideLightningRodBuildable { internal const string StructureName = "StructureMillerTideLightningRod"; }
}

namespace Assets.Scripts
{
    internal static class GameManager
    {
        internal static bool RunSimulation = true;
        internal static float GameTickSpeedSeconds = .5f;
    }
    internal static class WorldManager { internal static string CurrentWorldId = MillersTide.TidePlugin.WorldId; }
}

namespace Assets.Scripts.Networking
{
    internal static class NetworkManager { internal static bool IsClient; }
}

namespace Assets.Scripts.Networks
{
    internal sealed class CableNetwork
    {
        internal bool BeingDestroyed;
        internal bool Valid = true;
        internal bool IsNetworkValid() => Valid;
    }
    internal static class ElectricityManager { public static void ElectricityTick() { } }
}

namespace Assets.Scripts.Objects.Pipes
{
    internal class Device
    {
        internal string PrefabName;
        internal bool IsBeingDestroyed, IsBroken, IsCursor;
        internal bool IsStructureCompleted = true;
        internal CableNetwork PowerCableNetwork;
        public static implicit operator bool(Device rod) => rod is not null;
    }
}

namespace Assets.Scripts.Objects.Electrical
{
    internal sealed class RadioscopicThermalGenerator : Pipes.Device
    {
        public float GetGeneratedPower(CableNetwork output) => 4000f;
    }
}

// Hook the actual production callbacks in the same order as a native power solve.
namespace HarmonyLib
{
    internal static class AccessTools
    {
        internal static MethodInfo DeclaredMethod(Type type, string name, Type[] args) => type.GetMethod(name, args);
    }
    internal sealed class HarmonyMethod(Type type, string name)
    {
        internal readonly MethodInfo Method = type.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
    }
    internal sealed class Harmony
    {
        internal delegate bool Supply(RadioscopicThermalGenerator rod, CableNetwork output, ref float watts);
        internal static Supply Query;
        internal static Action Prepare, Finish;
        internal Harmony(string id) { }
        internal void Patch(MethodInfo target, HarmonyMethod prefix, HarmonyMethod finalizer = null)
        {
            if (target.DeclaringType == typeof(ElectricityManager))
            {
                Prepare = prefix.Method.CreateDelegate<Action>();
                Finish = finalizer.Method.CreateDelegate<Action>();
            }
            else Query = prefix.Method.CreateDelegate<Supply>();
        }
        internal void UnpatchSelf() { }
    }
}
