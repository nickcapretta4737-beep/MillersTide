using System.Collections.Generic;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using UnityEngine;

namespace MillersTide;

// Only the active wired model has a moving wheel. Keep the visual state local to each instance.
internal sealed class TideTurbineImpellers
{
    internal const string RotorName = "Impeller";
    private const string Path = "Tidal Backup Turbine Wired/" + RotorName;
    private const float RatedDegreesPerSecond = 240f;
    private readonly List<(Transform Wheel, float Speed)> active = new();

    internal void Clear() => active.Clear();

    internal void Track(Thing thing, float litresPerSecond)
    {
        if (thing is not RadioscopicThermalGenerator turbine || turbine.IsCursor || turbine.IsBroken ||
            !turbine.IsStructureCompleted || !(litresPerSecond > 0f))
            return;

        Transform wheel = turbine.transform.Find(Path);
        if (wheel)
            active.Add((wheel, RatedDegreesPerSecond * litresPerSecond / (float)TideTidalHydraulics.LitresPerSecond));
    }

    internal void Animate()
    {
        if (active.Count == 0) return;
        // Nine blades repeat every 40 degrees. Limit long frames to less than half a blade pitch.
        float seconds = Mathf.Min(Time.deltaTime, 1f / 15f);
        foreach (var (wheel, speed) in active)
            if (wheel && wheel.gameObject.activeInHierarchy)
                wheel.Rotate(0f, 0f, speed * seconds, Space.Self);
    }
}
