using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using UnityEngine;

namespace MillersTide;

internal sealed partial class TideLiquidSurface
{
    // Cue delivery and native liquid updates are separate streams. Start all
    // branches of a mixing pass on its first rendered wet cell. Never create
    // a liquid instance, or replay the front on water already in view.
    private const double NativeWait = 1d;
    private const float Transit = (float)TideFlowTiming.SurgeCellSeconds;
    private const float FlowTransit = TideFlowTiming.FlowCellSeconds;
    private const float Trail = .48f;
    private const int MaxSurges = 2048;
    private sealed class SurgeClock
    {
        internal double Queued, Started = double.NaN, RebasedAt = double.NaN;
        internal float Crossing = Transit;
    }

    private struct Surge
    {
        internal SurgeClock Clock;
        internal TideSurgeCell Cell;
        internal double Arrival;
        internal float Age, PriorHeight;
        internal bool Seen;
    }

    private readonly Dictionary<Grid3, Surge> surges = new();
    private readonly List<Grid3> surgeKeys = new();
    private GridController surgeWorld;
    internal bool HasSurges => surges.Count != 0;

    private bool Surging(Grid3 key) => HasSurges && surges.TryGetValue(key, out var s) && s.Seen;

    private void ResetSurges()
    {
        surges.Clear();
        surgeKeys.Clear();
        surgeWorld = null;
    }

    internal void AcceptSurges(GridController world, TideSurgeCell[] cells, double now)
    {
        if (!ReferenceEquals(world, surgeWorld)) ResetSurges();
        if (world == null || cells == null || cells.Length == 0) return;
        surgeWorld = world;
        // No native draw call is made while the area is dry.
        for (int i = surgeKeys.Count - 1; i >= 0; --i)
            if (Expired(surges[surgeKeys[i]], now)) RemoveSurge(i);

        SurgeClock clock = null;
        foreach (var cell in cells)
        {
            if (surges.Count == MaxSurges) break;
            var d = cell.Direction;
            if (!(cell.Delay >= 0 && cell.Delay <= 1f) ||
                !(d.x == 0 && d.y == 0 && d.z is 20 or -20 ||
                  d.x == 0 && d.z == 0 && d.y is 20 or -20 ||
                  d.y == 0 && d.z == 0 && d.x is 20 or -20)) continue;
            clock ??= new SurgeClock { Queued = now };
            if (surges.TryAdd(cell.Grid, new Surge { Clock = clock, Cell = cell }))
                surgeKeys.Add(cell.Grid);
        }
    }

    private static bool Expired(in Surge s, double now) =>
        now < s.Clock.Queued || (!s.Seen
            ? now - s.Clock.Queued > NativeWait
            : now - s.Arrival >= s.Clock.Crossing + Trail);

    private void RemoveSurge(int i)
    {
        surges.Remove(surgeKeys[i]);
        int last = surgeKeys.Count - 1;
        surgeKeys[i] = surgeKeys[last];
        surgeKeys.RemoveAt(last);
    }

    private void BeginSurges(GridController world, Matrix4x4[] native, double now, bool continuous, float seconds)
    {
        if (!ReferenceEquals(world, surgeWorld))
        {
            ResetSurges();
            return;
        }
        // Never consume a whole two-metre crossing on the first frame of a
        // slow atmosphere tick. One frame of the leading face must survive.
        for (int i = surgeKeys.Count - 1; i >= 0; --i)
        {
            Grid3 key = surgeKeys[i];
            Surge s = surges[key];
            if (Expired(s, now))
            {
                RemoveSurge(i);
                continue;
            }
            if (!visible.TryGetValue(key, out int index))
            {
                if (s.Seen) RemoveSurge(i);
                continue;
            }
            if (!s.Seen)
            {
                // The wave can now cover a cell in less than one video
                // frame. Show its leading edge, then use elapsed time.
                double first = now - Math.Clamp(seconds, 0f, .4f * s.Clock.Crossing);
                ref readonly var incoming = ref native[index];
                if (continuous && previous.TryGetValue(key, out var before) &&
                    Mathf.Abs(incoming.m13 - incoming.m11 * .5f - before.bottom) < Tolerance)
                {
                    // Wait for the incoming rise if only a small puddle is
                    // visible. If the water got here first, animate foam only.
                    if (incoming.m11 <= before.height + Tolerance && incoming.m11 < .45f) continue;
                    s.PriorHeight = before.height;
                }
                // A level that is already standing when its cue arrives can
                // show foam, but cannot start the clock for dry rooms. The
                // native renderer can publish their matrices a full tick later.
                if (s.PriorHeight >= incoming.m11 - Tolerance)
                    s.Arrival = first;
                else
                {
                    if (double.IsNaN(s.Clock.Started)) s.Clock.Started = first;
                    else if (s.Clock.RebasedAt == now || first - s.Clock.Started >= s.Cell.Delay + s.Clock.Crossing)
                    {
                        s.Clock.RebasedAt = now;
                        s.Clock.Started = Math.Max(s.Clock.Started, first - s.Cell.Delay);
                    }
                    s.Arrival = double.NaN;
                }
                s.Seen = true;
                surges[key] = s;
            }
        }
        // A delayed native batch may span several ranks. Rebase all newly
        // visible ranks together, even when the far side was listed first.
        // Cells already drawn keep their own arrival and never rewind.
        for (int i = surgeKeys.Count - 1; i >= 0; --i)
        {
            Grid3 key = surgeKeys[i];
            Surge s = surges[key];
            if (!s.Seen) continue;
            if (double.IsNaN(s.Arrival)) s.Arrival = s.Clock.Started + s.Cell.Delay;
            s.Age = (float)(now - s.Arrival);
            // Probe only the moving edge. A delayed cell hasn't crossed
            // yet, and the settling foam stays on water already inside.
            if (s.Age >= 0f && s.Age < s.Clock.Crossing &&
                !IsOpenPassage(world, key, key - s.Cell.Direction, requireDoor: false))
            {
                RemoveSurge(i);
                continue;
            }
            surges[key] = s;
        }
    }

