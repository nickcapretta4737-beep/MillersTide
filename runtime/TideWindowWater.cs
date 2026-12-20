using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using Objects;
using Objects.Structures;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

// A dry camera cannot use the diver's full-screen fog. Sample the water at
// each pane and draw depth-tested slices through just that opening instead.
internal sealed class TideWindowWater : IDisposable
{
    private const float Range = 48f;
    private const int Segments = 4;
    private readonly record struct Pane(Structure Part, Grid3 Face, Vector3 Center, Vector3 Normal,
        WorldGrid Front, WorldGrid Back);
    private readonly List<Pane> nearby = new();
    private readonly record struct VisiblePane(Vector3 Center, Vector3 Normal, float Liquid, bool Ocean, bool Surge, int Steps);
    private readonly List<VisiblePane> visible = new();
    private readonly List<(int Stride, int Rows)> layout = new();
    private int patchCount;
    private bool layoutChanged, updateColor, updatePosition;
    private Vector3 projectedEye;
    private float lastDaylight;
    private readonly HashSet<Grid3> drawn = new();
    private readonly Plane[] frustum = new Plane[6];
    private readonly List<Vector3> vertices = new();
    private readonly List<Color> colors = new();
    private readonly List<int> indices = new();
    private readonly Sample[] samples = new Sample[(Segments + 1) * (Segments + 1)];
    private readonly float[] levels = new float[Segments + 1];
    private GridController lastWorld;
    private Vector3 lastEye;
    private float refreshAt;
    private Material material;
    private Mesh mesh;

    private struct Sample
    {
        internal Vector3 Point, Ray;
        internal Color Tint;
        internal float Churn, Coverage;
    }

