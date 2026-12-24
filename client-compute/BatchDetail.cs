using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using HarmonyLib;
using UnityEngine;

namespace ComputeShaders;

// DrawCall shares a single block between groups. Leave the game's material
// loop, geometry, shadows and cameras alone. Skip an array upload only when
// the same full value is already in that particular slot of the same block.
internal sealed class BatchDetail
{
    private const string Id = "local.millerstide.sphere.compute.batch";
    private static Harmony harmony;
    private static MethodInfo[] methods;
    private static volatile BatchDetail current;
    private static volatile bool matched;
    // SetFloat/SetVector can change one property every frame. Keep aliases
    // with their property so those writes don't evict every static pipe and
    // cable group from the cache. Bound the total number of retained arrays.
    private sealed class Slot
    {
        internal Array Value;
        internal Dictionary<Array, Array> Aliases;
        internal bool Edited, Bypass;
    }
    private readonly Dictionary<int, Slot> slots = new(64);
    private readonly Slot[] pool = new Slot[64];
    private int aliasCount;
    private bool edits;
    private MaterialPropertyBlock block;
    private volatile bool failed, dirty;
    private bool invalidated;
    private int owner, level, comparisons, hits, recent, frames;
    private int emptyFrames, cooldown;

    internal BatchDetail()
    {
        try
        {
            if (harmony == null) Install();
            failed = !matched;
        }
        catch (Exception) { failed = true; }
    }

    internal bool Active => current == this && !failed && (recent > 0 || hits > 0);
    internal string Status => failed ? "Batch cache unavailable" : current != this ? "Native batches" :
        recent > 0 ? $"Batch uploads avoided last frame • {recent}" :
        hits > 0 ? $"Batch uploads avoided this frame • {hits}" : "Native batch uploads";

    internal void Tick(Camera camera, int level)
    {
        if (level is not (1 or 2))
        {
            // The native passes during a comparison can change the shared
            // block. Drop those references once but keep the retry clocks.
            if (current == this) Suspend();
            return;
        }
        if (failed || !camera || !camera.isActiveAndEnabled)
        {
            if (current == this || cooldown > 0) Reset();
            return;
        }
        if (cooldown > 0) { --cooldown; return; }
        if (hits != 0) emptyFrames = 0;
        else if (++emptyFrames >= 60)
        {
            // Avoid hashing arrays every frame in a base with no reuse.
            // Inactive wrappers forward straight to Unity.
            Suspend();
            cooldown = 300;
            return;
        }
        try
        {
            if (!matched || (current != null && current != this)) { failed = true; Reset(); return; }
            // Install already checked every target. Keep patch inspection
            // independent of the number of off/on and cooldown transitions.
            if (++frames >= 300)
            {
                frames = 0;
                if (Conflict()) { failed = true; Reset(); return; }
            }
            if (current != this)
            {
                owner = Environment.CurrentManagedThreadId;
                current = this;
            }
            if (this.level != level && level == 1 && aliasCount > 128) Clear();
            if (edits)
            {
                for (int i = 0; i < slots.Count; ++i) pool[i].Edited = pool[i].Bypass = false;
                edits = false;
            }
            this.level = level;
            comparisons = 16;
            invalidated = false;
            recent = hits;
            hits = 0;
        }
        catch (Exception) { failed = true; Reset(); }
    }

    private void Invalidate(Slot slot)
    {
        slot.Value = null;
        if (slot.Aliases == null || slot.Aliases.Count == 0) return;
        aliasCount -= slot.Aliases.Count;
        slot.Aliases.Clear();
    }

    private void Clear()
    {
        for (int i = 0; i < slots.Count; ++i)
        {
            var slot = pool[i];
            Invalidate(slot);
            slot.Edited = slot.Bypass = false;
        }
        if (slots.Count != 0) slots.Clear();
        edits = false;
        block = null;
        dirty = false;
    }