    private void ClipSurges()
    {
        foreach (var key in surgeKeys)
        {
            var s = surges[key];
            if (!s.Seen || s.Age >= s.Clock.Crossing) continue;
            ref var m = ref draw[visible[key]];
            float amount = Math.Clamp(s.Age / s.Clock.Crossing, 0f, 1f);
            Grid3 d = s.Cell.Direction;
            if (s.PriorHeight > 0f)
            {
                // A pre-existing puddle spans the floor. Raise it without
                // shrinking its footprint, even with out-of-order packets.
                float rise = Math.Max(0f, m.m11 - s.PriorHeight) * (1f - amount);
                m.m11 -= rise;
                m.m13 -= rise * .5f;
            }
            else if (amount <= 0f)
            {
                // Keep native batch ordering and a nonsingular matrix, with no
                // visible wall of water in cells the front has yet to reach.
                m.m00 = m.m11 = m.m22 = .0001f;
            }
            else if (d.x != 0) Trim(ref m.m00, ref m.m03, d.x, amount);
            else if (d.z != 0) Trim(ref m.m22, ref m.m23, d.z, amount);
            else Trim(ref m.m11, ref m.m13, d.y, amount);
        }
    }

    private static void Trim(ref float width, ref float center, int direction, float amount)
    {
        float cut = width * (1f - amount);
        width -= cut;
        center -= Math.Sign(direction) * cut * .5f;
    }

    // A replicated fill can reach a whole corridor before the visible crest.
    // Only shorten the sampled liquid column where this draw actually clips
    // it. Include upper layers so the fog deepens as water rises overhead.
    internal float LimitSurgeDepth(GridController world, int frame, Vector3 eye, float depth, double now)
    {
        if (!ReferenceEquals(world, surgeWorld) || !HasSurges || depth <= 0f)
            return depth;

        Grid3 key = new WorldGrid(eye).Value;
        // A mix can submerge the camera before the first wet batch is drawn.
        // Respect any water that was already at the eye, and only wait on a
        // cue for this exact cell. A missing native batch must time out.
        if (surges.TryGetValue(key, out var queued) && !queued.Seen && !Expired(queued, now))
            return ReferenceEquals(world, lastWorld) && previous.TryGetValue(key, out var old)
                ? Math.Clamp(old.bottom + old.height - eye.y, 0f, depth) : 0f;
        if (frame != lastFrame || !ReferenceEquals(world, lastWorld)) return depth;
        float floor = key.ToVector3().y - 1f;
        for (; floor < eye.y + depth && visible.TryGetValue(key, out int index); key += Grid3.Up, floor += 2f)
        {
            if (!surges.TryGetValue(key, out var s) || !s.Seen || s.Age >= s.Clock.Crossing) continue;
            ref readonly var m = ref draw[index];
            if (s.PriorHeight <= 0f && (s.Age <= 0f ||
                Mathf.Abs(eye.x - m.m03) > m.m00 * .5f || Mathf.Abs(eye.z - m.m23) > m.m22 * .5f ||
                s.Cell.Direction.y < 0 && Math.Max(eye.y, floor) < m.m13 - m.m11 * .5f))
                return Math.Max(0f, floor - eye.y);
            if (m.m11 < previous[key].height)
                return Math.Clamp(m.m13 + m.m11 * .5f - eye.y, 0f, depth);
        }
        return depth;
    }

    internal readonly struct Breaker
    {
        internal readonly Matrix4x4 Draw;
        internal readonly Grid3 Direction;
        internal readonly float Travel, Opacity;
        internal readonly bool Top, Leading;
        internal Breaker(in Matrix4x4 draw, Grid3 direction, float travel, float opacity, bool top, bool leading)
        {
            Draw = draw;
            Direction = direction;
            Travel = travel;
            Opacity = opacity;
            Top = top;
            Leading = leading;
        }
    }

    internal int CollectBreakers(Vector3 eye, Span<Breaker> result)
    {
        int count = 0;
        // Leading faces take priority over fading wakes in large hangars.
        // There may be hundreds of wet tiles behind the actual moving edge.
        for (int pass = 0; pass < 2; pass++)
        foreach (var key in surgeKeys)
        {
            if (count == result.Length) return count;
            var s = surges[key];
            if (!s.Seen || s.Age <= 0f) continue;
            bool leading = s.Age < s.Clock.Crossing && s.PriorHeight <= 0f;
            if (leading != (pass == 0)) continue;
            ref readonly var m = ref draw[visible[key]];
            float x = m.m03 - eye.x, y = m.m13 - eye.y, z = m.m23 - eye.z;
            if (x * x + y * y + z * z > 42f * 42f) continue;
            Grid3 above = key + Grid3.Up;
            bool top = !visible.ContainsKey(above) ||
                (surges.TryGetValue(above, out var next) && next.Seen && next.Age < 0f && next.PriorHeight <= 0f);
            if (!leading && !top) continue;
            float alpha = Math.Clamp(1f - (s.Age - s.Clock.Crossing) / Trail, 0f, 1f);
            result[count++] = new Breaker(m, s.Cell.Direction, s.Age * 2f / s.Clock.Crossing,
                alpha * alpha, top, leading);
        }
        return count;
    }
}
