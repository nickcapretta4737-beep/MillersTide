using System;
using UnityEngine;

namespace MillersTide;

internal static class TideWindSchedule
{
    internal const double DawnTurnSeconds = 16d;
    private const float Diagonal = 0.7071067811865475f;

    // Compass order matches the player's HUD bearings: north (-Z), east (-X).
    private static readonly Vector3[] Headings =
    {
        new(0f, 0f, -1f), new(-Diagonal, 0f, -Diagonal),
        new(-1f, 0f, 0f), new(-Diagonal, 0f, Diagonal),
        new(0f, 0f, 1f), new(Diagonal, 0f, Diagonal),
        new(1f, 0f, 0f), new(Diagonal, 0f, -Diagonal)
    };

    internal static Vector3 Downwind(long dawnDay, double secondsUntilDawn, int seed)
    {
        int before = Sector(unchecked(dawnDay - 1), seed);
        if (!(secondsUntilDawn < 0d))
            return Headings[before];

        int after = Sector(dawnDay, seed);
        if (secondsUntilDawn <= -DawnTurnSeconds)
            return Headings[after];

        // Ease from the old direction along the shorter arc as the sun rises.
        int steps = (after - before + 12) % Headings.Length - 4;
        double progress = -secondsUntilDawn / DawnTurnSeconds;
        double eased = progress * progress * (3d - 2d * progress);
        double angle = (before + steps * eased) * (Math.PI / 4d);
        return new Vector3(-(float)Math.Sin(angle), 0f, -(float)Math.Cos(angle));
    }

    private static int Sector(long day, int seed)
    {
        unchecked
        {
            ulong value = (ulong)day * 0x9e3779b97f4a7c15UL ^ (uint)seed * 0xd1b54a32d192ed03UL;
            value = (value ^ (value >> 30)) * 0xbf58476d1ce4e5b9UL;
            value = (value ^ (value >> 27)) * 0x94d049bb133111ebUL;
            value ^= value >> 31;

            // Alternate between cardinal and diagonal headings, with a seeded choice each day.
            // Adjacent days cannot repeat, and their changes have an unambiguous shortest turn.
            return (int)((value & 3UL) * 2UL | (ulong)((day ^ seed) & 1L));
        }
    }
}
