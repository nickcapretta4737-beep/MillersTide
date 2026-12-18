using UnityEngine;

namespace MillersTide;

internal static class TideLunarDefense
{
    internal static bool Powered;
    internal static Vector3? ProtectedRoof;
    internal static int Queries;
    internal static bool TryProtect(ReadOnlySpan<Vector3> targets, out Vector3 emitter)
    {
        foreach (var point in targets)
        {
            Queries++;
            if (!Powered && !(ProtectedRoof.HasValue && (ProtectedRoof.Value - point).sqrMagnitude < 0.01f)) continue;
            emitter = point + new Vector3(5f, 2f, 5f);
            return true;
        }
        emitter = default;
        return false;
    }
}
