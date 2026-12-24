using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Structures;
using Assets.Scripts.Util;
using UnityEngine;

namespace MillersTide;

internal sealed partial class TideLiquidSurface
{
    // Stationeers submits at most one instancing batch. Only the current
    // wet cells are drawn, in native color and flow order.
    private const int Capacity = 1023;
    private const float Inset = 0.1f;
    private const float Tolerance = 0.002f;
    private readonly Matrix4x4[] draw = new Matrix4x4[Capacity];
    // The game reuses its input buffer and can reorder cells. Keep an exact
    // snapshot only for settled batches. The native flow and colour buffers
    // still pass through each frame, including changes at constant height.
    private readonly Matrix4x4[] settled = new Matrix4x4[Capacity];
    private readonly List<(Grid3 a, Grid3 b, bool open)> seams = new();
    private int settledCount;
    private readonly Vector4[] settledFlows = new Vector4[Capacity];
    private readonly List<KeyValuePair<Grid3, int>> spillSources = new(Capacity);
    private int settledFlowCount;
    // Preserve the native order for heights. A second grid index is needed only
    // when a cell moves, appears or disappears while we still need its old data.
    private Dictionary<Grid3, int> visible = new(Capacity);
    private Dictionary<Grid3, int> spare = new(Capacity);
    private Dictionary<Grid3, int> priorCells;
    private readonly (float bottom, float height)[] priorWater = new (float, float)[Capacity];
    private Dictionary<Grid3, (Grid3 feeder, float age)> fronts = new(Capacity);
    private Dictionary<Grid3, (Grid3 feeder, float age)> advancing = new(Capacity);
    private GridController lastWorld;
    private int lastFrame;

    internal readonly struct Spill
    {
        internal readonly Vector3 Lip;
        internal readonly int X, Z;
        internal readonly float Drop, Length, Width, Strength;

        internal Spill(Vector3 lip, int x, int z, float drop, float length, float width, float strength)
        {
            Lip = lip;
            X = x;
            Z = z;
            Drop = drop;
            Length = length;
            Width = width;
            Strength = strength;
        }
    }

    // Stationeers can write new flows into the same array without changing
    // any heights. Only reuse the source pairs for an exact settled batch.
    internal int CollectSpills(GridController world, Vector4[] flows, Vector3 eye, Span<Spill> results)
    {
        if (flows == null || world != lastWorld || results.IsEmpty) return 0;
        int count = 0;
        int length = Math.Min(settledCount, flows.Length);
        if (length > 0 && settledFlowCount == length &&
            MemoryMarshal.AsBytes(flows.AsSpan(0, length)).SequenceEqual(MemoryMarshal.AsBytes(settledFlows.AsSpan(0, length))))
        {
            foreach (var source in spillSources)
                if (TrySpill(source, false, ref results[count]) && ++count == results.Length) break;
            return count;
        }
        settledFlowCount = 0;
        spillSources.Clear();
        foreach (var pair in visible)
            // If we hit the draw limit the scan is incomplete. Do not
            // reuse that prefix when the camera moves to a different sill.
            if (TrySpill(pair, length > 0, ref results[count]) && ++count == results.Length) return count;
        if (length > 0) Array.Copy(flows, settledFlows, length);
        settledFlowCount = length;
        return count;

        bool TrySpill(KeyValuePair<Grid3, int> pair, bool remember, ref Spill result)
        {
            int index = pair.Value;
            if (index >= flows.Length) return false;
            var v = flows[index];
            float dx = v.y - v.x, dz = v.z - v.w;
            bool alongX = Mathf.Abs(dx) > Mathf.Abs(dz);
            float strength = Mathf.Abs(alongX ? dx : dz);
            if (!(strength > .005f && strength <= 1f)) return false;
            int sign = Math.Sign(alongX ? dx : dz);
            Grid3 key = pair.Key, axis = alongX ? Grid3.East : Grid3.North;
            Grid3 upstream = sign > 0 ? key - axis : key + axis;
            if (Surging(key) || Surging(upstream)) return false;
            if (!visible.TryGetValue(upstream, out int donor) ||
                visible.ContainsKey(key + Grid3.Up) || visible.ContainsKey(upstream + Grid3.Up)) return false;
            ref readonly Matrix4x4 high = ref draw[donor];
            ref readonly Matrix4x4 low = ref draw[index];
            float top = high.m13 + high.m11 * .5f;
            float drop = top - (low.m13 + low.m11 * .5f);
            if (drop <= .035f) return false;
            // The eye and passage are live even on a settled batch. Keep
            // distant or obstructed candidates so they can appear immediately.
            if (remember) spillSources.Add(pair);
            if (eye.y < top - drop) return false;
            float x = low.m03 - eye.x, z = low.m23 - eye.z, y = top - eye.y;
            if (x * x + z * z + y * y > 24f * 24f) return false;
            float run = alongX ? low.m00 : low.m22;
            float gap = alongX ? sign * (low.m03 - high.m03) - (run + high.m00) * .5f :
                sign * (low.m23 - high.m23) - (run + high.m22) * .5f;
            if (run < .08f || Mathf.Abs(gap) > Tolerance || !IsOpenPassage(world, key, upstream, false)) return false;
            int sx = alongX ? sign : 0, sz = alongX ? 0 : sign;
            var lip = new Vector3(low.m03 - sx * run * .5f, top, low.m23 - sz * run * .5f);
            float width = world.GetFaceStructures(key.Middle(upstream)).Count == 0 ? 1.52f : .89f;
            result = new Spill(lip, sx, sz, drop, Math.Min(run * .94f, .6f + drop), width, strength);
            return true;
        }
    }

