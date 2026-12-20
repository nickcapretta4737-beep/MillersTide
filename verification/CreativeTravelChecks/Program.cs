// dotnet run --project verification/CreativeTravelChecks -c Release
using System.Reflection.Emit;
using HarmonyLib;
using MillersTide;
using Mono.Cecil;
using Objects.Rockets;

static void Check(bool ok, string label)
{
    if (!ok) throw new InvalidOperationException(label);
}

const string miller = TidePlugin.WorldId;
int cases = 0;
foreach (var state in Enum.GetValues<RocketState>())
foreach (var target in Enum.GetValues<NodeType>())
foreach (bool simulating in new[] { false, true })
foreach (bool creative in new[] { false, true })
foreach (string world in new[] { miller, "Mars", null })
foreach (float acceleration in new[] { -3f, 0f, .5f, 20f, float.NaN, float.PositiveInfinity })
{
    bool normal = !simulating || !creative || world != miller || state != RocketState.InSpace ||
        target is NodeType.LaunchPad or NodeType.LowOrbitLaunchPad or NodeType.None || !(acceleration > 0);
    float result = TideCreativeTravel.Scale(acceleration, state, target, simulating, world, creative);
    Check(result.Equals(normal ? acceleration : acceleration * 3f), $"{world}/{state}/{target}/{creative}/{simulating}");
    cases++;
}
Console.WriteLine($"PASS {cases} map, game mode, authority, throttle and flight combinations");

// Integrate the same delta and ETA as PhysicsUpdate for a fixed-thrust leg.
// Arrivals remain subject to native fixed-step rounding.
foreach (int hz in new[] { 30, 50, 60, 120 })
foreach (float distance in new[] { 180, 321, 1000 })
{
    int Steps(bool creative)
    {
        float progress = 0, delta = 1f / hz;
        int steps = 0;
        while (progress < 1f && steps < 100000)
        {
            float acceleration = TideCreativeTravel.Scale(10, RocketState.InSpace, NodeType.Static, true, miller, creative);
            float dv = acceleration * delta;
            float eta = (1f - progress) * distance / (dv / delta);
            if (steps == 0)
                Check(Math.Abs(eta - distance / (creative ? 30 : 10)) < .001, "ETA mismatch");
            progress += dv / distance;
            steps++;
        }
        return steps;
    }
    Check(Math.Abs(Steps(false) - Steps(true) * 3) <= 3, "Departure to arrival timing");
}
Console.WriteLine("PASS 12 native-step transit duration and ETA comparisons");

using var game = ModuleDefinition.ReadModule(typeof(Rocket).Assembly.Location);
var rocket = game.GetType(typeof(Rocket).FullName);
MethodDefinition Method(string name) => rocket.Methods.Single(m => m.Name == name);
static void Order(MethodDefinition method, params string[] names)
{
    int next = 0;
    foreach (var instruction in method.Body.Instructions)
        if (instruction.Operand is MemberReference member && member.Name == names[next] && ++next == names.Length)
            return;
    throw new InvalidOperationException($"{method.FullName} missing {names[next]} in sequence");
}
Order(game.GetType("WorldManager").Methods.Single(m => m.Name == "IsCreative"), "Instance", "GameMode");
Order(game.GetType("Assets.Scripts.GameManager").Methods.Single(m => m.Name == "get_RunSimulation"), "get_IsClient");
Order(Method("PhysicsUpdate"), "get_RunSimulation", "MoveToTarget", "GetThrust", "set_EngineAcceleration",
    "get_EngineAcceleration", "get_fixedDeltaTime", "get_RocketState");
Order(Method("BuildUpdate"), "get_Acceleration", "get_EngineAcceleration");
Order(Method("ProcessUpdate"), "set_Acceleration", "set_EngineAcceleration");
Order(Method("EstimatedTimeToTargetSeconds"), "get_DistanceToTarget", "get_Acceleration");
Order(Method("EstimatedTimeToNextTargetSeconds"), "get_DistanceToNextTarget", "get_Acceleration");
var avionics = game.GetType("Objects.Rockets.RocketAvionicsDevice");
Order(avionics.Methods.Single(m => m.Name == "GetEta"), "EstimatedTimeToTargetSeconds");
Order(avionics.Methods.Single(m => m.Name == "GetNextEta"), "EstimatedTimeToNextTargetSeconds");

// Rebuild the installed instruction stream with its opcodes and the two
// property references that the transpiler matches, without launching Unity.
var opcodes = typeof(OpCodes).GetFields().Where(f => f.FieldType == typeof(OpCode))
    .Select(f => (OpCode)f.GetValue(null)).ToDictionary(o => o.Value);
var property = typeof(Rocket).GetProperty(nameof(Rocket.EngineAcceleration));
var original = Method("PhysicsUpdate").Body.Instructions.Select(i => new CodeInstruction(opcodes[i.OpCode.Value],
    i.Operand switch {
        MethodReference { Name: "get_EngineAcceleration" } => property.GetMethod,
        MethodReference { Name: "set_EngineAcceleration" } => property.SetMethod,
        _ => i.Operand
    })).ToList();
int at = original.FindIndex(i => Equals(i.operand, property.SetMethod));
Check(at > 0 && original[at + 4].opcode == OpCodes.Mul, "Engine delta site");
var patched = TideCreativeTravel.BoostTransit(original).ToList();
Check(patched[at].opcode == OpCodes.Ldarg_0 && patched[at + 1].opcode == OpCodes.Call &&
    patched[at + 1].operand is System.Reflection.MethodInfo { Name: "Adjust" } &&
    patched.Where((_, i) => i != at && i != at + 1).SequenceEqual(original),
    "Travel patch must preserve every stock instruction");
foreach (var broken in new[] { original.Take(at), original.Concat(original), patched })
{
    bool rejected = false;
    try { TideCreativeTravel.BoostTransit(broken).ToArray(); }
    catch (InvalidOperationException) { rejected = true; }
    Check(rejected, "Changed, repeated or already patched flight code was accepted");
}
Console.WriteLine("PASS installed rocket IL, native authority, multiplayer updates and avionics ETA");

namespace MillersTide
{
    internal static class TidePlugin { internal const string ModId = "test", WorldId = "MillerTide"; }
}
