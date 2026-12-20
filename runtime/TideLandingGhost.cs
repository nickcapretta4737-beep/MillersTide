using System;
using System.Collections.Generic;
using Objects.Rockets;
using UnityEngine;
using UnityEngine.Rendering;

namespace MillersTide;

// Camera-only construction preview. No scene object, interaction target,
// collider or launch node is created, and the real build state stays intact.
internal sealed class TideLandingGhost : IDisposable
{
    private LaunchMount current;
    private Mesh preview, rim, target;
    private Material glass, marks;
    private Vector3 fitting;
    private bool failed;

    internal void Tick(Camera camera, LaunchMount pad)
    {
        if (failed) return;
        if (!camera || !pad || !pad.IsOrbital || pad.IsBeingDestroyed || pad.IsBroken ||
            pad.CurrentBuildStateIndex != 0 || pad.BuildStates is not { Count: >= 2 } ||
            !TideFirstLanding.IsUnfinishedStarter(pad) ||
            (camera.transform.position - pad.Position).sqrMagnitude > 42f * 42f)
        {
            Hide();
            return;
        }

        try
        {
            int layer = TideVisuals.WorldLayer(camera.cullingMask);
            if (layer < 0) return;
            if (!marks) Initialize();
            if (current != pad)
            {
                // The authored orbital mount has its final mesh at the root
                // and a separate stage-zero fitting on the side. Batching
                // can replace the Unity renderer with native draw data.
                var ready = pad.BuildStates[pad.BuildStates.Count - 1];
                preview = ready.InitialDrawData.mesh;
                if (!preview && ready.Visualizer && ready.Visualizer.TryGetComponent<MeshFilter>(out var filter))
                    preview = filter.sharedMesh;
                var starter = pad.BuildStates[0].Visualizer;
                fitting = Fitting(pad.Position, pad.Rotation, starter ? starter.transform.position : pad.Position);
                current = pad;
            }

            Matrix4x4 mount = Matrix4x4.TRS(pad.Position, pad.Rotation, Vector3.one);
            if (preview) Draw(preview, mount, glass, layer, camera);
            Draw(rim, mount, marks, layer, camera);

            // Keep the weld area clear. A small pulse makes the amber reticle
            // easy to distinguish from the cyan outline and the native HUD.
            float distance = Vector3.Distance(camera.transform.position, fitting);
            float scale = Mathf.Clamp(distance * .055f, 1f, 2f) * (1.025f + .025f * Mathf.Sin(Time.unscaledTime * 4f));
            Draw(target, Matrix4x4.TRS(fitting, camera.transform.rotation, Vector3.one * scale), marks, layer, camera);
        }
        catch (Exception error)
        {
            failed = true;
            Dispose();
            Debug.LogWarning($"Miller's Tide could not display the lunar welding guide. {error}");
        }
    }

    internal static Vector3 Fitting(Vector3 center, Quaternion rotation, Vector3 visual)
    {
        // BuildState00 and its 0.58 x 0.68 x 0.59 m box collider are
        // centered at (-2, 0, 0) on StructureLaunchMountOrbital.
        float distanceSquared = (visual - center).sqrMagnitude;
        return distanceSquared is > 3.9f and < 4.1f ? visual : center + rotation * new Vector3(-2f, 0f, 0f);
    }

