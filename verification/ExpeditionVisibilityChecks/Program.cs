// dotnet run --project verification/ExpeditionVisibilityChecks -c Release
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Assets.Scripts.Objects;
using HarmonyLib;
using Mono.Cecil;
using Objects.Rockets;
using UnityEngine;
using static MillersTide.TideExpeditionVisibility;

namespace MillersTide;

internal static class TidePlugin { internal const string ModId = "test", WorldId = "MillerTide"; }
internal static class TideRocketEva { internal static bool Stopped(Rocket ship) => throw new NotSupportedException(); }
internal static class WorldManager
{
    internal static string CurrentWorldId = TidePlugin.WorldId;
    internal static bool IsGamePaused => false;
    internal static bool IsCreative() => false;
    internal static bool HasGravityAtHeight(float y) => y < 1500;
}

internal static class Program
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static void Main()
    {
        // BepInEx's runtime patcher targets Unity Mono. Inspect the installed
        // assembly directly instead of detouring live methods in this process.
        var assembly = typeof(Thing).Module;
        using var game = ModuleDefinition.ReadModule(assembly.FullyQualifiedName);
        var opcodes = typeof(OpCodes).GetFields().Select(f => (OpCode)f.GetValue(null)).ToDictionary(op => op.Value);
        var original = game.GetType(typeof(Thing).FullName).Methods.Single(m => m.Name == nameof(Thing.SetOcclusion))
            .Body.Instructions.Select(i => new CodeInstruction(opcodes[i.OpCode.Value], i.Operand switch
            {
                FieldReference f => assembly.ResolveField(f.MetadataToken.ToInt32()),
                MethodReference m => assembly.ResolveMethod(m.MetadataToken.ToInt32()),
                _ => i.Operand
            })).ToList();
        var distant = game.GetType("Assets.Scripts.OcclusionManager").Methods
            .Single(m => m.Name == "ThreadedWorkDistantStructures").Body.Instructions;
        Check(distant.Any(i => i.Operand is 10000f) &&
            distant.Any(i => i.Operand is FieldReference f && f.Name == nameof(Thing.CurrentCameraDistanceSquared)),
            "Changed native distant structure proxy cutoff");
        var patched = Transpile(original).ToList();
        int call = patched.FindIndex(c => c.operand is System.Reflection.MethodInfo m && m.Name == nameof(RenderDistance));
        Check(patched.Count == original.Count + 3 && call >= 2 &&
            patched[call-2].opcode == OpCodes.Ldarg_0 && patched[call-1].opcode == OpCodes.Ldloc_0 &&
            patched[call+1].StoresField(typeof(Thing).GetField(nameof(Thing.CurrentCameraDistanceSquared))),
            "Invalid native occlusion patch");
        bool rejected = false;
        try { Transpile(patched); } catch (InvalidOperationException) { rejected = true; }
        Check(rejected, "Unexpected game versions must keep native visibility");
        Console.WriteLine("PASS game occlusion IL and unsupported-version fallback");

        var structure = (Structure)RuntimeHelpers.GetUninitializedObject(typeof(Structure));
        // The Unity constructor creates native renderers. Populate only the
        // two managed fields read by the occlusion worker in this fixture.
        var setter = new DynamicMethod("SetPosition", null, new[] { typeof(Thing), typeof(Vector3) }, true);
        var il = setter.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Stfld, typeof(Thing).GetField("position", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic));
        il.Emit(OpCodes.Ret);
        var position = setter.CreateDelegate<Action<Thing, Vector3>>();
        int checkedCount = 0;
        void Verify(Vector3 p, string id)
        {
            position(structure, p);
            structure.PrefabName = id;
            foreach (float d in new[] { 100, 180, 299.99f })
            {
                float distance = RenderDistance(d * d, structure, 10000);
                Check(distance > 0 && distance < 10000, "Hidden mesh or visible cube proxy for " + id);
            }
            Check(RenderDistance(900, structure, 10000) == 900 &&
                RenderDistance(40000, structure, 160000) == 40000 &&
                RenderDistance(90000, structure, 10000) == 90000 &&
                RenderDistance(91000, structure, 10000) == 91000 &&
                RenderDistance(40000, structure, 0) == 40000 &&
                RenderDistance(40000, structure, 2500) < 2500, "Native range or settings");
            WorldManager.CurrentWorldId = "Moon";
            Check(RenderDistance(40000, structure, 10000) == 40000, "Changed another world");
            WorldManager.CurrentWorldId = TidePlugin.WorldId;
            structure.PrefabName = "StructureWall";
            Check(RenderDistance(40000, structure, 10000) == 40000, "Changed another prefab");
            structure.PrefabName = id;
            position(structure, p + Vector3.right * .5f);
            Check(RenderDistance(40000, structure, 10000) == 40000, "Changed another position");
            ++checkedCount;
        }
        for (int i = 0; i < TideExpeditionLayout.Count; ++i)
            foreach (var part in TideExpeditionSites.Layout(i))
                Verify(TideExpeditionLayout.Landmark(i) + part.Offset, part.Id);
        Console.WriteLine($"PASS {checkedCount} landmark parts");
        int landmarks = checkedCount;
        for (int i = 0; i <= TideExpeditionPayload.Endurance; ++i)
            for (int j = 0; j < TideExpeditionPayload.Candidates; ++j)
                Verify(TideExpeditionPayload.Candidate(i, j), "StructureLaunchMountOrbital");
        Console.WriteLine($"PASS {checkedCount-landmarks} delivery positions, world and 300 m boundaries");

        position(structure, TideExpeditionPayload.Candidate(0, 0));
        double Exercise()
        {
            double total = 0;
            for (int i = 0; i < 100000; i++) total += RenderDistance(40000, structure, 10000);
            return total;
        }
        Exercise(); // Warm the JIT before measuring allocations.
        long start = GC.GetAllocatedBytesForCurrentThread();
        double sum = Exercise();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Check(bytes == 0 && sum > 0 && sum < 1e9, $"Worker allocation {bytes} bytes, distance sum {sum}");
        Console.WriteLine("PASS no allocations in 100,000 matching lookups");
    }
}
