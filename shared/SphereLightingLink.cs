using System;
using UnityEngine;
using Provider = System.Tuple<System.Func<UnityEngine.Vector3, UnityEngine.Vector3, float, float, UnityEngine.Texture2D>,
    System.Func<bool>, System.Action>;

namespace MillerLighting;

// Compiled into each package. Only framework and Unity types cross the boundary.
// The registration exists for the lifetime of the enabled client mod, independent
// of load order. Nothing in the world searches for or opens a DLL on disk.
internal static class SphereLightingLink
{
    private const string Slot = "local.millerstide.sphere.compute/orbital-lighting/v1";
    private static Provider Current => AppDomain.CurrentDomain.GetData(Slot) as Provider;

    internal static bool Publish(Func<Vector3, Vector3, float, float, Texture2D> poll,
        Func<bool> pending, Action release)
    {
        if (Current != null) return false;
        AppDomain.CurrentDomain.SetData(Slot, Tuple.Create(poll, pending, release));
        return true;
    }

    internal static void Withdraw(Action release)
    {
        if (Current?.Item3 == release) AppDomain.CurrentDomain.SetData(Slot, null);
    }

    internal static Provider Find() => Current;
}
