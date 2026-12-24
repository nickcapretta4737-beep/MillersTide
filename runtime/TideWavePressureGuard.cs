using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

// Route only the actual pressure-damage calls. The native solver and AAF
// still calculate stress, pressure limits, and the protection of adjoining faces.
internal sealed class TideWavePressureGuard : IDisposable
{
    private readonly Harmony patches = new(TidePlugin.ModId + ".wavePressure");

    internal TideWavePressureGuard()
    {
        try { Patch(typeof(Atmosphere), nameof(Atmosphere.ReactWithStructures), Type.EmptyTypes); }
        catch (Exception e) { Debug.LogWarning($"Miller's Tide could not guard native wave pressure. {e}"); }
        try
        {
            // AAF modifies the native face lookup and handles its older solid
            // cells in a separate postfix. It is optional and may load after us.
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType("AdvancedAirtightFrames.PressureWholeCell", false);
                if (type == null) continue;
                Patch(type, "Evaluate", new[] { typeof(Atmosphere), typeof(bool) });
                break;
            }
        }
        catch (Exception e) { Debug.LogWarning($"Miller's Tide could not guard AAF wave pressure. {e}"); }
    }

    private void Patch(Type type, string name, Type[] args)
    {
        var method = AccessTools.DeclaredMethod(type, name, args);
        if (method == null || method.ReturnType != typeof(void) || method.IsStatic != (type != typeof(Atmosphere)))
            throw new MissingMethodException(type.FullName, name);
        patches.Patch(method, transpiler: new HarmonyMethod(typeof(TideWavePressureGuard), nameof(Redirect)));
    }

    internal static IEnumerable<CodeInstruction> Redirect(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        var code = new List<CodeInstruction>(instructions);
        var sample = typeof(AtmosphericsController).GetMethod(nameof(AtmosphericsController.SampleGlobalAtmosphere),
            new[] { typeof(WorldGrid), typeof(bool) });
        var damage = typeof(IndestructableDamageState).GetMethod(nameof(IndestructableDamageState.Damage),
            new[] { typeof(ChangeDamageType), typeof(float), typeof(DamageUpdateType) });
        var ctor = typeof(WorldGrid).GetConstructor(new[] { typeof(Grid3) });
        int read = code.FindIndex(i => i.Calls(sample));
        int hit = code.FindIndex(i => i.Calls(damage));
        // The stock solver loads a WorldGrid. AAF constructs one from a
        // Grid3 local. Reuse that exact side of the pressure comparison.
        bool construct = read >= 3 && code[read - 2].opcode == OpCodes.Newobj && Equals(code[read - 2].operand, ctor);
        int local = read - (construct ? 3 : 2);
        var slots = __originalMethod.GetMethodBody()?.LocalVariables;
        int slot = local < 0 ? -1 : code[local].opcode.Value switch
        {
            >= 6 and <= 9 => code[local].opcode.Value - OpCodes.Ldloc_0.Value,
            _ => code[local].operand is LocalVariableInfo info ? info.LocalIndex : -1
        };
        if (slot < 0 || hit <= read || read != code.FindLastIndex(i => i.Calls(sample)) ||
            hit != code.FindLastIndex(i => i.Calls(damage)) || code[read - 1].opcode != OpCodes.Ldc_I4_1 ||
            !code[local].IsLdloc() || slots == null || slot >= slots.Count ||
            slots[slot].LocalType != (construct ? typeof(Grid3) : typeof(WorldGrid)))
            throw new InvalidOperationException("Unexpected pressure-damage calculation.");

        var change = code[hit];
        var air = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(change);
        air.blocks.AddRange(change.blocks);
        change.blocks.Clear();
        code.Insert(hit++, air);
        code.Insert(hit++, new CodeInstruction(code[local].opcode, code[local].operand));
        if (construct) code.Insert(hit, new CodeInstruction(OpCodes.Newobj, ctor));
        change.opcode = OpCodes.Call;
        change.operand = typeof(TideWavePressureGuard).GetMethod(nameof(Apply), BindingFlags.NonPublic | BindingFlags.Static);
        return code;
    }

    internal static void Apply(IndestructableDamageState state, ChangeDamageType change, float amount,
        DamageUpdateType kind, Atmosphere air, WorldGrid opposite)
    {
        if (kind == DamageUpdateType.Brute && change == ChangeDamageType.Increment && amount > 0f &&
            TideSchedule.OceanFrame is { Active: true } && WorldManager.CurrentWorldId == TidePlugin.WorldId &&
            state.Parent is Structure part && WaveImpact.HasSteelWaveRule(part) &&
            (TideRoomWater.WaveWaterAt(air.ParentGridController, air.WorldGrid) ||
             TideRoomWater.WaveWaterAt(air.ParentGridController, opposite))) return;
        state.Damage(change, amount, kind);
    }

    public void Dispose() => patches.UnpatchSelf();
}