    internal void Reset()
    {
        settledCount = settledFlowCount = 0;
        spillSources.Clear();
        seams.Clear();
        ResetSurges();
        lastWorld = null;
        visible.Clear();
        spare.Clear();
        priorCells = null;
        fronts.Clear();
        advancing.Clear();
    }

    internal Matrix4x4[] Prepare(GridController world, Matrix4x4[] native, int count, int frame, float seconds,
        Vector4[] flows = null, double now = 0d)
    {
        if (count <= 0 || count > Capacity || count > native.Length)
        {
            Reset();
            return native;
        }

        // No render call is made for an empty batch. Never interpolate from a
        // cell that disappeared, a prior world, or a frame before a long stall.
        bool continuous = ReferenceEquals(lastWorld, world) && frame == lastFrame + 1 && seconds > 0 && seconds < 0.25f;
        if (continuous && !HasSurges && settledCount == count &&
            MemoryMarshal.AsBytes(native.AsSpan(0, count)).SequenceEqual(MemoryMarshal.AsBytes(settled.AsSpan(0, count))) &&
            SeamsUnchanged(world))
        {
            lastFrame = frame;
            return draw;
        }
        settledCount = settledFlowCount = 0;
        seams.Clear();
        float retention = continuous ? Mathf.Exp(-14f * TideFlowTiming.Multiplier * seconds) : 0f;
        lastWorld = world;
        lastFrame = frame;
        bool sameLayout = continuous && SameCells(native, count);
        if (!sameLayout && !IndexCells(native, count)) return native;
        Array.Copy(native, draw, count);

        if (TideSchedule.OceanFrame is { } ocean)
            RecoverDoorSurge(world, native, flows, ocean, now, continuous);
        if (surges.Count > 0) BeginSurges(world, native, now, continuous, seconds);
        foreach (var pair in visible)
        {
            Grid3 key = pair.Key;
            ref Matrix4x4 m = ref draw[pair.Value];
            float bottom = m.m13 - m.m11 * 0.5f;
            if (continuous && !Surging(key) && TryPrevious(key, pair.Value, out var old) && Mathf.Abs(old.bottom - bottom) < Tolerance &&
                Mathf.Abs(old.height - m.m11) > 0.001f && !visible.ContainsKey(key + Grid3.Up))
            {
                // Keep the floor anchored. Stacked cells must still touch.
                m.m11 += (old.height - m.m11) * retention;
                m.m13 = bottom + 0.5f * m.m11;
            }
            // Use unmodified dimensions to test each seam, including cells
            // with a different open doorway on the opposite face.
            ref readonly Matrix4x4 source = ref native[pair.Value];
            if (source.m00 >= 2f && source.m22 >= 2f) continue;
            Vector3 center = key.ToVector3();
            if (source.m00 < 2f && HasInset(center.x - source.m03, source.m00) &&
                visible.TryGetValue(key + Grid3.East, out int east) &&
                HasInset(native[east].m03 - (center.x + 2f), native[east].m00) &&
                CheckSeam(world, key, key + Grid3.East))
            {
                m.m00 += Inset;
                m.m03 += Inset * 0.5f;
                draw[east].m00 += Inset;
                draw[east].m03 -= Inset * 0.5f;
                EaseArrival(native, key, key + Grid3.East, pair.Value, east, retention);
            }
            if (source.m22 < 2f && HasInset(center.z - source.m23, source.m22) &&
                visible.TryGetValue(key + Grid3.North, out int north) &&
                HasInset(native[north].m23 - (center.z + 2f), native[north].m22) &&
                CheckSeam(world, key, key + Grid3.North))
            {
                m.m22 += Inset;
                m.m23 += Inset * 0.5f;
                draw[north].m22 += Inset;
                draw[north].m23 -= Inset * 0.5f;
                EaseArrival(native, key, key + Grid3.North, pair.Value, north, retention);
            }
        }

        // Resolve open seams first. Never shorten a cell that already has
        // another wet cell beyond it or alongside the moving front.
        advancing.Clear();
        if (continuous && (!sameLayout || fronts.Count != 0))
            foreach (var pair in visible)
                if (!Surging(pair.Key) && (fronts.ContainsKey(pair.Key) || !priorCells.ContainsKey(pair.Key)))
                    Advance(world, native, pair.Key, pair.Value, seconds, flows);
        (fronts, advancing) = (advancing, fronts);

        // Either end of a doorway can be the receiving cell. Save heights
        // only once all doorway pairs have been processed.
        priorCells = visible;
        bool stable = !HasSurges && fronts.Count == 0;
        foreach (var pair in visible)
        {
            ref readonly Matrix4x4 m = ref draw[pair.Value];
            if (m.m11 != native[pair.Value].m11) stable = false;
            priorWater[pair.Value] = (m.m13 - m.m11 * 0.5f, m.m11);
        }
        if (stable)
        {
            Array.Copy(native, settled, count);
            settledCount = count;
        }
        // Keep the full wet footprint for history. Clips only affect this draw.
        if (surges.Count > 0) ClipSurges();
        return draw;
    }

