using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace MillersTide;

// A depth-tested reflection on the remaining rock. No markers behind walls,
// per-deposit GameObjects, terrain searches or additional network messages.
internal sealed class TideCobaltGlints : IDisposable
{
    private const int Ring = 8;
    private const int Vertices = TideLunarImpacts.Count * 2 * (Ring + 1);
    private readonly Vector3[] positions = new Vector3[Vertices];
    private readonly Color32[] colors = new Color32[Vertices];
    private readonly Mesh mesh;
    private readonly Material material;
    private int previous;

    internal TideCobaltGlints()
    {
        var shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported) return;
        material = new Material(shader) { name = "Lunar cobalt", hideFlags = HideFlags.HideAndDontSave };
        mesh = new Mesh { name = "Impact reflections", hideFlags = HideFlags.HideAndDontSave };
        mesh.MarkDynamic();
        var triangles = new int[TideLunarImpacts.Count * 2 * Ring * 3];
        int index = 0;
        for (int face = 0; face < Vertices; face += Ring + 1)
        for (int side = 0; side < Ring; ++side)
        {
            triangles[index++] = face;
            triangles[index++] = face + 1 + side;
            triangles[index++] = face + 1 + (side + 1) % Ring;
        }
        mesh.vertices = positions;
        mesh.uv = new Vector2[Vertices];
        mesh.triangles = triangles;
    }

    internal void Draw(TideLunarDeposits deposits, Camera camera, int layer, double seconds)
    {
        if (!mesh || layer < 0 || !double.IsFinite(seconds)) return;
        var view = camera.transform;
        Vector3 eye = view.position, right = view.right, up = view.up, forward = view.forward;
        int cursor = 0;
        for (int slot = 0; slot < TideLunarImpacts.Count; ++slot)
        {
            if (!deposits.TryGlint(slot, out var point)) continue;
            Vector3 offset = (Vector3)point + Vector3.up * .85f - eye;
            float d2 = offset.sqrMagnitude;
            if (d2 < 4f || d2 >= 240f * 240f || Vector3.Dot(forward, offset) <= 0f) continue;
            float d = Mathf.Sqrt(d2);
            float flash = Mathf.Max(0f, (float)Math.Cos(seconds * 1.65d + slot * 2.4d));
            float strength = (.36f + .64f * flash * flash * flash) *
                Mathf.Clamp01((d - 2f) * .25f) * Mathf.Clamp01((240f - d) / 60f);
            float size = .13f + d * .005f;
            Fan(offset, right * size, up * size, .7f, new Color(.06f, .47f, 1f, strength * .8f));
            Fan(offset, right * size * .76f, up * size * 1.3f, .15f, new Color(.72f, .98f, 1f, strength));
        }
        if (cursor == 0) return;
        if (previous > cursor) Array.Clear(positions, cursor, previous - cursor);
        previous = cursor;
        mesh.vertices = positions;
        mesh.colors32 = colors;
        mesh.RecalculateBounds();
        Graphics.DrawMesh(mesh, Matrix4x4.Translate(eye), material, layer, camera, 0, null,
            ShadowCastingMode.Off, false, null, LightProbeUsage.Off);

        void Fan(Vector3 at, Vector3 x, Vector3 y, float inset, Color core)
        {
            colors[cursor] = core;
            positions[cursor++] = at;
            positions[cursor++] = at + x;
            positions[cursor++] = at + (x + y) * inset;
            positions[cursor++] = at + y;
            positions[cursor++] = at + (y - x) * inset;
            positions[cursor++] = at - x;
            positions[cursor++] = at - (x + y) * inset;
            positions[cursor++] = at - y;
            positions[cursor++] = at + (x - y) * inset;
        }
    }

    public void Dispose()
    {
        if (mesh) UnityEngine.Object.Destroy(mesh);
        if (material) UnityEngine.Object.Destroy(material);
    }
}