    internal void Draw(Camera camera, int layer, TideVisuals visuals, float sunElevation)
    {
        GridController world = GridController.World;
        if (world?.RoomController == null)
            return;
        Vector3 eye = camera.transform.position;
        if (world != lastWorld || Time.unscaledTime >= refreshAt || (eye - lastEye).sqrMagnitude > 16f)
            FindPanes(world, eye);
        if (nearby.Count == 0)
            return;

        int count = 0;
        bool changed = !mesh;
        drawn.Clear();
        GeometryUtility.CalculateFrustumPlanes(camera, frustum);
        float daylight = TideDayCycle.DaylightAt(sunElevation);
        foreach (var pane in nearby)
        {
            Vector3 center = pane.Center;
            float distanceSquared = (eye - center).sqrMagnitude;
            if (distanceSquared > Range * Range ||
                !GeometryUtility.TestPlanesAABB(frustum, new Bounds(center, Vector3.one * 2f)))
                continue;

            // Two padded panes can share one physical face. Always sample the
            // cell beyond the glass, even looking into a different sealed room.
            bool reverse = Vector3.Dot(eye - center, pane.Normal) > 0f;
            Vector3 normal = reverse ? -pane.Normal : pane.Normal;
            WorldGrid other = reverse ? pane.Back : pane.Front;
            float liquid = TideWaterMotion.LiquidSurface(AtmosphericsController.World, other.Value);
            // Drawdown can only lower the ocean. Always check the actual liquid
            // first, since even a high, sealed tank can flood against glass.
            float bottom = center.y - (normal.y == 0f ? 1f : 0.005f);
            bool nearWave = visuals.WaveAtPane(center.x);
            if (!nearWave && liquid < bottom &&
                (!visuals.WaterVisible || bottom > TideSchedule.SeaLevel + TideSurfProfile.MaximumCrest))
                continue;
            // A dry upper floor needs just the live liquid read. Defer the
            // structural and atmosphere containment queries until a pane can
            // actually draw. Keep the first wet frame and door changes live.
            Structure part = pane.Part;
            if (!part || part.IsBeingDestroyed || part.IsBroken || part.CanAirPass || part.GridController != world ||
                !world.GetFaceStructures(pane.Face).Contains(part) || !drawn.Add(pane.Face) ||
                !world.CanContainAtmos(other, allowCrewModules: false))
                continue;
            bool outside = !RoomController.IsRoomValid(world.RoomController.GetRoom(other));
            bool ocean = outside && visuals.WaterVisible &&
                bottom <= TideSchedule.SeaLevel + TideSurfProfile.MaximumCrest &&
                liquid < TideSchedule.SeaLevel + TideSurfProfile.MaximumCrest;
            bool surge = outside && nearWave;
            if (!ocean && !surge && liquid < bottom) continue;
            var state = new VisiblePane(center, normal, liquid, ocean, surge, distanceSquared < 16f * 16f ? Segments : 2);
            if (count == visible.Count)
            {
                visible.Add(state);
                changed = true;
            }
            else
            {
                changed |= ocean || surge || !visible[count].Equals(state);
                visible[count] = state;
            }
            count++;
        }
        if (count < visible.Count)
        {
            visible.RemoveRange(count, visible.Count - count);
            changed = true;
        }
        if (count == 0) return;

        // Keep live flood and seal checks above. For stable liquid, walking
        // changes only the projection, and a changing sun only the tint.
        updatePosition = changed || !eye.Equals(projectedEye);
        updateColor = changed || daylight != lastDaylight;
        if (updatePosition || updateColor)
        {
            if (updatePosition) vertices.Clear();
            if (updateColor) colors.Clear();
            patchCount = 0;
            layoutChanged = !mesh;
            foreach (var pane in visible)
                AddPane(eye, pane.Center, pane.Normal, pane.Liquid, pane.Ocean, pane.Surge, visuals, daylight, pane.Steps);
            projectedEye = eye;
            lastDaylight = daylight;
            if (patchCount < layout.Count)
            {
                layout.RemoveRange(patchCount, layout.Count - patchCount);
                layoutChanged = true;
            }
            if (patchCount == 0)
            {
                indices.Clear();
                return;
            }
            if (!mesh) Prepare();
            if (layoutChanged) mesh.Clear();
            if (updatePosition) mesh.SetVertices(vertices);
            if (updateColor) mesh.SetColors(colors);
            if (layoutChanged) UpdateTriangles();
        }
        if (indices.Count == 0) return;
        Graphics.DrawMesh(mesh, Matrix4x4.identity, material, layer, camera, 0, null,
            ShadowCastingMode.Off, receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
    }

    private void FindPanes(GridController world, Vector3 eye)
    {
        nearby.Clear();
        foreach (Structure part in GridController.AllStructuresPool.Active())
        {
            if (part is not (Wall or Door) || !part || part.IsCursor || part.GridController != world || part.BlockingGrids == null)
                continue;
            foreach (Grid3 face in part.BlockingGrids)
            {
                Vector3 center = face.ToVector3();
                if ((center - eye).sqrMagnitude > (Range + 4f) * (Range + 4f)) continue;
                if (!IsWindow(part)) break;
                var front = new WorldGrid(face);
                Vector3 normal = (front.Value - face).ToVector3();
                if (Mathf.Abs(normal.sqrMagnitude - 1f) <= 0.001f)
                    nearby.Add(new Pane(part, face, center, normal, front, new WorldGrid(center - normal)));
            }
        }
        lastWorld = world;
        lastEye = eye;
        refreshAt = Time.unscaledTime + 0.4f;
    }

    private static bool IsWindow(Structure part)
    {
        // Floor gratings share the transparent wall class with glass panes.
        if (part is Wall wall && (part is WallTransparent || wall.WallMaterialType == Wall.WallMaterial.Glass))
            return !(part.PrefabName?.IndexOf("Grating", StringComparison.OrdinalIgnoreCase) >= 0);
        return part is Door && part.PrefabName?.IndexOf("Window", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private void AddPane(Vector3 eye, Vector3 center, Vector3 normal, float liquid, bool ocean, bool surge,
                         TideVisuals visuals, float daylight, int steps)
    {
        bool horizontal = normal.y != 0f;
        Vector3 across = horizontal ? Vector3.right : Vector3.Cross(Vector3.up, normal);
        Vector3 probe = normal * 0.025f;
        float bottom = center.y - 1f, top = center.y + 1f;
        float Level(Vector3 at) => ocean
            ? Mathf.Max(liquid, TideSchedule.SeaLevelAt(at.x) + visuals.SurfaceHeightAt(at + probe)) : liquid;

        // Vertical panes have a hard waterline. Split there so a few cm of
        // floodwater cannot tint the entire bottom row of a window.
        bool hasWater = horizontal, hasAir = horizontal;
        if (!horizontal)
        {
            for (int x = 0; x <= steps; x++)
            {
                float level = Level(center + across * (2f * x / steps - 1f));
                levels[x] = level;
                hasWater |= level > bottom;
                hasAir |= level < top;
            }
        }
        if (!hasWater && !surge)
            return;

        // Deep in the wave the entire pane is immersed. Near its edge use
        // the uncut moving mesh, including the air pocket under the curl.
        bool engulfed = surge && visuals.WaveDepthAt(center + probe) > 3.5f;
        if (hasWater)
            Patch(false, horizontal || surge && !engulfed ? steps : 1);
        if (!horizontal && hasAir && surge)
            Patch(true, engulfed ? 1 : steps);

        void Patch(bool aboveLevel, int rows)
        {
            int count = 0;
            bool visible = false;
            for (int y = 0; y <= rows; y++)
            for (int x = 0; x <= steps; x++)
            {
                Vector3 p = center + across * (2f * x / steps - 1f);
                float level;
                if (horizontal)
                {
                    p += Vector3.forward * (2f * y / rows - 1f);
                    level = Level(p);
                }
                else
                {
                    level = levels[x];
                    float line = Mathf.Clamp(level, bottom, top);
                    p.y = aboveLevel ? Mathf.Lerp(line, top, (float)y / rows) : Mathf.Lerp(bottom, line, (float)y / rows);
                }
                float wave = engulfed ? 3.5f : surge ? visuals.WaveDepthAt(p + probe) : 0f;
                float churn = wave >= 1.25f ? 1f : wave <= .02f ? 0f :
                    Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.02f, 1.25f, wave));
                bool wet = horizontal
                    ? (normal.y > 0f ? level > p.y : level >= p.y - 0.005f)
                    : !aboveLevel && level > bottom;
                float coverage = wet ? 1f : Mathf.SmoothStep(0f, 1f, wave / 0.15f);
                visible |= coverage > 0f;
                float sunlight = !updateColor || level <= p.y ? 1f : Mathf.Exp(-(level - p.y) / 6.5f);
                samples[count++] = new Sample
                {
                    Point = p, Ray = updatePosition ? (p - eye).normalized : default, Churn = churn, Coverage = coverage,
                    Tint = updateColor ? TideUnderwaterView.WaterColor(daylight, sunlight, churn) : default
                };
            }
            if (!visible)
                return;

            // All four slices share the same topology, even as water moves.
            var shape = (steps + 1, rows);
            if (patchCount == layout.Count)
            {
                layout.Add(shape);
                layoutChanged = true;
            }
            else if (layout[patchCount] != shape)
            {
                layout[patchCount] = shape;
                layoutChanged = true;
            }
            patchCount++;

            // Project along sight lines so the edges stay on the glass at
            // oblique angles. Nearby objects only pick up the nearer slices.
            Slice(steps, rows, 7f, 2.3f, 0.55f, 0.94f);
            Slice(steps, rows, 3.5f, 1.3f, 0.32f, 0.75f);
            Slice(steps, rows, 1.25f, 0.55f, 0.22f, 0.55f);
            Slice(steps, rows, 0.02f, 0.02f, 0.14f, 0.42f);
        }
    }

    private void Slice(int steps, int rows, float calmDistance, float waveDistance, float calmAlpha, float waveAlpha)
    {
        int stride = steps + 1;
        for (int i = 0; i < stride * (rows + 1); i++)
        {
            Sample sample = samples[i];
            if (updateColor)
            {
                Color tint = sample.Tint;
                tint.a = sample.Coverage * Mathf.Lerp(calmAlpha, waveAlpha, sample.Churn);
                colors.Add(tint);
            }
            if (updatePosition)
                vertices.Add(sample.Point + sample.Ray * Mathf.Lerp(calmDistance, waveDistance, sample.Churn));
        }
    }

    private void UpdateTriangles()
    {
        indices.Clear();
        int start = 0;
        foreach (var (stride, rows) in layout)
        for (int slice = 0; slice < 4; slice++)
        {
            for (int row = 0; row < rows; ++row)
            for (int x = 0; x < stride - 1; ++x)
            {
                int a = start + row * stride + x, d = a + stride + 1;
                indices.Add(a); indices.Add(a + 1); indices.Add(d);
                indices.Add(a); indices.Add(d); indices.Add(d - 1);
            }
            start += (rows + 1) * stride;
        }
        mesh.SetTriangles(indices, 0, calculateBounds: false);
    }

    private void Prepare()
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported)
            throw new InvalidOperationException("Window water needs the stock transparent sprite shader.");
        material = new Material(shader)
        {
            name = "Miller's Tide water behind glass",
            hideFlags = HideFlags.HideAndDontSave,
            mainTexture = Texture2D.whiteTexture,
            renderQueue = (int)RenderQueue.Transparent - 1
        };
        mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 };
        mesh.MarkDynamic();
    }

    public void Dispose()
    {
        if (mesh) Object.Destroy(mesh);
        if (material) Object.Destroy(material);
        nearby.Clear();
        lastWorld = null;
    }
}
