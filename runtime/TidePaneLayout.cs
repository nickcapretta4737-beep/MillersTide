using Assets.Scripts;
using Assets.Scripts.GridSystem;
using UnityEngine;

namespace MillersTide;

// Fixed geometry of a two-metre grid face. Keep the cell conversions out of
// the moving camera path. Live checks choose which side still leads outdoors.
internal readonly record struct TidePaneLayout(Grid3 Face, Vector3 Center, Vector3 Normal,
    WorldGrid Front, WorldGrid Back)
{
    internal static bool TryGet(Grid3 face, Vector3 center, out TidePaneLayout pane)
    {
        var front = new WorldGrid(face);
        Vector3 normal = (front.Value - face).ToVector3();
        if (Mathf.Abs(normal.sqrMagnitude - 1f) <= .001f)
        {
            pane = new TidePaneLayout(face, center, normal, front, new WorldGrid(center - normal));
            return true;
        }
        pane = default;
        return false;
    }
}
