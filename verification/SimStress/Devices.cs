using UnityEngine;

namespace Assets.Scripts.Objects.Pipes;

internal sealed class Device : Structure
{
    internal sealed class Devices : List<Device>
    {
        internal int Scans;
        internal IEnumerable<Device> Active() { ++Scans; return this; }
    }

    internal sealed class Pose
    {
        internal Vector3 position;
        internal Vector3 TransformPoint(Vector3 v) => position + v;
    }

    internal static readonly Devices AllDevices = new();
    internal bool IsStructureCompleted = true, OnOff = true, Powered = true;
    internal readonly Pose ThingTransform = new();
}
