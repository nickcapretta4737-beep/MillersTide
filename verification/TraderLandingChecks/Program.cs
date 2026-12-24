using System.Reflection.Emit;
using HarmonyLib;
using MillersTide;
using Mono.Cecil;
using Objects.Electrical;
using Weather;

// Check the installed landing method without constructing any Unity objects.
using var game = ModuleDefinition.ReadModule(typeof(LandingPadCenter).Assembly.Location);
var landing = game.GetType(typeof(LandingPadCenter).FullName).Methods.Single(m => m.Name == "CanTraderLand");
var opcodes = typeof(OpCodes).GetFields().Where(f => f.FieldType == typeof(OpCode))
    .Select(f => (OpCode)f.GetValue(null)).ToDictionary(o => o.Value);
var weather = typeof(WeatherManager).GetProperty(nameof(WeatherManager.IsWeatherEventRunning)).GetMethod;
var original = landing.Body.Instructions.Select(i => new CodeInstruction(opcodes[i.OpCode.Value],
    i.Operand is MethodReference { Name: "get_IsWeatherEventRunning" } method &&
        method.DeclaringType.FullName == typeof(WeatherManager).FullName ? weather : i.Operand)).ToList();
int at = original.FindIndex(i => Equals(i.operand, weather));
int Find(string name) => original.FindIndex(i => i.operand is MethodReference m && m.Name == name);
if (Find("get_OnOff") < 0 || Find("get_LandingPadNetwork") < 0 || at <= Find("get_LandingPadNetwork") ||
    Find("get_RequiresThreshold") <= at || Find("CheckPadSize") <= Find("get_RequiresThreshold") ||
    Find("ThresholdChecks") <= Find("CheckPadSize") ||
    !original.Any(i => Equals(i.operand, "ContactLandingRequestFailStorm")))
    throw new Exception("Installed landing requirements changed");

var code = TideTraderWeather.FilterWeather(original).ToList();
if (code[at+1].opcode != OpCodes.Ldarg_0 || code[at+2].opcode != OpCodes.Call ||
    code[at+2].operand is not System.Reflection.MethodInfo { Name: "BlocksLanding" } filter ||
    !code.Where((_, i) => i != at+1 && i != at+2).SequenceEqual(original))
    throw new Exception("Landing patch changed stock checks");
if ((bool)filter.Invoke(null, [false, null]))
    throw new Exception("Clear weather became restricted");
foreach (var unexpected in new[] { original.Take(at), original.Concat(original) })
{
    try { TideTraderWeather.FilterWeather(unexpected).ToList(); }
    catch (InvalidOperationException) { continue; }
    throw new Exception("Missing or ambiguous weather check accepted");
}
Console.WriteLine("PASS installed trading pad weather check, clear skies, original power, network, runway and pad size logic");

namespace MillersTide
{
    internal static class TidePlugin { internal const string WorldId = "MillerTide"; }
    // The forecast itself is exercised by WeatherChecks.
    internal static class TideWaveSignal { internal static bool CanLandInRain(float east) => throw new Exception(); }
}
