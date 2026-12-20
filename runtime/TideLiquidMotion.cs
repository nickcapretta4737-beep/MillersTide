using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using HarmonyLib;
using UnityEngine;
using WaterBatch = Rendering.BatchRendering.BatchRenderer;

namespace MillersTide;

// Shallows handles the open ocean. This hook runs only at the local liquid draw
// call on the client, after the atmosphere worker has flipped its buffers.
internal sealed class TideLiquidMotion : IDisposable
{
    private static TideLiquidMotion active;
    private readonly Harmony patches = new(TidePlugin.ModId + ".liquidMotion");
    private readonly TideLiquidSurface surface = new();
    private readonly TideLiquidSpill spill = new();
    private readonly TideSurgeFoam surge = new();
    internal Action BeforeDraw;
    private bool failed;

    internal TideLiquidSurface WakeSurface => failed ? null : surface;

    internal void AcceptSurges(GridController world, TideSurgeCell[] cells) =>
        surface.AcceptSurges(world, cells, Time.unscaledTimeAsDouble);

    internal float LimitSurgeDepth(Vector3 eye, float depth) =>
        !failed && depth > 0f && surface.HasSurges
            ? surface.LimitSurgeDepth(GridController.World, Time.frameCount, eye, depth, Time.unscaledTimeAsDouble)
            : depth;

    internal TideLiquidMotion()
    {
        var target = AccessTools.DeclaredMethod(typeof(LiquidSolver), "AfterIterateAtmospheres", Type.EmptyTypes)
            ?? throw new MissingMethodException("Stationeers local liquid rendering could not be found.");
        try
        {
            patches.Patch(target, transpiler: new HarmonyMethod(typeof(TideLiquidMotion), nameof(RouteLocalDraw)));
            active = this;
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    private static IEnumerable<CodeInstruction> RouteLocalDraw(IEnumerable<CodeInstruction> instructions)
    {
        var signature = new[] { typeof(Material), typeof(Mesh), typeof(Matrix4x4[]), typeof(Vector4[]),
            typeof(int), typeof(Vector4[]), typeof(int), typeof(int) };
        var native = AccessTools.DeclaredMethod(typeof(WaterBatch), nameof(WaterBatch.Render), signature);
        var wrapper = AccessTools.DeclaredMethod(typeof(TideLiquidMotion), nameof(Draw), signature);
        if (native == null || wrapper == null)
            throw new MissingMethodException("Stationeers local liquid draw signature changed.");
        var code = new List<CodeInstruction>(instructions);
        var matches = code.FindAll(instruction => instruction.Calls(native));
        if (matches.Count != 1)
            throw new MissingMethodException("Expected one Stationeers local liquid draw call.");
        matches[0].operand = wrapper;
        return code;
    }

    private static void Draw(Material material, Mesh mesh, Matrix4x4[] matrices, Vector4[] colors, int colorId,
        Vector4[] flows, int flowId, int count)
    {
        var motion = active;
        if (motion != null && !motion.failed)
        {
            try
            {
                if (WorldManager.CurrentWorldId == TidePlugin.WorldId && GameManager.GameState == GameState.Running &&
                    !GameManager.IsBatchMode && GridController.World is { IsWorld: true } world)
                {
                    long stamp = TidePerformance.Stamp();
                    motion.BeforeDraw?.Invoke();
                    matrices = motion.surface.Prepare(world, matrices, count, Time.frameCount, Time.unscaledDeltaTime,
                        flows, Time.unscaledTimeAsDouble);
                    motion.spill.Draw(motion.surface, world, flows);
                    motion.surge.Draw(motion.surface);
                    TidePerformance.Mark(TidePerformance.Part.Liquids, stamp);
                }
            }
            catch (Exception error)
            {
                motion.failed = true;
                Debug.LogWarning("Miller's Tide reverted to native liquid rendering for this session. " + error);
            }
        }
        WaterBatch.Render(material, mesh, matrices, colors, colorId, flows, flowId, count);
    }

    internal void ResetSession()
    {
        surface.Reset();
        surge.Reset();
        failed = false;
    }

    public void Dispose()
    {
        if (active == this)
            active = null;
        patches.UnpatchSelf();
        BeforeDraw = null;
        ResetSession();
        spill.Dispose();
        surge.Dispose();
    }
}
