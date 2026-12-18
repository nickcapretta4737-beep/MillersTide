using UnityEngine;

namespace MillersTide;

// The native Miller orbit advances at a negative phase rate. Also check a
// forward clock with sunrise at the original XML clock reference.
internal sealed class OrbitalSimulation(int sign, int dayLength = 1200)
{
    internal static OrbitalSimulation System;
    internal static Light WorldSun;
    internal readonly int DayLengthSeconds = dayLength;
    internal double TotalRealTimeSeconds { get; set; }
    internal double SimulationTimeSeconds;
    internal double TimeScale => sign * 360d / (DayLengthSeconds * (1d - PlayerBody.DaysPerPlanetYear));
    internal OrbitalSimulation PrimaryBody => this;
    internal OrbitalSimulation PlayerBody => this;
    internal double DaysPerPlanetYear => 0.0745d;
    internal Vector3 WorldVector;
    internal void Set(double phase)
    {
        double angle = (phase / TimeScale / DayLengthSeconds - 769d / 1200d) * Math.Tau;
        WorldVector = new Vector3(-(float)Math.Cos(angle), (float)Math.Sin(angle), 0f);
    }
    internal void SetPlayerVectorTo(OrbitalSimulation planet) { }
    internal static void SetSimulationTime(double phase)
    {
        System.SimulationTimeSeconds = phase;
        System.Set(phase);
    }
    internal static OrbitalSimulation GetSimulation(WorldSetting world, int dayLength) =>
        new(Math.Sign(System.TimeScale), dayLength);
}

internal sealed partial class WorldSetting
{
    internal WorldSetting CelestialConstants => this;
    internal WorldSetting TimeOffset => this;
    internal double GetTotalSeconds() => 769d;
}
