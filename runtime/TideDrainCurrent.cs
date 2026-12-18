using Assets.Scripts.GridSystem;
using UnityEngine;

namespace MillersTide;

// A measured current in a wet two-metre cell, in world metres per second.
internal readonly struct TideDrainCurrent
{
    internal const int Capacity = 128;
    internal readonly Grid3 Grid;
    internal readonly Vector3 Velocity;

    internal TideDrainCurrent(Grid3 grid, Vector3 velocity)
    {
        Grid = grid;
        Velocity = velocity;
    }
}