    private void Suspend()
    {
        if (current == this) current = null;
        Clear();
        recent = hits = emptyFrames = 0;
    }

    internal void Reset()
    {
        Suspend();
        cooldown = 0;
    }

    private static void Changed()
    {
        var cache = current;
        if (cache == null) return;
        if (cache.owner != Environment.CurrentManagedThreadId) cache.failed = true;
        cache.dirty = true;
    }

    // Both supported setters write only the property in argument 1,
    // including when they initialize a new array in the shared block.
    // Registration, removal and faults still invalidate the entire block.
    private static void ChangedProperty(int __1)
    {
        var cache = current;
        if (cache == null || cache.failed) return;
        if (cache.owner != Environment.CurrentManagedThreadId) { cache.failed = true; return; }
        if (cache.dirty || !cache.slots.TryGetValue(__1, out var slot) || slot.Value == null) return;
        cache.Invalidate(slot);
        // Interleaved edits and draws on a hot property are cheaper left
        // to Unity for the rest of this frame. Other properties still reuse.
        slot.Bypass = slot.Edited;
        slot.Edited = cache.edits = true;
    }

    private bool Reuse<T>(MaterialPropertyBlock target, int key, T[] values) where T : struct
    {
        if (failed) return false;
        if (owner != Environment.CurrentManagedThreadId) { failed = true; return false; }
        if (dirty)
        {
            // Interleaved edits and draws can otherwise repeatedly clear
            // both dictionaries. Pass through until the next frame.
            if (invalidated) return false;
            invalidated = true;
        }
        if (dirty || !ReferenceEquals(target, block))
        {
            Clear();
            block = target;
        }
        if (target == null || values == null || values.Length == 0 || values.Length > 1023)
        {
            dirty = true;
            return false;
        }
        if (!slots.TryGetValue(key, out var slot))
        {
            if (slots.Count == pool.Length) return false;
            slot = pool[slots.Count] ??= new Slot();
            slots.Add(key, slot);
        }
        if (slot.Bypass) return false;
        var previous = slot.Value;
        if (previous == null)
        {
            slot.Value = values;
            return false;
        }
        if (!ReferenceEquals(previous, values))
        {
            // Property arrays can have different owners and equal contents.
            // Compare bytes once, including unused tails, signed zero and NaNs.
            // Keep comparison work bounded even when every group differs.
            Array canonical = null;
            if ((slot.Aliases == null || !slot.Aliases.TryGetValue(values, out canonical)) &&
                comparisons > 0 && previous is T[] prior && prior.Length == values.Length &&
                aliasCount < (level == 1 ? 128 : 512))
            {
                --comparisons;
                if (MemoryMarshal.AsBytes(new ReadOnlySpan<T>(prior)).SequenceEqual(
                    MemoryMarshal.AsBytes(new ReadOnlySpan<T>(values)))) canonical = previous;
                // Remember negative checks as well. A run of unrelated
                // groups should never consume every frame's comparisons.
                (slot.Aliases ??= new()).Add(values, canonical);
                ++aliasCount;
            }
            if (!ReferenceEquals(previous, canonical))
            {
                slot.Value = canonical ?? values;
                return false;
            }
        }
        ++hits;
        return true;
    }

    private static bool Skip<T>(MaterialPropertyBlock target, int key, T[] values) where T : struct
    {
        var cache = current;
        if (cache == null || !matched) return false;
        try { return cache.Reuse(target, key, values); }
        catch (Exception) { cache.failed = true; return false; }
    }

    private static void FloatArray(MaterialPropertyBlock target, int key, float[] values)
    {
        if (Skip(target, key, values)) return;
        try { target.SetFloatArray(key, values); }
        catch { Changed(); throw; }
    }

    private static void VectorArray(MaterialPropertyBlock target, int key, Vector4[] values)
    {
        if (Skip(target, key, values)) return;
        try { target.SetVectorArray(key, values); }
        catch { Changed(); throw; }
    }

