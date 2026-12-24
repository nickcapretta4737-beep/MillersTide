using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using Objects;
using Objects.Structures;
using TerrainSystem;
using UnityEngine;
using UnityEngine.Rendering;

namespace MillersTide;

internal sealed class TideLunarImpacts : IDisposable
{
    internal const int Count = 32;
    internal const double Spacing = 2.8d;
    internal const double WarningSeconds = 30d;
    private const double Flight = 2.1d;
    private const double Intercept = 0.4d;
    private const double Afterglow = 0.65d;
    internal const double Duration = (Count - 1) * Spacing + Afterglow;
    private const int BuiltSectors = 4;
    private const int SectorStride = Count / BuiltSectors;
    private const int TileWidth = 6; // One disjoint square of 3 x 3 world cells.
    private readonly Vector3[] centers = new Vector3[Count];
    private int saveSeed, next, armed = -1, warningSecond;
    private string warningText;
    private long current = -1;
    private bool blocked, warned;
    private Vector3 emitter, landing;
    private Trails trails;
    internal string Notice { get; private set; }
    internal Action<long, int, Vector3> OnLanding { get; set; }

    private static uint Mix(int seed, long value)
    {
        unchecked
        {
            uint x = (uint)seed ^ (uint)value * 0x9e3779b9u ^ (uint)(value >> 32) * 0x85ebca6bu;
            x = (x ^ (x >> 16)) * 0x7feb352du;
            x = (x ^ (x >> 15)) * 0x846ca68bu;
            return x ^ (x >> 16);
        }
    }

    // Fixed eight-day slots with +/- one day of independent jitter. The first
    // offset varies per world. This needs no accumulated timer or random state.
    internal static long Day(int seed, long number) =>
        8L * number + (long)(Mix(seed, 0) % 3) + Mix(seed, number) % 3 - 2L;

    // The forecast and the impact simulation must agree even before the first
    // local visit. A station can be read remotely with no camera on the Moon.
    internal static double Age(double elapsed, double dayLength, int seed, out long number)
    {
        number = (long)((elapsed / dayLength + 3d) / 8d);
        return number < 1 ? double.NegativeInfinity : elapsed - Day(seed, number) * dayLength;
    }

    internal void Tick(double elapsed, double dayLength)
    {
        Notice = null;
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId || GridController.World == null ||
            !double.IsFinite(elapsed) || elapsed < 0d || !double.IsFinite(dayLength) || dayLength < 30d)
            return;
        int seed = WorldManager.Seed;
        double age = Age(elapsed, dayLength, seed, out long number);
        if (age < -WarningSeconds || age > Duration + 1d) return;
        bool host = GameManager.RunSimulation && !NetworkManager.IsClient;
        Camera camera = Application.isBatchMode || GameManager.IsBatchMode ? null : CameraController.CurrentCamera;
        bool local = camera && !camera.orthographic && TideLunarSite.Contains(camera.transform.position);
        if (!host && !local) return;

