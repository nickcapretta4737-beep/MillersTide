using UnityEngine;

namespace MillersTide;

// One measured discharge for a simulation tick. All distances are in metres.
internal readonly struct TideSpillStream
{
    public readonly Vector3 Lip, Direction;
    public readonly float Depth, Distance, Reach, Width, Strength;
    public readonly bool Landed;

    internal TideSpillStream(Vector3 lip, Vector3 direction, float depth, float distance,
        float reach, float width, float strength, bool landed)
    {
        Lip = lip;
        Direction = direction;
        Depth = depth;
        Distance = distance;
        Reach = reach;
        Width = width;
        Strength = strength;
        Landed = landed;
    }
}
