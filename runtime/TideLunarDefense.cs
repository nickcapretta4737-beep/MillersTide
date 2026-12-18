using System;
using Assets.Scripts;
using Assets.Scripts.Objects.Pipes;
using UnityEngine;

namespace MillersTide;

internal sealed partial class TideLunarDefense
{
    internal const string StructureName = "StructureMillerTideLunarDefense";
    internal const string KitName = "ItemMillerTideLunarDefenseKit";
    internal const float Watts = 500f;
    internal const float Radius = 25f;
    // Rest-pose aperture of the upper barrel nearest the switch, in cell space.
    internal static readonly Vector3 Muzzle = new(.965288f, -.236547f, .100155f);
    internal static readonly Vector3 Switch = new(0, -.775f, .703f);
    internal static readonly Vector3 CableCell = new(0, -1f, 1f);
    // The floor wire is 35 mm above the grid and meets its mate halfway
    // between small cells. Keep the actual snap transform on the cell centre.
    internal static Vector3 CableContact(float spacing) =>
        CableCell + Vector3.back * (.5f * spacing) + Vector3.up * .035f;

    // Visit the device pool once per asteroid, preserving the first defended
    // cell in strike order. Clients repeat the same query to draw the beam.
    internal static bool TryProtect(ReadOnlySpan<Vector3> targets, out Vector3 emitter)
    {
        emitter = default;
        if (targets.IsEmpty || WorldManager.CurrentWorldId != TidePlugin.WorldId || GridController.World == null)
            return false;

        int first = targets.Length;
        float nearest = Radius * Radius;
        Device selected = null;
        foreach (Device device in Device.AllDevices.Active())
        {
            if (!device || device.PrefabName != StructureName || device.GridController != GridController.World ||
                device.IsCursor || device.IsBeingDestroyed || device.IsBroken || !device.IsStructureCompleted ||
                !device.OnOff || !device.Powered)
                continue;

            Vector3 center = device.ThingTransform.position;
            if (!TideLunarSite.Contains(center)) continue;
            for (int i = 0; i < targets.Length && i <= first; ++i)
            {
                Vector3 delta = targets[i] - center;
                float distance = delta.x * delta.x + delta.z * delta.z;
                // Use the foot of the tower for elevation. Break distance ties
                // on network ID so peers draw the same muzzle in any pool order.
                if (!(distance <= Radius * Radius) || !(Mathf.Abs(delta.y + 1f) <= Radius) ||
                    !TideLunarSite.Contains(targets[i])) continue;
                if (i == first && (distance > nearest ||
                    distance == nearest && device.ReferenceId >= selected.ReferenceId)) break;
                first = i;
                nearest = distance;
                selected = device;
                break;
            }
        }
        if (!selected) return false;
        emitter = selected.ThingTransform.TransformPoint(Muzzle);
        return true;
    }
}
