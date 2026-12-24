using System.Reflection;
using System.Runtime.CompilerServices;
using SolarPanel = Assets.Scripts.Objects.Electrical.SolarPanel;
using MillersTide;
using Mono.Cecil;
using UnityEngine;

// Verify that generation, the cable network, and both IC readings still
// share the power calculation patched by the mod.
using (var game = ModuleDefinition.ReadModule(typeof(SolarPanel).Assembly.Location))
{
    var solar = game.GetType(typeof(SolarPanel).FullName);
    void AssertSingleCall(string method, string target)
    {
        var body = solar.Methods.Single(m => m.Name == method).Body;
        if (body.Instructions.Count(i => i.Operand is MethodReference call && call.Name == target) != 1)
            throw new InvalidOperationException($"Unexpected native call count for {method} → {target}");
    }
    AssertSingleCall("GetGeneratedPower", "get_GenerationRate");
    AssertSingleCall("get_GenerationRate", "PowerGenerated");
    AssertSingleCall("GetLogicValue", "PowerGenerated");
    AssertSingleCall("GetLogicValue", "get_GenerationRate");
    AssertSingleCall("PowerGenerated", "get_SolarIrradiance");
    AssertSingleCall("PowerGenerated", "CurrentEventAffects");
    Console.WriteLine("PASS native solar generation, cable and IC paths");
}

var current = typeof(WorldSetting).GetProperty(nameof(WorldSetting.Current));
current.SetValue(null, new WorldSetting { Id = TidePlugin.WorldId });
var panel = (SolarPanel)RuntimeHelpers.GetUninitializedObject(typeof(SolarPanel));
var scale = typeof(TideSolar).GetMethod("ScalePanelOutput", BindingFlags.NonPublic | BindingFlags.Static)
    .CreateDelegate<Output>();

void Check(float height, float input, float expected, string label)
{
    panel.Position = new Vector3(-768f, height, -768f);
    float result = input;
    scale(panel, ref result);
    if (!float.IsFinite(result) || Math.Abs(result - expected) > 0.00001f * Math.Max(1f, expected))
        throw new InvalidOperationException($"{label} at {height} m yielded {result} W, expected {expected} W");
}

static TideWeatherFront Front(int second) => TideWeatherFront.At(second, 17, second - 600, 1200 - second, 1200);
int start = Enumerable.Range(600, 600).First(second => Front(second).FogActive);
var warning = Front(start - 1);
if (warning.Id != TideWeatherFront.FogId || warning.Seconds != 1)
    throw new InvalidOperationException("Missing daylight fog warning");
foreach (float input in new[] { 0f, 150f, 500f, 2500f })
{
    float old = input * 1.5f;
    Check(30f, input, old * .5f, "Clear sky");
    TideWeatherFront.Current = warning;
    Check(30f, input, old * .5f, "Fog forecast");
    TideWeatherFront.Current = Front(start);
    Check(30f, input, old * .05f, "Ocean fog");
    Check(525f, input, old * .05f, "Tall tower");
    Check(999f, input, old * .05f, "Upper surface layer");
    Check(1000f, input, old * .5f, "Space boundary");
    Check(1900f, input, old * .5f, "Low orbit");
    TideWeatherFront.Current = Front(start + TideWeatherFront.FogDuration - 1);
    Check(30f, input, old * .05f, "Last fog second");
    TideWeatherFront.Current = Front(start + TideWeatherFront.FogDuration);
    Check(30f, input, old * .5f, "Clear after fog");
}
Console.WriteLine("PASS half power, fog at 10% of new power, clear after fog, zero input and orbital isolation");

TideWeatherFront.Current = Enumerable.Range(1800, 1800)
    .Select(t => TideWeatherFront.At(t, 17, t % 1200 - 600, 1200 - t % 1200, 1200))
    .First(f => f.CalmActive);
Check(30f, 1000f, 750f, "Windless clear sky");
Console.WriteLine("PASS dead calm does not reduce solar output");

TideWeatherFront.Current = Front(start);
TideMoon.Eclipse = .5f;
Check(30f, 1000f, 41.25f, "Partial eclipse in fog");
Check(1000f, 1000f, 750f, "Above the eclipse and fog");
foreach (bool legacy in new[] { false, true })
{
    TideLunarSite.SelectLayout(legacy);
    TideSpaceWeather.Clear();
    Check(TideLunarSite.Center.y, 1000f, 750f, "Lunar daylight");
    TideSpaceWeather.Update(TideSpaceWeather.Start(1, 42) * 1200d + 15d, 1200d, 42);
    Check(TideLunarSite.Center.y, 1000f, 150f, "Lunar solar storm");
}
TideClimate.Update(true, 50, 0, 1200);
Check(30f, 1000f, 41.25f * .35f, "Winter eclipse in fog");
Check(1000f, 1000f, 750f, "Winter does not affect orbital power");
TideWeatherFront.Current = default;
TideMoon.Eclipse = 0;
Check(30f, 1000f, 262.5f, "Midwinter disk");
TideClimate.Update(true, 20, 0, 1200);
Check(30f, 1000f, 750f, "Full summer daylight");
TideClimate.Reset();
current.SetValue(null, new WorldSetting { Id = "Moon" });
Check(30f, 1000f, 1000f, "Other maps");
current.SetValue(null, null);
Check(30f, 1000f, 1000f, "Unloaded map");
Console.WriteLine("PASS eclipse and lunar modifiers, legacy lunar layer, other maps and unloading");

delegate void Output(SolarPanel panel, ref float result);

namespace MillersTide
{
    internal static class TidePlugin
    {
        public const string ModId = "solar.checks";
        public const string WorldId = "MillerTide";
    }
    internal static class TideDawnStorm { public static bool IsActive => false; }
    internal static class TideMoon { public static float Eclipse; }
}