    // Paired indices stay valid when heights alone change.
    private bool TryPrevious(Grid3 key, int index, out (float bottom, float height) value)
    {
        if (!ReferenceEquals(visible, priorCells)) return TryPrevious(key, out value);
        value = priorWater[index];
        return true;
    }

    private bool TryPrevious(Grid3 key, out (float bottom, float height) value)
    {
        if (priorCells != null && priorCells.TryGetValue(key, out int index))
        {
            value = priorWater[index];
            return true;
        }
        value = default;
        return false;
    }

    // Both faces must still match the same 2 m cell to within inset tolerance.
    // This also catches native buffer reorders and in-place wall edits. Live
    // seams, waves and interpolation are processed even on a match.
    private bool SameCells(Matrix4x4[] native, int count)
    {
        if (count != visible.Count) return false;
        foreach (var pair in visible)
        {
            if (pair.Value >= count) return false;
            ref readonly var m = ref native[pair.Value];
            Vector3 center = pair.Key.ToVector3();
            if (!IsCell(in m) || !MatchesInset((m.m13 - m.m11 * .5f) - (center.y - 1f)) ||
                !MatchesAxis(m.m03 - center.x, m.m00) || !MatchesAxis(m.m23 - center.z, m.m22)) return false;
        }
        return true;
    }

