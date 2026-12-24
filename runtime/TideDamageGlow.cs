using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

// The native damage state covers existing saves, remote clients and repairs.
// Keep the overlay separate from the game's batched structure renderers.
internal sealed class TideDamageGlow : IDisposable
{
    private const float Radius = 12f;
    private const int Limit = 48;
    private readonly record struct Box(Vector3 Center, Vector3 Half, Quaternion Rotation);
    private readonly List<(float Distance, Box Shape)> nearby = new();
    private readonly List<Box> shown = new();
    private readonly List<Vector3> vertices = new();
    private readonly List<Color32> colors = new();
    private readonly List<int> lines = new(), faces = new();
    private static readonly int[] Triangles =
    {
        0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4,
        2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5
    };
    private GridController lastWorld;
    private float refreshAt;
    private Mesh mesh;
    private Material material;
    private bool failed;

    internal void Tick(Camera camera)
    {
        var world = GridController.World;
        if (failed || world == null || WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            Application.isBatchMode || GameManager.IsBatchMode || !camera || !camera.isActiveAndEnabled ||
            camera.orthographic) return;
        try
        {
            int layer = TideVisuals.WorldLayer(camera.cullingMask);
            if (layer < 0) return;
            if (world != lastWorld || Time.unscaledTime >= refreshAt)
            {
                Refresh(world, camera.transform.position);
                lastWorld = world;
                refreshAt = Time.unscaledTime + .5f;
            }
            if (shown.Count == 0) return;
            for (int i = 0; i < 2; i++)
                Graphics.DrawMesh(mesh, Matrix4x4.identity, material, layer, camera, i, null,
                    ShadowCastingMode.Off, receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
        }
        catch (Exception error)
        {
            Dispose();
            failed = true;
            Debug.LogWarning($"Miller's Tide could not display structure damage. {error}");
        }
    }

    private void Refresh(GridController world, Vector3 eye)
    {
        nearby.Clear();
        // Both building panels and small-grid devices register here. Reject
        // distant placements using the cached position before any Unity calls.
        foreach (Structure part in GridController.AllStructuresPool.Active())
        {
            if (part is null) continue;
            float distance = (part.RegisteredPosition - eye).sqrMagnitude;
            if (distance > Radius * Radius || part.GridController != world ||
                part.DamageState is not { Indestructable: false, MaxDamage: > 0f, Total: > 0f } ||
                !part || part.ReferenceId <= 0 || !part.IsInstantiated || part.IsCursor ||
                part.IsBeingDestroyed || part.Indestructable || part.IsBroken || !part.ThingTransform) continue;

            var bounds = part.Bounds;
            var rotation = part.ThingTransformRotation;
            var center = part.ThingTransformPosition + rotation * bounds.center;
            var half = Vector3.Max(bounds.extents, Vector3.one * .035f) + Vector3.one * .045f;
            nearby.Add((distance, new Box(center, half, rotation)));
        }
        if (nearby.Count > Limit)
            nearby.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
        int count = Math.Min(nearby.Count, Limit);
        bool changed = shown.Count != count;
        for (int i = 0; !changed && i < count; i++)
            changed = nearby[i].Shape != shown[i];
        if (!changed) return;

        shown.Clear();
        if (count == 0) return;
        if (!material) Initialize();
        vertices.Clear();
        colors.Clear();
        lines.Clear();
        faces.Clear();
        for (int i = 0; i < count; i++)
        {
            shown.Add(nearby[i].Shape);
            AddBox(nearby[i].Shape);
        }
        mesh.Clear();
        mesh.SetVertices(vertices);
        mesh.SetColors(colors);
        mesh.subMeshCount = 2;
        mesh.SetIndices(lines, MeshTopology.Lines, 0);
        mesh.SetIndices(faces, MeshTopology.Triangles, 1);
    }

    private void Initialize()
    {
        var shader = Shader.Find("Hidden/Internal-Colored");
        bool throughWalls = shader && shader.isSupported;
        if (!throughWalls) shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported) throw new InvalidOperationException("Missing damage overlay shader.");
        material = new Material(shader)
        {
            name = "Miller's Tide damage highlight", hideFlags = HideFlags.HideAndDontSave,
            renderQueue = (int)RenderQueue.Transparent + 20
        };
        if (throughWalls)
        {
            material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            material.SetInt("_ZWrite", 0);
            material.SetInt("_ZTest", (int)CompareFunction.Always);
        }
        mesh = new Mesh { name = "Miller's Tide damaged structures", hideFlags = HideFlags.HideAndDontSave };
        mesh.MarkDynamic();
    }

    private void AddBox(Box box)
    {
        // Match the swarm repair marker. Reuse the eight corners with a
        // lower opacity for the fill, keeping the twelve edges bright.
        int start = vertices.Count;
        var h = box.Half;
        for (int i = 0; i < 8; i++)
        {
            var offset = new Vector3((i & 1) == 0 ? -h.x : h.x, (i & 2) == 0 ? -h.y : h.y,
                (i & 4) == 0 ? -h.z : h.z);
            vertices.Add(box.Center + box.Rotation * offset);
            colors.Add(new Color32(255, 235, 22, 255));
            for (int axis = 1; axis <= 4; axis <<= 1)
            {
                if ((i & axis) != 0) continue;
                lines.Add(start + i);
                lines.Add(start + (i | axis));
            }
        }
        for (int i = 0; i < 8; i++)
        {
            vertices.Add(vertices[start + i]);
            colors.Add(new Color32(255, 235, 22, 56));
        }
        foreach (int index in Triangles) faces.Add(start + 8 + index);
    }

    public void Dispose()
    {
        lastWorld = null;
        failed = false;
        nearby.Clear();
        shown.Clear();
        if (mesh) Object.Destroy(mesh);
        if (material) Object.Destroy(material);
        mesh = null;
        material = null;
    }
}