    private static bool Conflict()
    {
        foreach (var method in methods)
        {
            if (method == null) return true;
            var patches = Harmony.GetPatchInfo(method);
            if (patches == null) continue;
            foreach (string id in patches.Owners) if (id != Id) return true;
        }
        return false;
    }

    private static void Install()
    {
        var type = typeof(Rendering.DrawCall);
        methods = new[] { type.GetMethod("Draw"), type.GetMethod("Register"), type.GetMethod("Deregister"),
            type.GetMethod("SetFloat"), type.GetMethod("SetVector"),
            AccessTools.Method(type, "GetFloatPropertyList"), AccessTools.Method(type, "GetVectorPropertyList") };
        if (Conflict()) return;
        if (!KnownSetter(methods[3], typeof(float)) || !KnownSetter(methods[4], typeof(Vector4))) return;
        harmony = new Harmony(Id);
        try
        {
            var invalidate = new HarmonyMethod(AccessTools.Method(typeof(BatchDetail), nameof(Changed)));
            var changedProperty = new HarmonyMethod(AccessTools.Method(typeof(BatchDetail), nameof(ChangedProperty)));
            for (int i = 1; i <= 4; ++i) harmony.Patch(methods[i], prefix: i <= 2 ? invalidate : changedProperty);
            harmony.Patch(methods[0], transpiler: new HarmonyMethod(AccessTools.Method(typeof(BatchDetail), nameof(Rewrite))));
            if (!matched) Unpatch();
        }
        catch { Unpatch(); throw; }
    }

    private static bool KnownSetter(MethodInfo method, Type valueType)
    {
        var args = method.GetParameters();
        return !method.IsStatic && method.ReturnType == typeof(void) && args.Length == 3 &&
            args[0].ParameterType == typeof(Matrix4x4) && args[1].ParameterType == typeof(int) &&
            args[2].ParameterType == valueType;
    }

    // Retain all labels and exception blocks. Unknown versions keep the
    // original instructions, including both Unity setters.
    private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions)
    {
        var code = new List<CodeInstruction>(instructions);
        var setFloat = typeof(MaterialPropertyBlock).GetMethod("SetFloatArray", new[] { typeof(int), typeof(float[]) });
        var setVector = typeof(MaterialPropertyBlock).GetMethod("SetVectorArray", new[] { typeof(int), typeof(Vector4[]) });
        var shared = typeof(Rendering.DrawCall).GetField("_materialPropertyBlock", BindingFlags.NonPublic | BindingFlags.Static);
        CodeInstruction floats = null, vectors = null;
        int writes = 0, draws = 0, loads = 0;
        foreach (var instruction in code)
        {
            if (instruction.operand is FieldInfo field && field == shared)
            {
                if (instruction.opcode == OpCodes.Ldsfld) ++loads;
                else ++writes;
            }
            if (instruction.operand is not MethodInfo method) continue;
            if (method.DeclaringType == typeof(MaterialPropertyBlock))
            {
                ++writes;
                if (instruction.opcode != OpCodes.Callvirt) continue;
                if (method == setFloat) floats = instruction;
                if (method == setVector) vectors = instruction;
            }
            if (method.DeclaringType == typeof(Graphics) && method.Name == "DrawMeshInstanced" &&
                method.GetParameters().Length == 6) ++draws;
        }
        matched = loads == 3 && writes == 2 && floats != null && vectors != null && draws == 1;
        if (!matched) return code;
        floats.opcode = vectors.opcode = OpCodes.Call;
        floats.operand = AccessTools.Method(typeof(BatchDetail), nameof(FloatArray));
        vectors.operand = AccessTools.Method(typeof(BatchDetail), nameof(VectorArray));
        return code;
    }

    internal static void Unpatch()
    {
        current?.Reset();
        try { harmony?.UnpatchSelf(); }
        catch (Exception) { }
        harmony = null;
        methods = null;
        matched = false;
    }
}
