using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using Objects;
using UnityEngine;

namespace ComputeShaders;

// Replace only the rendering calls. The game still runs every device update,
// including its native speed, sound, power, network and logic code.
internal sealed class MachineDetail
{
    private struct Turn
    {
        internal Thing Owner;
        internal long Id;
        internal Vector3 Axis;
        internal float Degrees;
    }

    // Unity's object equality can cross the managed/native boundary. The
    // exact transform instance and its owner's lifetime identify a turn.
    private sealed class Identity : IEqualityComparer<Transform>
    {
        internal static readonly Identity Instance = new();
        public bool Equals(Transform a, Transform b) => ReferenceEquals(a, b);
        public int GetHashCode(Transform key) => key.GetHashCode();
    }

    private static volatile MachineDetail current;
    internal static Func<Vector3, bool> HiddenDetail;
    private static bool attempted, ready;
    private const string PatchId = "local.millerstide.sphere.compute.machinevisuals";
    // Stagger updates instead of flushing an entire base on one frame.
    private readonly Dictionary<Transform, Turn>[] groups = new Dictionary<Transform, Turn>[16];
    private MachineFrustum frustum;
    private int frame, level, saved, previous, mainThread, pending, speedMask;
    private bool readView, failedProbe;
    private float sampleStart, nearSquared;
    private Vector3 eye, forward;
    private Camera view;
    private Thing lastOwner;
    private Vector3 lastPosition;
    private bool lastOccluded, lastHidden;
    private Func<Vector3, bool> lastProbe;

    // Install before the first world and leave a pass-through until needed.
    // Preparing Harmony on a frame that already missed its budget is costly.
    internal MachineDetail()
    {
        if (!attempted) Install();
    }

    internal bool Active => current == this && (previous > 0 || saved > 0);
    internal string Status => level == 0 ? "Native machine visuals" :
        !ready ? "Machine detail unavailable" : previous > 0 ? $"Machines • {previous} fewer visual writes/s" :
        saved > 0 ? "Optimizing machine visuals" : "Native machine visuals";

    internal void Tick(Camera camera, int level)
    {
        if (level is not (1 or 2) || !camera || !camera.isActiveAndEnabled)
        {
            if (this.level != 0) Reset();
            return;
        }
        float now = Time.unscaledTime;
        if (!ReferenceEquals(view, camera))
        {
            if (this.level != 0) Reset();
            view = camera;
            mainThread = Environment.CurrentManagedThreadId;
            sampleStart = now;
        }
        this.level = level;
        if (!ready) return;
        nearSquared = level == 1 ? 400f : 144f;
        speedMask = level == 1 ? 3 : 7;
        readView = false;
        frustum.Reset();
        lastOwner = null;
        if (current != this) current = this;
        ++frame;
        if (pending != 0)
        {
            // Performance coalesces up to 16 hidden turns. Balanced still
            // commits each hidden rotor every four frames. A reveal consumes
            // pending degrees immediately, independent of this schedule.
            int period = level == 1 ? 4 : groups.Length;
            for (int i = frame & (period - 1); i < groups.Length && pending > 0; i += period)
                Flush(groups[i]);
        }

        float elapsed = now - sampleStart;
        if (elapsed < 1f) return;
        previous = (int)(saved / elapsed + .5f);
        saved = 0;
        sampleStart = now;
    }

    internal void Reset()
    {
        if (current == this) current = null;
        view = null;
        lastOwner = null;
        lastProbe = null;
        failedProbe = false;
        level = frame = saved = previous = 0;
        if (pending != 0) foreach (var group in groups) Flush(group);
    }

    internal static void Unpatch()
    {
        current?.Reset();
        HiddenDetail = null;
        try { if (ready) new Harmony(PatchId).UnpatchSelf(); }
        catch (Exception e) { Debug.LogWarning("Compute Shaders could not remove inactive animation hooks. " + e.Message); }
        attempted = ready = false;
    }

    private void Flush(Dictionary<Transform, Turn> group)
    {
        if (group == null || group.Count == 0) return;
        foreach (var pair in group)
        {
            var turn = pair.Value;
            if (pair.Key && turn.Owner && !turn.Owner.IsBeingDestroyed && turn.Owner.ReferenceId == turn.Id)
                pair.Key.Rotate(turn.Axis, turn.Degrees);
        }
        pending -= group.Count;
        group.Clear();
    }

    private bool Hidden(Thing owner)
    {
        // No camera transform calls in scenes without a rotating machine.
        if (!readView)
        {
            if (!view) return false;
            var pose = view.transform;
            eye = pose.position;
            forward = pose.forward;
            readView = true;
        }
        var position = owner.Position;
        var probe = HiddenDetail;
        // Both cutters on a crusher share an owner. One visibility query
        // per consecutive set of turns, refreshed on every frame or reveal.
        bool occluded = owner.IsOccluded;
        if (ReferenceEquals(lastOwner, owner) && lastOccluded == occluded &&
            ReferenceEquals(lastProbe, probe) && lastPosition.Equals(position)) return lastHidden;
        lastOwner = owner;
        lastPosition = position;
        lastOccluded = occluded;
        lastProbe = probe;
        lastHidden = false;
        var offset = position - eye;
        if (!(offset.sqrMagnitude > nearSquared)) return false;
        if (occluded || Vector3.Dot(offset, forward) < -12f) return lastHidden = true;
        if (frustum.Outside(view, position)) return lastHidden = true;
        if (probe == null || failedProbe) return false;
        try { return lastHidden = probe(position); }
        catch (Exception e)
        {
            failedProbe = true;
            Debug.LogWarning("Compute Shaders disabled machine visibility hints. " + e.Message);
            return false;
        }
    }

