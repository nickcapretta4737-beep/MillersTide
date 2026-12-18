using System;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Pipes;
using UnityEngine;
using UnityEngine.Rendering;

namespace MillersTide;

// One client-side mesh. Flecks stay in world space after the swimmer, the
// crest or the camera's snapped water mesh has moved on.
internal sealed class TideBioluminescence
{
    internal const int Resolution = 48;
    private const int Capacity = 160;
    private const float Reach = 21f;
    private const float SampleInterval = 0.085f;
    private readonly System.Random random = new();
    private readonly Collider[] nearby = new Collider[64];
    private readonly Track[] swimmers = new Track[8];
    private readonly Mote[] motes = new Mote[Capacity];
    private readonly Vector3[] positions = new Vector3[4 * Capacity];
    private readonly Vector2[] uvs = new Vector2[4 * Capacity];
    private readonly Color32[] colors = new Color32[4 * Capacity];
    private readonly int[] indices = new int[6 * Capacity];
    private int count;
    private float lastSample = -1f;
    private float nextEquipment;

    private readonly record struct Track(long Id, Vector3 Center);
    private readonly record struct Mote(Vector3 Origin, Vector3 Drift, bool Floating, float Birth, float Lifetime,
        float Radius, float Alpha, float Angle);

    internal TideBioluminescence()
    {
        for (int i = 0; i < Capacity; i++)
        {
            int v = i * 4, t = i * 6;
            uvs[v] = Vector2.zero;
            uvs[v + 1] = Vector2.right;
            uvs[v + 2] = Vector2.up;
            uvs[v + 3] = Vector2.one;
            indices[t] = v;
            indices[t + 1] = indices[t + 4] = v + 2;
            indices[t + 2] = indices[t + 3] = v + 1;
            indices[t + 5] = v + 3;
        }
    }

    internal static float Night(Vector3 sun, float elevation) => sun.sqrMagnitude > 0.5f
        ? (1f - TideOceanPattern.Smooth(-0.36f, -0.04f, sun.y)) *
          (1f - TideOceanPattern.Smooth(10f, Reach, Mathf.Abs(elevation)))
        : 0f;

    internal void Clear()
    {
        if (lastSample < 0f)
            return;
        Array.Clear(swimmers, 0, swimmers.Length);
        Array.Clear(nearby, 0, nearby.Length);
        count = 0;
        lastSample = -1f;
        nextEquipment = 0f;
    }

