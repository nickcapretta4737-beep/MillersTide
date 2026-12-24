using System.Reflection;
using MillersTide;

namespace HarmonyLib;

// Capture and invoke the production prefix without patching Unity.
internal static class AccessTools
{
    internal const BindingFlags Flags = BindingFlags.DeclaredOnly | BindingFlags.Instance |
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    internal static MethodInfo DeclaredPropertyGetter(Type type, string name) =>
        type.GetProperty(name, Flags)?.GetGetMethod(true);
    internal static MethodInfo DeclaredMethod(Type type, string name, Type[] parameters) =>
        type.GetMethod(name, Flags, parameters);
}
internal sealed class HarmonyMethod(Type type, string name)
{
    internal readonly MethodInfo Method = type.GetMethod(name, AccessTools.Flags);
}
internal sealed class Harmony
{
    internal Harmony(string id) { }
    internal static Func<ElectrolysisMachine, bool> Tick;
    internal void Patch(MethodInfo original, HarmonyMethod prefix)
    {
        if (original.Name != nameof(ElectrolysisMachine.OnAtmosphericTick))
            throw new InvalidOperationException("Unexpected patch target");
        Tick = prefix.Method.CreateDelegate<Func<ElectrolysisMachine, bool>>();
    }
    internal void UnpatchSelf() => Tick = null;
}