    private static void Rotate(Transform target, Vector3 axis, float degrees, Thing owner)
    {
        var self = current;
        if (self == null || owner.IsCursor || self.mainThread != Environment.CurrentManagedThreadId)
        {
            target.Rotate(axis, degrees);
            return;
        }
        // Leave a generous margin around the camera for the tallest turbine.
        // Never decimate visible rotation. Spin up to the current angle on the
        // first visible update, including when the player turns in place.
        bool hidden = self.Hidden(owner);
        if (!hidden && self.pending == 0)
        {
            target.Rotate(axis, degrees);
            return;
        }
        int slot = (target.GetHashCode() >> 2) & (self.groups.Length - 1);
        var group = self.groups[slot];
        if (group != null && group.Count != 0 && group.TryGetValue(target, out var turn))
        {
            if (ReferenceEquals(turn.Owner, owner) && turn.Id == owner.ReferenceId)
            {
                if (turn.Axis.Equals(axis))
                {
                    degrees += turn.Degrees;
                    ++self.saved;
                }
                else target.Rotate(turn.Axis, turn.Degrees);
            }
            if (!hidden && group.Remove(target)) --self.pending;
        }
        if (!hidden)
        {
            target.Rotate(axis, degrees);
            return;
        }
        if (group == null) self.groups[slot] = group = new(Identity.Instance);
        int count = group.Count;
        group[target] = new Turn { Owner = owner, Id = owner.ReferenceId, Axis = axis, Degrees = degrees };
        self.pending += group.Count - count;
    }

    private static void Speed(Animator animator, int id, float speed, Thing owner, float prior)
    {
        var self = current;
        // The animator continues playing. Forward every change, including
        // stopping, and periodically reassert a stable speed after a rebind.
        if (self != null && speed == prior && !owner.IsCursor &&
            self.mainThread == Environment.CurrentManagedThreadId &&
            owner.CurrentCameraDistanceSquared > self.nearSquared &&
            ((self.frame + (owner.GetHashCode() >> 2)) & self.speedMask) != 0)
        {
            ++self.saved;
            return;
        }
        animator.SetFloat(id, speed);
    }

    private static void Install()
    {
        attempted = true;
        try
        {
            var harmony = new Harmony(PatchId);
            var hook = new HarmonyMethod(typeof(MachineDetail), nameof(VisualCalls));
            void Patch(Type type, string name, params Type[] args)
            {
                var method = AccessTools.DeclaredMethod(type, name, args);
                if (method != null) harmony.Patch(method, transpiler: hook);
            }
            Patch(typeof(WindTurbineGenerator), "SetTurbineRotationSpeed", typeof(float));
            Patch(typeof(PoweredVent), "UpdateEachFrame");
            Patch(typeof(IceCrusher), "UpdateEachFrame");
            Patch(typeof(Centrifuge), "UpdateEachFrame");
            ready = true;
        }
        catch (Exception ex)
        {
            // Partial wrappers always pass through while current is null.
            try { new Harmony(PatchId).UnpatchSelf(); } catch { }
            Debug.LogWarning("Compute Shaders kept native machine animation. " + ex.Message);
        }
    }

    private static IEnumerable<CodeInstruction> VisualCalls(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        var code = new List<CodeInstruction>(instructions);
        var type = original.DeclaringType;
        var rotate = typeof(Transform).GetMethod(nameof(Transform.Rotate), new[] { typeof(Vector3), typeof(float) });
        var set = typeof(Animator).GetMethod(nameof(Animator.SetFloat), new[] { typeof(int), typeof(float) });
        bool wind = type == typeof(WindTurbineGenerator);
        var prior = wind ? type.GetField("_turbineRotationSpeed", BindingFlags.Instance | BindingFlags.NonPublic) : null;
        // If the game or another mod changes this layout, leave the method alone.
        if (code.FindAll(i => i.Calls(rotate)).Count != (type == typeof(IceCrusher) ? 2 : 1) ||
            code.FindAll(i => i.Calls(set)).Count != (wind ? 1 : 0) ||
            wind && prior?.FieldType != typeof(float)) return code;
        for (int i = code.Count - 1; i >= 0; --i)
        {
            var ins = code[i];
            bool speed = ins.Calls(set);
            if (!speed && !ins.Calls(rotate)) continue;
            // Keep the original branch labels on the first inserted instruction.
            ins.opcode = OpCodes.Ldarg_0;
            ins.operand = null;
            code.Insert(i + 1, new CodeInstruction(OpCodes.Call,
                typeof(MachineDetail).GetMethod(speed ? nameof(Speed) : nameof(Rotate), BindingFlags.Static | BindingFlags.NonPublic)));
            if (speed)
            {
                code.Insert(i + 1, new CodeInstruction(OpCodes.Dup));
                code.Insert(i + 2, new CodeInstruction(OpCodes.Ldfld, prior));
            }
        }
        return code;
    }
}
