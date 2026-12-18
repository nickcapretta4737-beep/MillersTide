// Stand in for the Unity scene objects and the immersion query.
using Assets.Scripts.Atmospherics;
using UnityEngine;

namespace MillersTide;

internal static class TidePlugin
{
    internal const string ModId = "miller";
    internal static bool Active = true;
    internal static bool IsWorldSession() => Active;
}
internal sealed class Human
{
    internal static Human LocalHuman = new();
    internal Vector3 CenterPosition = new(2, -12, 3);
    public static implicit operator bool(Human player) => player != null;
}
internal sealed class AtmosAnalyser
{
    internal Human RootParentHuman = Human.LocalHuman;
}
internal interface IThermal;
internal sealed class ThermalTarget : IThermal;
internal static class CursorManager { public static object CursorThing; }
internal static class TideWaterMotion
{
    internal static bool Immersed;
    internal static Atmosphere Liquid;
    internal static bool TryGetImmersion(Human player, Vector3 point, out Atmosphere liquid)
    {
        liquid = Liquid;
        return Immersed && point.Equals(player.CenterPosition);
    }
}
