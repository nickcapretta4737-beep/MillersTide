using UnityEngine;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Mono.Cecil;
using static MillersTide.TideLunarDelivery;

namespace MillersTide;

internal static class TidePlugin { internal const string ModId = "local.millerstide", WorldId = "MillerTide"; }
internal static class TideAsteroidTerrain { internal static bool LunarTerrainLoaded() => true; }

internal static class Program
{
    static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }

    static void CheckNative()
    {
        using var game = ModuleDefinition.ReadModule(typeof(DeliveryPayload).Assembly.Location);
        var native = game.GetType(nameof(DeliveryPayload)).Methods.Single(m => m.Name == "OnDeploy");
        var generator = new DynamicMethod("CheckDelivery", typeof(void), [typeof(DeliveryPayload)]).GetILGenerator();
        // The installed Mono Harmony reader requires Unity. Read the actual
        // instruction stream with Cecil, resolving only the two rewrite anchors.
        var original = native.Body.Instructions.Select(i =>
        {
            var opcode = (OpCode)typeof(OpCodes).GetField(i.OpCode.Code.ToString()).GetValue(null);
            object operand = i.Operand switch
            {
                MethodReference { Name: "GetSafePoint" } method when method.Parameters.Count == 1 =>
                    typeof(Assets.Scripts.Objects.SpawnPoint).GetMethod("GetSafePoint", [typeof(Vector3)]),
                MethodReference { Name: "op_Addition" } => typeof(Vector3).GetMethod("op_Addition"),
                _ => i.Operand
            };
            return new CodeInstruction(opcode, operand);
        });
        var route = typeof(TideLunarDelivery).GetMethod("RouteDrop", BindingFlags.NonPublic | BindingFlags.Static)
            .CreateDelegate<Func<IEnumerable<CodeInstruction>,ILGenerator,IEnumerable<CodeInstruction>>>();
        var code = route(original, generator).ToList();
        int Find(string name) => code.FindIndex(i => (i.operand as MethodInfo)?.Name == name ||
            (i.operand as MethodReference)?.Name == name);
        int select = Find("ToMoon"), test = Find("TryDrop"), safe = Find("GetSafePoint");
        int report = Find("OnPayloadDeployed"), release = Find("MoveToWorld");
        Check(Find("CanDeploy") >= 0 && Find("CanDeploy") < select && select < test && test < safe &&
              safe < report && report < Find("Euler") && Find("Euler") < release && Find("Interact") > release,
              "Invalid native release order");
        Check(code[safe].labels.Contains((Label)code[select + 1].operand) &&
              code[safe + 5].labels.Contains((Label)code[test + 3].operand) &&
              code[test + 4].opcode == OpCodes.Ret && code[test + 4].labels.Contains((Label)code[test + 1].operand),
              "Broken release branches");
        Console.WriteLine("PASS installed delivery bay release, native rotation and early return for blocked drops");
    }

    static void Main()
    {
        CheckNative();
        Check(Selected("MillerTide", "[Moon]") && Selected("MillerTide", "Supplies [mOOn] 02"), "Tagged bay missed");
        Check(!Selected("Mars", "[Moon]") && !Selected("MillerTide", null) && !Selected("MillerTide", "Moonlight"),
            "Ordinary payload delivery changed");
        Check(!InRange(0,0) && !InRange(float.NaN, -768) && !InRange(-768, float.NegativeInfinity), "Invalid address");
        foreach (bool old in new[] {false, true})
        {
            TideLunarSite.SelectLayout(old);
            var spawn = TideLunarSite.Spawn;
            var target = new Vector3(-740, 0, -740);
            float Flat(Vector3Int p) => p.y < spawn.y ? 1f : 0f;
            Check(TryColumn(target, spawn.y, Flat, out var drop, out var path), "Clear ground refused");
            Check(drop.y == spawn.y + 8 && drop.x == -740 && drop.z == -740 && TideLunarSite.Gravity(drop).y < -1.5f &&
                path.max.y > drop.y && path.min.y > spawn.y, "Drop off target or beyond gravity");
            Check(!TryColumn(target, spawn.y, p => p.x == -739 && p.z == -740 ? 0 : Flat(p), out _, out _), "Hole allowed");
            Check(!TryColumn(target, spawn.y, p => p.y == spawn.y + 6 ? 1f : Flat(p), out _, out _), "Roof allowed");
            Check(TryColumn(target, spawn.y + 70, p => p.y < spawn.y + 70 ? 1f : 0f, out var high, out _) &&
                high.y == spawn.y + 78 && TideLunarSite.Gravity(high).y == -1.62f, "Elevated drop inside lunar field");
            Check(!TryColumn(target, spawn.y + 100, p => p.y < spawn.y + 100 ? 1f : 0f, out _, out _),
                "Drop released into zero gravity at 108 m");
            Check(!TryColumn(target, 14f, p => p.y < 14f ? 1f : 0f, out _, out _), "Wrong destination");
            Console.WriteLine($"PASS labeled deliveries and rejection tests at Y{spawn.y}");
        }
    }
}