    internal bool Draw(Mesh mesh, Transform camera, TideOceanNearMesh water, float sea, float night, float now)
    {
        GridController world = GridController.World;
        if (world?.RoomController == null || !(night > 0f))
        {
            Clear();
            return false;
        }
        if (now < lastSample || now - lastSample > 0.5f)
            Clear();
        Vector3 eye = camera.position;
        float elapsed = now - lastSample;
        bool sample = elapsed >= SampleInterval;
        if (sample)
        {
            lastSample = now;
            SampleSwimmers(world, eye, water, sea, now, elapsed);
            if (TideSchedule.OceanFrame is { } frame && TideLunar.BloomNight(frame))
            {
                for (int i = 0; i < 10 && count < Capacity; i++)
                {
                    Vector3 point = new(eye.x + Range(-13f, 13f), sea, eye.z + Range(-13f, 13f));
                    float glow = TideLunar.Bloom(point.x, point.z, frame.WorldSeconds);
                    if (glow < 0.24f) continue;
                    float surface = sea + water.SurfaceHeightAt(point, out float depth);
                    if (depth < 0.22f) continue;
                    bool floating = i % 3 != 0;
                    point.y = floating ? surface : surface - Range(0.08f, Mathf.Min(2.4f, depth - 0.08f));
                    if (Open(world, point)) Spawn(point, floating, now, glow);
                }
            }
            if (now >= nextEquipment)
            {
                nextEquipment = now + 0.34f;
                SampleEquipment(world, eye, water, sea, now);
            }
            if (water.BreakersVisible)
            {
                for (int i = 0; i < 6; i++)
                    if (water.Breakers.TrySampleLip(random, out Vector3 crest))
                        Spawn(crest, true, now, 0.78f);
            }
        }

        Vector3 right = camera.right, up = camera.up;
        // Compress surface glints at grazing angles so their halos hug the
        // waterline. Immersed colonies stay round when seen from underwater.
        Vector3 surfaceRight = new(right.x, right.y * 0.18f, right.z);
        Vector3 surfaceUp = new(up.x, up.y * 0.18f, up.z);
        int visible = 0;
        for (int i = count - 1; i >= 0; i--)
        {
            Mote mote = motes[i];
            float age = (now - mote.Birth) / mote.Lifetime;
            Vector3 point = mote.Origin + mote.Drift * (age * (2f - age));
            float surface = sea + water.SurfaceHeightAt(point, out float depth);
            if (mote.Floating)
                point.y = surface - 0.01f;
            float distance = (eye - point).sqrMagnitude;
            if (age >= 1f || depth <= 0.08f || point.y < sea - depth + 0.025f || point.y > surface ||
                distance > Reach * Reach || (sample && !Open(world, point)))
            {
                motes[i] = motes[--count];
                continue;
            }
            float alpha = mote.Alpha * night * TideOceanPattern.Smooth(0f, 0.085f, age) *
                (1f - TideOceanPattern.Smooth(0.12f, 1f, age)) * TideOceanPattern.Smooth(0.04f, 0.36f, distance) *
                (1f - TideOceanPattern.Smooth(100f, Reach * Reach, distance));
            if (alpha < 0.008f)
                continue;
            // The water writes depth. Put a surface flash on the visible side
            // of the sheet, leaving deeper flashes occluded from above.
            if (mote.Floating && eye.y > surface)
                point.y += 0.028f;
            float angle = mote.Angle + age * 0.55f;
            float radius = mote.Radius * (1f + 0.46f * age);
            float sin = Mathf.Sin(angle) * radius, cos = Mathf.Cos(angle) * radius;
            Vector3 across = mote.Floating ? surfaceRight : right;
            Vector3 vertical = mote.Floating ? surfaceUp : up;
            Vector3 x = across * cos + vertical * sin;
            Vector3 y = vertical * cos - across * sin;
            int v = visible++ * 4;
            positions[v] = point - x - y;
            positions[v + 1] = point + x - y;
            positions[v + 2] = point - x + y;
            positions[v + 3] = point + x + y;
            colors[v] = colors[v + 1] = colors[v + 2] = colors[v + 3] =
                new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * alpha));
        }
        if (visible == 0)
            return false;
        bool resize = mesh.vertexCount != 4 * visible;
        if (mesh.vertexCount > 4 * visible)
            mesh.SetTriangles(Array.Empty<int>(), 0, calculateBounds: false);
        mesh.SetVertices(positions, 0, 4 * visible, MeshUpdateFlags.DontRecalculateBounds);
        if (resize)
        {
            mesh.SetTriangles(indices, 0, 6 * visible, 0, calculateBounds: false);
            mesh.SetUVs(0, uvs, 0, 4 * visible);
        }
        mesh.SetColors(colors, 0, 4 * visible);
        mesh.bounds = new Bounds(eye, Vector3.one * (Reach * 2f + 2f));
        return true;
    }

    private void SampleSwimmers(GridController world, Vector3 eye, TideOceanNearMesh water, float sea, float now, float elapsed)
    {
        int index = 0;
        foreach (Human player in Human.AllHumans)
        {
            if (index == swimmers.Length || count == Capacity)
                break;
            if (!player || player.IsDead || player.IsBeingDestroyed || player.ParentSlot != null || !player.MasterCollider ||
                player.GridController != world || (!player.IsLocalPlayer && player.OrganBrain?.IsOnline == false))
                continue;
            Bounds body = player.MasterCollider.bounds;
            Vector3 center = body.center;
            if ((center - eye).sqrMagnitude > Reach * Reach || !float.IsFinite(center.sqrMagnitude))
                continue;
            Track previous = swimmers[index];
            swimmers[index++] = new Track(player.ReferenceId, center);
            if (previous.Id != player.ReferenceId || previous.Id == 0)
                continue;
            Vector3 travel = center - previous.Center;
            float speed = travel.magnitude / elapsed;
            float surface = sea + water.SurfaceHeightAt(center, out float depth);
            if (speed < 0.16f || speed > 12f || depth < 0.15f || body.min.y + 0.35f > surface ||
                !Open(world, center) || RoomController.IsRoomValid(world.RoomController.GetRoom(player.WorldGrid)))
                continue;

            float strength = Mathf.Lerp(0.30f, 1f, TideOceanPattern.Smooth(0.16f, 1.6f, speed));
            Vector3 heading = travel.normalized;
            Vector3 side = new Vector3(heading.z, 0f, -heading.x).normalized;
            if (side.sqrMagnitude < 0.5f)
                side = Vector3.right;
            for (int hand = -1; hand <= 1; hand += 2)
            {
                Vector3 point = center + side * (hand * Range(0.22f, 0.49f)) + heading * Range(-0.24f, 0.57f);
                bool floating = body.max.y >= surface && random.Next(3) != 0;
                point.y = floating ? surface : Mathf.Min(surface - 0.08f, center.y + Range(-0.42f, 0.40f));
                Spawn(point, floating, now, strength);
            }
        }
        Array.Clear(swimmers, index, swimmers.Length - index);
    }

    private void SampleEquipment(GridController world, Vector3 eye, TideOceanNearMesh water, float sea, float now)
    {
        // Only query the nearby water column, never the global device list.
        int hits = Physics.OverlapBoxNonAlloc(new Vector3(eye.x, sea - 2.5f, eye.z), new Vector3(15f, 3.3f, 15f),
            nearby, Quaternion.identity, Physics.DefaultRaycastLayers & ~(1 << (int)Layers.Terrain), QueryTriggerInteraction.Ignore);
        int start = random.Next(hits);
        int budget = 8;
        for (int i = 0; i < hits && budget > 0 && count < Capacity; i++)
        {
            Collider collider = nearby[(start + i) % hits];
            if (!collider || !Thing.TryFind(collider, out Thing owner) || !owner || owner.GridController != world ||
                owner.IsCursor || owner.IsBeingDestroyed || !IsEquipment(owner))
                continue;
            Bounds box = collider.bounds;
            Vector3 point = box.center;
            float surface = sea + water.SurfaceHeightAt(point, out float depth);
            if (depth < 0.10f || box.min.y > surface - 0.045f || box.max.y < sea - depth || !Open(world, point))
                continue;
            // Water washing around a housing lights an occasional patch on
            // its perimeter. A completely submerged unit stays at its depth.
            float angle = Range(0f, 2f * Mathf.PI);
            point.x += (box.extents.x + 0.07f) * Mathf.Cos(angle);
            point.z += (box.extents.z + 0.07f) * Mathf.Sin(angle);
            point.y = Mathf.Min(box.max.y + 0.035f, surface - 0.01f);
            Spawn(point, box.max.y >= surface, now, Range(0.36f, 0.67f));
            budget--;
        }
        Array.Clear(nearby, 0, hits);
    }

    private static bool IsEquipment(Thing owner) => owner switch
    {
        Structure structure => structure.IsStructureCompleted && (owner is Device || owner is FloorDrain),
        DynamicThing loose => loose.ParentSlot == null && loose is not Entity,
        _ => false
    };

    private static bool Open(GridController world, Vector3 point)
    {
        var grid = new WorldGrid(point);
        return !RoomController.IsRoomValid(world.RoomController.GetRoom(grid)) && !Cell.IsInCrewModule(grid, out _);
    }

    private void Spawn(Vector3 origin, bool floating, float now, float intensity)
    {
        if (count == Capacity)
            return;
        Vector3 drift = new(Range(-0.16f, 0.16f), Range(-0.06f, 0.09f), Range(-0.16f, 0.16f));
        motes[count++] = new Mote(origin, drift, floating, now, Range(0.54f, 1.24f), Range(0.085f, 0.21f),
            intensity * Range(0.66f, 0.95f), Range(0f, Mathf.PI * 2f));
    }

    private float Range(float min, float max) => Mathf.Lerp(min, max, (float)random.NextDouble());

    internal static Color32[] CreatePixels()
    {
        var pixels = new Color32[Resolution * Resolution];
        for (int i = 0; i < pixels.Length; i++)
        {
            float x = (i % Resolution + 0.5f) * (2f / Resolution) - 1f;
            float y = (i / Resolution + 0.5f) * (2f / Resolution) - 1f;
            float r2 = x * x + y * y;
            float sparks = Pinpoint(x, y) + 0.58f * Pinpoint(x - 0.34f, y + 0.14f) +
                0.34f * Pinpoint(x + 0.27f, y - 0.43f) + 0.43f * Pinpoint(x + 0.47f, y - 0.11f);
            float glow = 0.34f * Mathf.Exp(-6f * r2) + 0.90f * sparks;
            pixels[i] = new Color32((byte)(10f + 117f * sparks), (byte)(143f + 111f * sparks), 255,
                (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(glow)));
        }
        return pixels;
    }

    private static float Pinpoint(float x, float y) => Mathf.Exp(-138f * (x * x + y * y));
}