    private bool IndexCells(Matrix4x4[] native, int count)
    {
        (visible, spare) = (spare, visible);
        visible.Clear();
        for (int i = 0; i < count; i++)
        {
            ref readonly Matrix4x4 m = ref native[i];
            if (!IsCell(in m))
                continue;
            float bottom = m.m13 - m.m11 * 0.5f;
            Grid3 key = new WorldGrid(new Vector3(m.m03, bottom + 1f, m.m23)).Value;
            Vector3 center = key.ToVector3();
            if (!MatchesInset(bottom - (center.y - 1f)) ||
                !MatchesAxis(m.m03 - center.x, m.m00) || !MatchesAxis(m.m23 - center.z, m.m22))
                continue;
            if (!visible.TryAdd(key, i))
            {
                // Ambiguous cell identity. Keep the original batch intact.
                Reset();
                return false;
            }
        }

        return true;
    }

    // The open state, door, crew module, or terrain can change even when all
    // water levels are identical. Recheck both open and closed candidates.
    private bool CheckSeam(GridController world, Grid3 a, Grid3 b)
    {
        bool open = IsOpenDoor(world, a, b);
        seams.Add((a, b, open));
        return open;
    }

    private bool SeamsUnchanged(GridController world)
    {
        foreach (var seam in seams)
            if (seam.open != IsOpenDoor(world, seam.a, seam.b)) return false;
        return true;
    }

    private void Advance(GridController world, Matrix4x4[] native, Grid3 key, int index, float seconds, Vector4[] flows)
    {
        if (visible.ContainsKey(key + Grid3.Up))
            return;
        Grid3 feeder = default;
        int neighbors = 0;
        if (visible.ContainsKey(key - Grid3.East)) { feeder = key - Grid3.East; neighbors++; }
        if (visible.ContainsKey(key + Grid3.East)) { feeder = key + Grid3.East; neighbors++; }
        if (visible.ContainsKey(key - Grid3.North)) { feeder = key - Grid3.North; neighbors++; }
        if (visible.ContainsKey(key + Grid3.North)) { feeder = key + Grid3.North; neighbors++; }
        if (neighbors != 1 || Surging(feeder) || !TryPrevious(feeder, out var prior))
            return;

        Grid3 delta = key - feeder;
        int source = visible[feeder];
        float age = seconds;
        if (fronts.TryGetValue(key, out var front))
        {
            if (!feeder.Equals(front.feeder)) return;
            age += front.age;
        }
        else
        {
            // Atmosphere.GetFlowDirection packs movement toward -X, +X,
            // +Z and -Z. A wave can replenish the feeder as it spills.
            Vector4 v = flows != null && index < flows.Length ? flows[index] : default;
            float along = delta.x != 0 ? (v.y - v.x) * Math.Sign(delta.x) : (v.z - v.w) * Math.Sign(delta.z);
            if (prior.height - native[source].m11 <= 0.002f && !(along > 0.01f))
                return;
        }
        const float travel = FlowTransit;
        if (age >= travel)
            return;

        ref Matrix4x4 m = ref draw[index];
        ref readonly Matrix4x4 other = ref draw[source];
        bool eastWest = delta.x != 0;
        int sign = Math.Sign(eastWest ? delta.x : delta.z);
        float gap = eastWest ? sign * (m.m03 - other.m03) - (m.m00 + other.m00) * 0.5f :
            sign * (m.m23 - other.m23) - (m.m22 + other.m22) * 0.5f;
        if (Mathf.Abs(gap) > Tolerance || visible.ContainsKey(feeder + Grid3.Up) ||
            !IsOpenPassage(world, key, feeder, requireDoor: false))
            return;

        // Anchor the wet edge to the feeder. Only clip inside the currently
        // wet box, with no extension past native walls or a dry tile.
        float cut = (1f - age / travel) * (eastWest ? m.m00 : m.m22);
        if (eastWest) { m.m00 -= cut; m.m03 -= sign * cut * 0.5f; }
        else { m.m22 -= cut; m.m23 -= sign * cut * 0.5f; }
        advancing.Add(key, (feeder, age));
    }

