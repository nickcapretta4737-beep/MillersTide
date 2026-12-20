using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts;
using HarmonyLib;
using Objects.Rockets;

namespace MillersTide;

internal sealed class TideCreativeTravel : IDisposable
{
    private readonly Harmony patches = new(TidePlugin.ModId + ".creativeTravel");

    internal TideCreativeTravel()
    {
        try
        {
            patches.Patch(AccessTools.DeclaredMethod(typeof(Rocket), nameof(Rocket.PhysicsUpdate), Type.EmptyTypes),
                transpiler: new HarmonyMethod(typeof(TideCreativeTravel), nameof(BoostTransit)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // In space, Stationeers advances a leg by acceleration * dt / distance.
    // Change the freshly computed value before the native setter so progress,
    // velocity, both ETAs and the replicated avionics readings all agree.
    internal static IEnumerable<CodeInstruction> BoostTransit(IEnumerable<CodeInstruction> instructions)
    {
        var code = new List<CodeInstruction>(instructions);
        var engine = typeof(Rocket).GetProperty(nameof(Rocket.EngineAcceleration));
        int store = code.FindIndex(i => i.Calls(engine.SetMethod));
        if (store < 1 || store + 2 >= code.Count || code[store - 1].opcode != OpCodes.Div ||
            code[store + 1].opcode != OpCodes.Ldarg_0 || !code[store + 2].Calls(engine.GetMethod) ||
            code.FindIndex(store + 1, i => i.Calls(engine.SetMethod)) >= 0)
            throw new InvalidOperationException("Stationeers changed the rocket acceleration calculation.");
        code.Insert(store, new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(code[store]));
        code.Insert(store + 1, new CodeInstruction(OpCodes.Call,
            typeof(TideCreativeTravel).GetMethod(nameof(Adjust), BindingFlags.Static | BindingFlags.NonPublic)));
        return code;
    }

    private static float Adjust(float acceleration, Rocket ship) =>
        Scale(acceleration, ship.RocketState, ship.CurrentTransit?.Destination?.NodeType ?? NodeType.None,
            GameManager.RunSimulation, WorldManager.CurrentWorldId, WorldManager.IsCreative());

    // A pad approach starts with one InSpace tick before the state switches
    // to Landing. Leave that tick, the autopilot and the physical ascent alone.
    internal static float Scale(float acceleration, RocketState state, NodeType destination,
        bool simulating, string world, bool creative) =>
        simulating && creative && world == TidePlugin.WorldId && state == RocketState.InSpace &&
        destination is NodeType.Entry or NodeType.Static or NodeType.Generated or NodeType.LowOrbitHub &&
        acceleration > 0f && acceleration <= float.MaxValue / 3f ? acceleration * 3f : acceleration;

    public void Dispose() => patches.UnpatchSelf();
}
