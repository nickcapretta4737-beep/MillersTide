using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.Objects;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

// The stock client swaps large structures for solid cubes at 100 m.
// A crew arriving at a Survival mount is about 180 m from its landmark.
internal sealed class TideExpeditionVisibility : IDisposable
{
    private const float RangeSquared = 300f * 300f;
    private static readonly Dictionary<Vector3, string> Placements = Collect();
    private static readonly float EnduranceY = TideExpeditionPayload.Origin(TideExpeditionPayload.Endurance).y;
    private readonly Harmony patches;

    internal TideExpeditionVisibility()
    {
        if (Application.isBatchMode || GameManager.IsBatchMode) return;
        _ = Placements.Count; // Finish the immutable lookup before starting the worker hook.
        patches = new Harmony(TidePlugin.ModId + ".expeditionVisibility");
        try
        {
            patches.Patch(AccessTools.DeclaredMethod(typeof(Thing), nameof(Thing.SetOcclusion), Type.EmptyTypes),
                transpiler: new HarmonyMethod(typeof(TideExpeditionVisibility), nameof(Transpile)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose() => patches?.UnpatchSelf();

    private static Dictionary<Vector3, string> Collect()
    {
        var parts = new Dictionary<Vector3, string>();
        for (int i = 0; i < TideExpeditionLayout.Count; ++i)
            foreach (var part in TideExpeditionSites.Layout(i))
                parts.Add(TideExpeditionLayout.Landmark(i) + part.Offset, part.Id);
        for (int i = 0; i <= TideExpeditionPayload.Endurance; ++i)
            for (int j = 0; j < TideExpeditionPayload.Candidates; ++j)
                parts.Add(TideExpeditionPayload.Candidate(i, j), "StructureLaunchMountOrbital");
        return parts;
    }

    // Runs on the game's occlusion worker. Use only cached managed data here.
    // Both the real mesh and its proxy read this same squared render distance.
    internal static float RenderDistance(float actual, Thing thing, float limit)
    {
        if (actual < limit || !(actual < RangeSquared) || !(limit > 0f) || thing is not Structure)
            return actual;
        Vector3 p = thing.Position;
        if (p.y != EnduranceY && (p.y < TideExpeditionLayout.Height ||
            p.y > TideExpeditionLayout.Height + 16 + TideExpeditionSites.Clearance)) return actual;
        return Placements.TryGetValue(p, out string prefab) && prefab == thing.PrefabName &&
            WorldManager.CurrentWorldId == TidePlugin.WorldId ? Math.Min(9999f, limit * 0.999f) : actual;
    }

    internal static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions)
    {
        var code = new List<CodeInstruction>(instructions);
        var distance = typeof(Thing).GetField(nameof(Thing.CurrentCameraDistanceSquared));
        var max = typeof(Thing).GetMethod("GetRenderMaxDistanceSquared", BindingFlags.Instance | BindingFlags.NonPublic);
        int store = code.FindIndex(i => i.StoresField(distance));
        // Only patch the known comparison against the native limit in local 0.
        if (store < 8 || store + 4 >= code.Count || !code[store - 8].Calls(max) ||
            code[store - 7].opcode != OpCodes.Stloc_0 || code[store].labels.Count != 0 ||
            code[store].blocks.Count != 0 || !code[store + 2].LoadsField(distance) ||
            code[store + 3].opcode != OpCodes.Ldloc_0 || code[store + 4].opcode != OpCodes.Clt ||
            code.FindLastIndex(i => i.StoresField(distance)) != store)
            throw new InvalidOperationException("Unrecognized structure visibility code. Keeping native render distances.");
        code.InsertRange(store, new[]
        {
            new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldloc_0),
            new CodeInstruction(OpCodes.Call, typeof(TideExpeditionVisibility).GetMethod(nameof(RenderDistance),
                BindingFlags.Static | BindingFlags.NonPublic))
        });
        return code;
    }
}
