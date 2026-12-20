using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using Objects.Structures;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

// The outdoor image effect sees camera depth, but cannot tell indoor air
// from foggy air. From a sealed room, start the fog at the exterior faces
// instead. The scene depth buffer hides it behind frames, tools and walls.
internal sealed class TideFogOpenings : IDisposable
{
    private const int Layers = 12;
    private const float Range = 96f;
    private const int MaxSteps = 6;
    private readonly record struct Opening(Vector3 Center, Vector3 Outward, int Steps);
    private readonly HashSet<Grid3> faces = new();
    private readonly Plane[] frustum = new Plane[6];
    private readonly List<Opening> visible = new();
    private readonly List<Vector3> vertices = new();
    private readonly List<int> triangles = new();
    private readonly List<Color> colors = new();
    private readonly List<(Vector3 Point, Vector3 Ray)> samples = new();
    private Vector3 projectedEye;
    private Color lastTint;
    private float lastDensity, lastStart, lastEnd;
    private GridController lastWorld;
    private Vector3 lastEye;
    private float refreshAt;
    private Material material;
    private Mesh mesh;

    internal void Draw(Camera camera, int layer, Color tint, float density, float startDistance, float endDistance)
    {
        GridController world = GridController.World;
        if (world?.RoomController == null || !(density > 0f)) return;
        Vector3 eye = camera.transform.position;
        if (world != lastWorld || Time.unscaledTime >= refreshAt || (eye - lastEye).sqrMagnitude > 16f)
            Refresh(world, eye);
        if (faces.Count == 0) return;

        GeometryUtility.CalculateFrustumPlanes(camera, frustum);
        int count = 0;
        bool layoutChanged = !mesh;
        bool raysChanged = !eye.Equals(projectedEye);
        foreach (Grid3 face in faces)
        {
            Vector3 center = face.ToVector3();
            float distanceSquared = (center - eye).sqrMagnitude;
            if (distanceSquared > Range * Range ||
                !GeometryUtility.TestPlanesAABB(frustum, new Bounds(center, Vector3.one * 2f))) continue;

            Vector3 outward = (new WorldGrid(face).Value - face).ToVector3();
            if (Mathf.Abs(outward.sqrMagnitude - 1f) > 0.001f) continue;
            if (Vector3.Dot(eye - center, outward) > 0f) outward = -outward;
            var outside = new WorldGrid(center + outward);
            if (!RoomController.IsRoomValid(world.RoomController.GetRoom(new WorldGrid(center - outward))) ||
                RoomController.IsRoomValid(world.RoomController.GetRoom(outside)) ||
                !world.CanContainAtmos(outside, allowCrewModules: false) || !TransmitsLight(world, face))
                continue;

            int steps = distanceSquared < 4f ? MaxSteps : distanceSquared < 36f ? 2 : 1;
            var opening = new Opening(center, outward, steps);
            if (count == visible.Count)
            {
                visible.Add(opening);
                layoutChanged = true;
            }
            else if (!opening.Equals(visible[count]))
            {
                layoutChanged |= steps != visible[count].Steps;
                raysChanged = true;
                visible[count] = opening;
            }
            count++;
        }

        if (count == 0) return;
        if (count < visible.Count)
        {
            visible.RemoveRange(count, visible.Count - count);
            layoutChanged = true;
        }
        if (!mesh) Prepare();
        // Door, room and visibility checks still run on every frame. A moving
        // fog bank only changes distances along the same rays. Changing the
        // number or subdivision of panes also changes the index buffer.
        if (layoutChanged || raysChanged)
        {
            samples.Clear();
            foreach (var opening in visible) AddRays(eye, opening);
            projectedEye = eye;
        }
        if (layoutChanged) mesh.Clear();
        if (layoutChanged || raysChanged || startDistance != lastStart || endDistance != lastEnd)
        {
            UpdatePositions(startDistance, endDistance);
            lastStart = startDistance;
            lastEnd = endDistance;
        }
        if (layoutChanged || density != lastDensity || !tint.Equals(lastTint))
        {
            UpdateColors(tint, density);
            lastTint = tint;
            lastDensity = density;
        }
        if (layoutChanged) UpdateTriangles();
        Graphics.DrawMesh(mesh, Matrix4x4.identity, material, layer, camera, 0, null,
            ShadowCastingMode.Off, receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
    }

    private void Refresh(GridController world, Vector3 eye)
    {
        faces.Clear();
        foreach (Structure part in GridController.AllStructuresPool.Active())
        {
            if (!part || part.GridController != world || part.IsCursor || part.IsBeingDestroyed ||
                part.BlockingGrids == null || (part is not Door && (part.CanAirPass || !part.CanLightPass))) continue;
            foreach (Grid3 face in part.BlockingGrids)
                if ((face.ToVector3() - eye).sqrMagnitude <= (Range + 4f) * (Range + 4f))
                    faces.Add(face);
        }
        lastWorld = world;
        lastEye = eye;
        refreshAt = Time.unscaledTime + 0.4f;
    }

    private static bool TransmitsLight(GridController world, Grid3 face)
    {
        // Evaluate all layers every frame. A shutter can close on top of glass,
        // and two padded windows must only get one column of fog.
        bool opening = false;
        foreach (Structure part in world.GetFaceStructures(face))
        {
            if (!part || part.IsCursor || part.IsBeingDestroyed || part.GridController != world) continue;
            if (part is Door { IsOpen: true }) opening = true;
            else if (!part.CanAirPass || part is Door)
            {
                if (!part.CanLightPass) return false;
                opening = true;
            }
        }
        return opening;
    }

    private void AddRays(Vector3 eye, Opening opening)
    {
        var (center, outward, steps) = opening;
        bool horizontal = outward.y != 0f;
        Vector3 across = horizontal ? Vector3.right : Vector3.Cross(Vector3.up, outward);
        Vector3 along = horizontal ? Vector3.forward : Vector3.up;
        for (int y = 0; y <= steps; y++)
        for (int x = 0; x <= steps; x++)
        {
            Vector3 point = center + across * (2f * x / steps - 1f) + along * (2f * y / steps - 1f);
            samples.Add((point, (point - eye).normalized));
        }
    }

    private void UpdatePositions(float startDistance, float endDistance)
    {
        vertices.Clear();
        // Moving vertices along the eye rays keeps each layer inside the same
        // opening on screen, including at oblique angles.
        for (int slice = Layers - 1; slice >= 0; slice--)
        {
            float distance = Mathf.Lerp(startDistance, endDistance, (slice + 0.5f) / Layers);
            foreach (var sample in samples)
                vertices.Add(sample.Point + sample.Ray * distance);
        }
        mesh.SetVertices(vertices);
    }

    private void UpdateColors(Color tint, float density)
    {
        colors.Clear();
        // After n visible layers the combined opacity is n * density / Layers.
        for (int slice = Layers - 1; slice >= 0; slice--)
        {
            tint.a = density / (Layers - slice * density);
            for (int i = 0; i < samples.Count; i++) colors.Add(tint);
        }
        mesh.SetColors(colors);
    }

    private void UpdateTriangles()
    {
        triangles.Clear();
        int first = 0;
        for (int layer = 0; layer < Layers; layer++)
        foreach (var opening in visible)
        {
            int stride = opening.Steps + 1;
            for (int y = 0; y < opening.Steps; y++)
            for (int x = 0; x < opening.Steps; x++)
            {
                int a = first + y * stride + x, d = a + stride + 1;
                triangles.Add(a); triangles.Add(a + 1); triangles.Add(d);
                triangles.Add(a); triangles.Add(d); triangles.Add(d - 1);
            }
            first += stride * stride;
        }
        mesh.SetTriangles(triangles, 0);
    }

    private void Prepare()
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported)
            throw new InvalidOperationException("Missing transparent fog material.");
        material = new Material(shader)
        {
            name = "Miller's Tide exterior fog",
            hideFlags = HideFlags.HideAndDontSave,
            mainTexture = Texture2D.whiteTexture,
            // Draw after sea and rain, before water on glass and the glass itself.
            renderQueue = (int)RenderQueue.Transparent - 2
        };
        mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 };
        mesh.MarkDynamic();
    }

    public void Dispose()
    {
        if (mesh) Object.Destroy(mesh);
        if (material) Object.Destroy(material);
        faces.Clear();
        lastWorld = null;
    }
}