    private void EaseArrival(Matrix4x4[] native, Grid3 a, Grid3 b, int i, int j, float retention)
    {
        if (retention <= 0 || ReferenceEquals(visible, priorCells) || Surging(a) || Surging(b))
            return;
        bool hadA = TryPrevious(a, out var priorA);
        bool hadB = TryPrevious(b, out var priorB);
        if (hadA == hadB)
            return;

        // Only ease a newly wet doorway cell if the other side actually
        // drained. A camera pan over standing water must not look like a spill.
        var prior = hadA ? priorA : priorB;
        ref readonly Matrix4x4 donor = ref native[hadA ? i : j];
        float loss = prior.height - donor.m11;
        if (loss <= 0.001f || Mathf.Abs(prior.bottom - (donor.m13 - donor.m11 * 0.5f)) >= Tolerance ||
            visible.ContainsKey(a + Grid3.Up) || visible.ContainsKey(b + Grid3.Up))
            return;
        ref Matrix4x4 incoming = ref draw[hadA ? j : i];
        float delayed = Math.Min(loss, incoming.m11) * retention;
        incoming.m11 -= delayed;
        incoming.m13 -= delayed * 0.5f;
    }

    // LiquidSolver.BuildLiquidRenderBatches uses axis-aligned 2 m cells,
    // inset 10 cm on each occupied face even when a door has opened.
    private static bool IsCell(in Matrix4x4 m) =>
        m.m00 >= 1.79f && m.m00 <= 2f && m.m22 >= 1.79f && m.m22 <= 2f && m.m11 > 0f && m.m11 <= 2f &&
        m.m01 == 0 && m.m02 == 0 && m.m10 == 0 && m.m12 == 0 && m.m20 == 0 && m.m21 == 0 && m.m33 == 1f;

    private static bool HasInset(float offset, float width) => Mathf.Abs(1f - width * 0.5f + offset - Inset) < Tolerance;
    private static bool MatchesInset(float value) => Mathf.Abs(value) < Tolerance || Mathf.Abs(value - Inset) < Tolerance;
    private static bool MatchesAxis(float offset, float width) =>
        MatchesInset(1f - width * 0.5f + offset) && MatchesInset(1f - width * 0.5f - offset);

    private static bool IsOpenDoor(GridController world, Grid3 a, Grid3 b) => IsOpenPassage(world, a, b, true);

    private static bool IsOpenPassage(GridController world, Grid3 a, Grid3 b, bool requireDoor)
    {
        Grid3 face = a.Middle(b);
        var structures = world.GetFaceStructures(face);
        bool hasDoor = false;
        foreach (var structure in structures)
        {
            // A cable or fitting that passes air must not cancel the same
            // opening the simulation used to get water through the door.
            if (structure == null || structure.IsBeingDestroyed || !structure.CanAirPass) return false;
            if (structure is not Door door) continue;
            if (!door || !door.IsOpen || door.GridController != world) return false;
            hasDoor = true;
        }
        if (requireDoor && !hasDoor) return false;

        Cell left = world.GetCell(a);
        Cell right = world.GetCell(b);
        return (left == null || !Cell.IsInCrewModule(left, out _) && left.IsOpenAir(face, allowCrewModules: false)) &&
            (right == null || !Cell.IsInCrewModule(right, out _) && right.IsOpenAir(face, allowCrewModules: false)) &&
            world.IsVoxelFaceOpen(a, b, face, stackalloc Vector3[4]);
    }
}
