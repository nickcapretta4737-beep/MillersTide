using System;
using UnityEngine;

namespace MillersTide;

// A confirmed, finite transfer. Face is the room-side outlet, including
// when water entered a solid frame through a different face.
internal readonly struct TideLeakSource
{
    internal readonly long Id;
    internal readonly Vector3 Face, Direction;
    // The sign of the ID distinguishes a panel's damage fraction from a
    // soil outlet's measured L/s, keeping both snapshots the same size.
    internal readonly float Strength;
    internal bool IsGroundwater => Id < 0;
    internal float Damage => IsGroundwater ? 0f : Strength;

    internal TideLeakSource(long id, Vector3 face, Vector3 direction, float strength)
    {
        Id = id;
        Face = face;
        Direction = direction;
        Strength = strength;
    }

    internal static TideLeakSource Groundwater(Vector3 position, Vector3 direction, float litresPerSecond) =>
        new(GroundwaterId(position, direction), position, direction, litresPerSecond);

    private static long GroundwaterId(Vector3 face, Vector3 direction)
    {
        // Stable across ticks and peers. Use the game's decimetre grid and
        // include the face normal so opposite outlets keep distinct voices.
        unchecked
        {
            long hash = (long)Math.Round(face.x * 10d);
            hash = hash * 2000003L + (long)Math.Round(face.y * 10d);
            hash = hash * 2000003L + (long)Math.Round(face.z * 10d);
            int axis = (int)(direction.x + 2f * direction.y + 3f * direction.z);
            return long.MinValue | (hash * 7L + axis);
        }
    }

    internal bool Valid =>
        Math.Abs(Face.x) < 1e6f && Math.Abs(Face.y) < 1e6f && Math.Abs(Face.z) < 1e6f &&
        (Math.Abs(Direction.x) == 1f && Direction.y == 0f && Direction.z == 0f ||
         Math.Abs(Direction.y) == 1f && Direction.z == 0f && Direction.x == 0f ||
         Math.Abs(Direction.z) == 1f && Direction.x == 0f && Direction.y == 0f) &&
        (IsGroundwater ? Strength > 0f && Strength <= 10f && Id == GroundwaterId(Face, Direction) :
            Id > 0 && Damage >= .5f && Damage < 1f);

    internal int Stage => IsGroundwater ? (Strength < 1.5f ? 0 : 1) :
        Damage < .65f ? 0 : Damage < .8f ? 1 : Damage < .95f ? 2 : 3;

    internal static double Rate(float fraction) =>
        fraction >= .5f && fraction < 1f ? 6d + 48d * (fraction - .5f) : 0d;

    internal double RateLitersPerSecond => IsGroundwater ? Strength : Rate(Damage);

    internal static int Nearest(TideLeakSource[] sources, Vector3 eye, float radius,
        TideLeakSource[] selected, float[] distances)
    {
        int count = 0;
        foreach (ref readonly var source in sources.AsSpan())
        {
            Vector3 offset = source.Face - eye;
            float distance = Vector3.Dot(offset, offset);
            if (!(distance < radius * radius) || !source.Valid) continue;
            int slot = count;
            while (slot > 0 && distance < distances[slot - 1])
            {
                if (slot < selected.Length)
                {
                    distances[slot] = distances[slot - 1];
                    selected[slot] = selected[slot - 1];
                }
                slot--;
            }
            if (slot == selected.Length) continue;
            distances[slot] = distance;
            selected[slot] = source;
            if (count < selected.Length) ++count;
        }
        return count;
    }
}