        try
        {
            if (current != number || saveSeed != seed)
            {
                Plan(unchecked((int)Mix(seed ^ 0x29afb47, number)));
                saveSeed = seed;
                current = number;
                // Joining or loading into a shower must never replay completed hits.
                next = age < 0d ? 0 : (int)(age / Spacing) + 1;
                armed = -1;
            }
            while (next < Count && age >= next * Spacing)
            {
                int index = next++;
                Arm(index);
                if (host && !blocked)
                {
                    // Sample the original contact before breaking any roof.
                    OnLanding?.Invoke(number, index, centers[index]);
                    Impact(centers[index]);
                }
            }
            if (next < Count && age >= next * Spacing - Intercept)
                Arm(next);
            if (!local || age > Duration) return;

            if (age < 0d)
            {
                int seconds = (int)Math.Ceiling(-age);
                if (warningSecond != seconds)
                {
                    warningSecond = seconds;
                    warningText = $"Lunar asteroid shower in {seconds} s  •  Power your defense lasers";
                }
                Notice = warningText;
            }
            else Notice = "LUNAR ASTEROID SHOWER  •  Keep defense lasers powered";
            int visible = (int)Math.Floor((age + Flight) / Spacing);
            if (visible < 0 || visible >= Count) return;
            double relative = age - visible * Spacing;
            if (relative > Afterglow) return;
            bool resolved = armed == visible;
            (trails ??= new Trails()).Draw(camera, resolved ? landing : centers[visible],
                (float)relative, resolved && blocked, emitter, visible);
        }
        catch (Exception error)
        {
            if (!warned) Debug.LogWarning($"Miller's Tide could not update the lunar shower. {error}");
            warned = true;
        }
    }

    // Use odd-metre cell centers. Jitter the tile alignment each shower so
    // buildings at the edge of a previous strike are not always on that edge.
    internal void Plan(int seed)
    {
        var random = new System.Random(seed);
        Vector3 origin = TideLunarSite.Center;
        int x0 = 2 * ((int)Math.Floor(origin.x / 2) + random.Next(-1, 2)) + 1;
        int z0 = 2 * ((int)Math.Floor(origin.z / 2) + random.Next(-1, 2)) + 1;
        int limit = (int)((TideLunarSite.Radius - 8f) / TileWidth);
        var reserved = new HashSet<(int x, int z)>();
        for (int i = 0; i < Count; i++)
        {
            // Keep a nearby prospect, but sample 113 tiles instead of the same
            // five at the landing pad. The other shelf and plateau slots stay.
            int range = i == 0 ? 6 : i % 5 == 0 ? 10 : (int)(TideLunarSite.Radius * 0.855f / TileWidth);
            int x, z;
            do
            {
                x = random.Next(-range, range + 1);
                z = random.Next(-range, range + 1);
            } while (x * x + z * z > range * range || !reserved.Add((x, z)));
            centers[i] = Ground(x, z);
        }

        // A small roof would almost never be in a purely uniform draw. Give
        // four slots a preference for built areas. One patch can only compete
        // in a single slot, even if the grid changes or the server restarts.
        var ranks = new ulong[BuiltSectors];
        foreach (Structure structure in GridController.AllStructuresPool.Active())
        {
            if (structure is not Frame frame || !frame || frame.IsCursor || frame.IsBeingDestroyed ||
                frame.IsBroken || frame.GridController != GridController.World) continue;
            Vector3 p = frame.CenterPosition;
            if (!TideLunarSite.Contains(p)) continue;
            int x = (int)Math.Floor((p.x - x0 + 3f) / TileWidth);
            int z = (int)Math.Floor((p.z - z0 + 3f) / TileWidth);
            if (x * x + z * z > limit * limit || reserved.Contains((x, z))) continue;
            // Group nearby tiles in 96 m districts. Offset by half a district
            // so a small base on the landing shelf is served by one slot.
            int district = ((x + 8) >> 4) * 64 + ((z + 8) >> 4);
            int group = (int)(Mix(seed, district) % BuiltSectors);
            uint key = ((uint)(x + 256) << 16) | (uint)(z + 256);
            ulong rank = ((ulong)Mix(seed, key) << 32) | key;
            if (rank <= ranks[group]) continue;
            ranks[group] = rank;
            centers[group * SectorStride + SectorStride / 2] = Ground(x, z);
        }

        Vector3 Ground(int x, int z)
        {
            float east = x0 + x * TileWidth;
            float north = z0 + z * TileWidth;
            return new Vector3(east, TideLunarSite.SurfaceY(east, north), north);
        }
    }

    internal Vector3 Center(int index) => centers[index];

    private void Arm(int index)
    {
        if (armed == index) return;
        Vector3 center = centers[index];
        blocked = TryIntercept(center, out emitter);
        landing = center;
        if (Physics.Raycast(Sky(center), -Vector3.up, out var hit, Sky(center).y - center.y + 30f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            landing = hit.point;
        armed = index;
    }

    private static Vector3 Sky(Vector3 point) =>
        new(point.x, TideLunarSite.Center.y + 320f, point.z);

    private static bool TryRock(Vector3 point, out float height)
    {
        height = 0f;
        if (!VoxelTerrain.Instance.OctreeRaycast(Sky(point), -Vector3.up, out Vector3? rock) || !rock.HasValue)
            return false;
        // The octree ray stops at density > 230. The visible surface crosses
        // 128, often one or two samples higher, even on the flat landing shelf.
        var hit = rock.Value;
        int y = (int)hit.y;
        height = hit.y + VoxelConstants.TerrainMeshOffset.y;
        float below = VoxelTerrain.GetDensityWorldSpace(new Vector3Int((int)hit.x, y, (int)hit.z));
        for (int step = 0; step < 8 && below >= 0.5f; step++, y++)
        {
            float above = VoxelTerrain.GetDensityWorldSpace(new Vector3Int((int)hit.x, y + 1, (int)hit.z));
            if (above < 0.5f)
            {
                height = y + VoxelConstants.TerrainMeshOffset.y + (below - 0.5f) / (below - above);
                break;
            }
            below = above;
        }
        return TideLunarSite.Contains(new Vector3(point.x, height, point.z));
    }

    // Small-grid machines and wall faces can miss a center ray. Project local
    // bounds onto the world axes even when the host has culled their colliders.
    private static bool Footprint(Structure part, Vector3 center, float radius, out Vector3 p, out Vector3 half)
    {
        p = half = default;
        if (!part || part.IsCursor || part.IsBeingDestroyed || part.GridController != GridController.World ||
            part.ReferenceId <= 0 || part.IgnoreSave || part is StructureSpawnPoint or TutorialSpawnPoint) return false;
        p = part.CenterPosition;
        if (!TideLunarSite.Contains(p)) return false;
        Vector3 size = part.Bounds.extents;
        float dx = Mathf.Abs(p.x - center.x), dz = Mathf.Abs(p.z - center.z);
        float reach = size.x + size.y + size.z + radius;
        if (dx > reach || dz > reach) return false;
        var rotation = part.Rotation;
        Vector3 a = rotation * new Vector3(size.x, 0f, 0f);
        Vector3 b = rotation * new Vector3(0f, size.y, 0f);
        Vector3 c = rotation * new Vector3(0f, 0f, size.z);
        static float Extent(float x, float y, float z) =>
            Mathf.Max(0.01f, Mathf.Abs(x) + Mathf.Abs(y) + Mathf.Abs(z));
        half = new Vector3(Extent(a.x, b.x, c.x), Extent(a.y, b.y, c.y), Extent(a.z, b.z, c.z));
        return dx < radius + half.x - 0.001f && dz < radius + half.z - 0.001f;
    }

    internal static bool TryIntercept(Vector3 center, out Vector3 emitter)
    {
        emitter = default;
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId || !TideLunarSite.Contains(center) ||
            GridController.World == null || !VoxelTerrain.Instance || VoxelTerrain.Octree == null) return false;

        // Check each threatened structure at its own elevation and range. The
        // asteroid center can fall on either side of a laser's coverage edge.
        var exposed = new Structure[9];
        Span<float> tops = stackalloc float[9];
        foreach (Structure part in GridController.AllStructuresPool.Active())
        {
            if (!Footprint(part, center, 3f, out Vector3 p, out Vector3 half)) continue;
            float top = p.y + half.y;
            for (int i = 0; i < 9; i++)
            {
                float x = center.x + (i % 3 - 1) * 2f, z = center.z + (i / 3 - 1) * 2f;
                if (Mathf.Abs(p.x - x) >= 0.999f + half.x || Mathf.Abs(p.z - z) >= 0.999f + half.z) continue;
                if (exposed[i] && (tops[i] > top || tops[i] == top && exposed[i].ReferenceId < part.ReferenceId))
                    continue;
                exposed[i] = part;
                tops[i] = top;
            }
        }
        Span<Vector3> targets = stackalloc Vector3[9];
        int count = 0;
        for (int i = 0; i < 9; i++)
        {
            Structure part = exposed[i];
            if (!part || part.IsBroken || part.CurrentBuildStateIndex < 0 || TideFirstLanding.IsUnfinishedStarter(part) ||
                part is Geyser or Assets.Scripts.Objects.Electrical.CableRuptured) continue;
            Vector3 point = center + new Vector3((i % 3 - 1) * 2f, 0f, (i / 3 - 1) * 2f);
            float ground = TryRock(point, out float height) ? height : TideLunarSite.SurfaceY(point.x, point.z);
            if (tops[i] > ground) targets[count++] = part.CenterPosition;
        }
        return TideLunarDefense.TryProtect(targets.Slice(0, count), out emitter);
    }

    // The four outer ore samples are 1 m from the required center. Resolve
    // all five saved ground heights and check them in one structure sweep.
    internal static int OpenSurfaces(Span<Vector3> samples)
    {
        if (samples.IsEmpty || WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            GridController.World == null || !VoxelTerrain.Instance || VoxelTerrain.Octree == null) return 0;
        int mask = 0;
        for (int i = 0; i < samples.Length; ++i)
        {
            Vector3 point = samples[i];
            if (TideLunarSite.Contains(point) && TryRock(point, out float height))
            {
                Vector3 sky = Sky(point);
                if (!Physics.Raycast(sky, -Vector3.up, out var hit, sky.y - height + 1f,
                        Physics.DefaultRaycastLayers & ~(1 << (int)Layers.Terrain), QueryTriggerInteraction.Ignore) ||
                    (hit.point.y <= height + 0.5f && !Thing.TryFind(hit.collider, out Thing _)))
                {
                    samples[i].y = height;
                    mask |= 1 << i;
                }
            }
            if (i == 0 && mask == 0) return 0;
        }
        foreach (Structure part in GridController.AllStructuresPool.Active())
        {
            if (!Footprint(part, samples[0], 3f, out Vector3 p, out Vector3 half)) continue;
            for (int i = 0; i < samples.Length; ++i)
            {
                if ((mask & (1 << i)) == 0 || p.y + half.y <= samples[i].y ||
                    Mathf.Abs(p.x - samples[i].x) >= 1f + half.x - 0.001f ||
                    Mathf.Abs(p.z - samples[i].z) >= 1f + half.z - 0.001f) continue;
                if (i == 0) return 0;
                mask &= ~(1 << i);
            }
        }
        return mask;
    }

    internal static float Loss(string name)
    {
        if (name == "StructureFrameIron" || name?.StartsWith("StructureAAFIron", StringComparison.Ordinal) == true)
            return 0.20f;
        if (name is "StructureFrame" or "StructureFrameCorner" or "StructureFrameSide" or "StructureFrameCornerCut" ||
            name?.StartsWith("StructureAAFSteel", StringComparison.Ordinal) == true)
            return 0.05f;
        return 0f;
    }

    internal static void Impact(Vector3 center)
    {
        if (!GameManager.RunSimulation || NetworkManager.IsClient || WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            !TideLunarSite.Contains(center) || GridController.World == null || !VoxelTerrain.Instance ||
            VoxelTerrain.Octree == null) return;
        for (int dz = -2; dz <= 2; dz += 2)
        for (int dx = -2; dx <= 2; dx += 2)
        {
            var top = Roof(new Vector3(center.x + dx, center.y, center.z + dz));
            if (!top || top.IsBroken || top.Indestructable || top.CurrentBuildStateIndex < 0 ||
                top.DamageState is not { Indestructable: false, Defend: false, MaxDamage: > 0f } damage ||
                !float.IsFinite(damage.MaxDamage) || !(damage.Total < damage.MaxDamage)) continue;
            float amount = Mathf.Min(damage.MaxDamage * Loss(top.PrefabName), damage.MaxDamage - damage.Total);
            if (amount > 0f) damage.Damage(ChangeDamageType.Increment, amount, DamageUpdateType.Brute);
        }
    }

    // The first occupied cell or roof face stops the column regardless of
    // material. A dedicated server may have no active colliders in this area.
    private static Frame Roof(Vector3 point)
    {
        GridController world = GridController.World;
        Vector3 sky = Sky(point);
        float ground = TryRock(point, out float height) ? height : TideLunarSite.SurfaceY(point.x, point.z);
        bool contact = Physics.Raycast(sky, -Vector3.up, out var hit, sky.y - ground + 2f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (Grid3 cell = new WorldGrid(sky).Value; cell.ToVector3().y + 1f > ground; cell -= Grid3.Up)
        {
            if (world.GetFaceStructure(cell, Vector3.up)) return null;
            Structure support = world.Get<Structure>(new WorldGrid(cell));
            if (support)
            {
                if (support is not Frame frame || frame.IsCursor || frame.IsBeingDestroyed ||
                    frame.GridController != world || !TideLunarSite.Contains(frame.CenterPosition)) return null;
                Grid3 anchor = new WorldGrid(frame.CenterPosition).Value;
                if (anchor.x != cell.x || anchor.z != cell.z) return null;
                if (contact && Thing.TryFind(hit.collider, out Thing owner) && owner == frame)
                    return hit.point.y > ground ? frame : null;
                // A live collider with a hole is a miss. Never penetrate to
                // another layer or treat an overhead object as empty space.
                if (contact && hit.point.y >= cell.ToVector3().y - 0.99f) return null;
                if (frame.CurrentBuildState?.Colliders != null)
                    foreach (var c in frame.CurrentBuildState.Colliders)
                        if (c && c.enabled && !c.isTrigger && c.gameObject.activeInHierarchy) return null;
                return frame;
            }
            if (world.GetFaceStructure(cell, -Vector3.up)) return null;
        }
        return null;
    }

    public void Dispose()
    {
        trails?.Dispose();
        trails = null;
        Notice = null;
        current = -1;
    }

    // One depth-tested mesh for the entire shower. The shots never overlap in
    // time, and a dedicated server never creates a mesh or loads the shader.
    private sealed class Trails : IDisposable
    {
        private const int Vertices = 3 * 72;
        private readonly Vector3[] points = new Vector3[Vertices];
        private readonly Color32[] colors = new Color32[Vertices];
        private readonly Material material;
        private readonly Mesh mesh;
        private int count;

        internal Trails()
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (!shader || !shader.isSupported) return;
            material = new Material(shader)
            {
                name = "Miller's Tide lunar fragments", hideFlags = HideFlags.HideAndDontSave,
                renderQueue = (int)RenderQueue.Transparent - 4
            };
            mesh = new Mesh { name = "Miller's Tide lunar shower", hideFlags = HideFlags.HideAndDontSave };
            mesh.MarkDynamic();
            var indices = new int[Vertices];
            for (int i = 0; i < indices.Length; i++) indices[i] = i;
            mesh.vertices = points;
            mesh.uv = new Vector2[Vertices];
            mesh.triangles = indices;
        }

        internal void Draw(Camera camera, Vector3 at, float time, bool intercepted, Vector3 lens, int index)
        {
            if (!mesh) return;
            count = 0;
            Vector3 eye = camera.transform.position - at;
            float burst = time + (intercepted ? (float)Intercept : 0f);
            Vector3 path = new((index % 5 - 2) * 0.04f, 1f, (index % 7 - 3) * 0.025f);
            Vector3 rock = path * (95f * Mathf.Max(-time, intercepted ? (float)Intercept : 0f));
            Vector3 normal = (eye - rock).normalized;
            Vector3 right = Vector3.Cross(normal, path).normalized;
            if (right.sqrMagnitude < 0.1f) right = Vector3.right;
            Vector3 up = Vector3.Cross(right, normal).normalized;
            var hot = intercepted ? new Color(0.18f, 0.86f, 1f) : new Color(1f, 0.39f, 0.09f);
            if (burst < 0f)
            {
                Streak(rock, rock + path * 47f, right * 1.7f, hot, 0f);
                Streak(rock, rock + path * 28f, right * 0.64f, Color.white, 0f);
                Fan(3.3f, hot, default);
                // Broken, charcoal crust with a bright leading rim.
                Fan(1.24f, Color.white, hot);
                Fan(0.94f, new Color(0.48f, 0.23f, 0.14f), new Color(0.14f, 0.07f, 0.06f));
            }
            else
            {
                float fade = Mathf.Clamp01(1f - burst / (float)Afterglow);
                if (fade <= 0f) return;
                hot.a = fade;
                if (intercepted && burst < 0.19f)
                {
                    Vector3 origin = lens - at;
                    Vector3 across = Vector3.Cross(rock - origin, normal).normalized;
                    Streak(origin, rock, across * 0.34f, hot, 0.9f);
                    Streak(origin, rock, across * 0.09f, Color.white, 1f);
                }
                Fan(3f + burst * 14f, hot, default);
                Fan(1.9f * fade, new Color(1f, 1f, 0.9f, fade), hot);
                for (int i = 0; i < 13; i++)
                {
                    float a = 2.4f * i + index;
                    Vector3 ray = right * MathF.Cos(a) + up * MathF.Sin(a);
                    if (!intercepted) ray.y = Mathf.Abs(ray.y);
                    Vector3 tip = rock + ray * ((8 + i % 6) * burst);
                    Streak(tip, tip - ray * fade, Vector3.Cross(ray, normal) * (0.14f * fade), hot, 0f);
                }
            }
            Array.Clear(points, count, points.Length - count);
            mesh.vertices = points;
            mesh.SetColors(colors, 0, points.Length, MeshUpdateFlags.DontRecalculateBounds);
            mesh.RecalculateBounds();
            Graphics.DrawMesh(mesh, Matrix4x4.Translate(at), material, 0, camera, 0, null,
                ShadowCastingMode.Off, false, null, LightProbeUsage.Off);

            void Fan(float radius, Color core, Color edge)
            {
                Vector3 prev = rock + right * radius;
                for (int i = 1; i <= 12; i++)
                {
                    float angle = i * (MathF.PI / 6f);
                    float size = radius * (1f - 0.06f * ((7 * i + index) % 3));
                    Vector3 end = i == 12 ? rock + right * radius :
                        rock + (right * MathF.Cos(angle) + up * MathF.Sin(angle)) * size;
                    Vertex(rock, core);
                    Vertex(prev, edge);
                    Vertex(end, edge);
                    prev = end;
                }
            }
        }

        private void Streak(Vector3 a, Vector3 b, Vector3 half, Color start, float alpha)
        {
            var end = new Color(start.r, start.g, start.b, alpha);
            var tail = half * (alpha > 0f ? 1f : 0.12f);
            Vertex(a - half, start); Vertex(b + tail, end); Vertex(a + half, start);
            Vertex(a - half, start); Vertex(b - tail, end); Vertex(b + tail, end);
        }

        private void Vertex(Vector3 p, Color tint)
        {
            points[count] = p;
            colors[count++] = tint;
        }

        public void Dispose()
        {
            if (mesh) UnityEngine.Object.Destroy(mesh);
            if (material) UnityEngine.Object.Destroy(material);
        }
    }
}