    private void Initialize()
    {
        var shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported) throw new InvalidOperationException("Missing transparent shader.");
        glass = new Material(shader)
        {
            name = "First landing • projected mount", hideFlags = HideFlags.HideAndDontSave,
            color = new Color(.14f, .8f, 1f, .12f), renderQueue = (int)RenderQueue.Transparent
        };
        marks = new Material(shader)
        {
            name = "First landing • alignment marks", hideFlags = HideFlags.HideAndDontSave,
            renderQueue = (int)RenderQueue.Transparent + 1
        };
        rim = MountGuide().Mesh("First landing • engine seat");
        target = WeldGuide().Mesh("First landing • weld here");
    }

    private static void Draw(Mesh mesh, Matrix4x4 matrix, Material material, int layer, Camera camera) =>
        Graphics.DrawMesh(mesh, matrix, material, layer, camera, 0, null, ShadowCastingMode.Off,
            receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);

    internal void Hide()
    {
        current = null;
        preview = null;
    }

    public void Dispose()
    {
        // The finished-state mesh is borrowed from the actual mount.
        Hide();
        if (rim) UnityEngine.Object.Destroy(rim);
        if (target) UnityEngine.Object.Destroy(target);
        if (glass) UnityEngine.Object.Destroy(glass);
        if (marks) UnityEngine.Object.Destroy(marks);
        rim = target = null;
        glass = marks = null;
    }

    internal sealed class Guide
    {
        internal readonly List<Vector3> Points = new();
        internal readonly List<Color32> Colors = new();
        internal readonly List<int> Indices = new();

        internal void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color32 color)
        {
            int start = Points.Count;
            Points.Add(a); Points.Add(b); Points.Add(c); Points.Add(d);
            for (int i = 0; i < 4; ++i) Colors.Add(color);
            Indices.Add(start); Indices.Add(start + 1); Indices.Add(start + 2);
            Indices.Add(start); Indices.Add(start + 2); Indices.Add(start + 3);
        }

        internal Mesh Mesh(string name)
        {
            var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(Points);
            mesh.SetColors(Colors);
            mesh.SetTriangles(Indices, 0);
            return mesh;
        }
    }

    internal static Guide MountGuide()
    {
        var guide = new Guide();
        var cyan = new Color32(48, 216, 255, 165);
        var ice = new Color32(166, 249, 255, 220);
        var dim = new Color32(24, 178, 228, 86);
        const int count = 80;
        static Vector3 Direction(int i) => new(Mathf.Cos(i * 2f * Mathf.PI / count), 0f, Mathf.Sin(i * 2f * Mathf.PI / count));
        // Upper lip and foot around the engine axis, readable both from the
        // ground and from a hatch looking straight down.
        for (int i = 0; i < count; ++i)
        {
            if (i % 10 == 9) continue;
            Vector3 a = Direction(i), b = Direction(i + 1);
            Vector3 top = Vector3.up * .93f, bottom = Vector3.down * .86f;
            guide.Quad(top + a * 1.29f, top + a * 1.38f, top + b * 1.38f, top + b * 1.29f, cyan);
            Vector3 p = a * 1.38f, q = b * 1.38f;
            guide.Quad(top + p, top + q, top + q - Vector3.up * .075f, top + p - Vector3.up * .075f,
                i % 10 == 4 ? ice : cyan);
            guide.Quad(bottom + p, bottom + q, bottom + q + Vector3.up * .055f, bottom + p + Vector3.up * .055f, dim);
            if (i % 20 == 4)
                guide.Quad(bottom + p, bottom + q, top + q, top + p, dim);
        }
        return guide;
    }

    internal static Guide WeldGuide()
    {
        var guide = new Guide();
        void Stroke(Vector3 a, Vector3 b, float width, Color32 color)
        {
            Vector3 edge = Vector3.Cross(b - a, Vector3.forward).normalized * (.5f * width);
            guide.Quad(a - edge, a + edge, b + edge, b - edge, color);
        }
        // Outline the open corners and downward chevron for legibility in
        // sunlight as well as shadow. The space inside stays transparent.
        for (int pass = 0; pass < 2; ++pass)
        {
            Color32 color = pass == 0 ? new(28, 20, 8, 190) : new(255, 185, 49, 245);
            float width = pass == 0 ? .076f : .042f;
            for (int x = -1; x <= 1; x += 2)
            {
                for (int y = -1; y <= 1; y += 2)
                {
                    Vector3 corner = new(.51f * x, .55f * y, 0);
                    Stroke(corner, new Vector3(.32f * x, corner.y, 0), width, color);
                    Stroke(corner, new Vector3(corner.x, .36f * y, 0), width, color);
                }
                Stroke(new Vector3(.22f * x, .88f, 0), new Vector3(0, .72f, 0), width * 1.6f, color);
            }
        }
        return guide;
    }
}
