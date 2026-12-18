using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using UnityEngine;
using UnityEngine.Rendering;

namespace MillersTide;

// Camera-only geometry. The hot intake and swimmer updraft are evaluated independently on the host.
internal sealed class TideVentVisuals : IDisposable
{
    private const int Sides = 9;
    private readonly List<Vector3> points = new(1536);
    private readonly List<Color32> colors = new(1536);
    private readonly List<int> triangles = new(4608);
    private Mesh mesh;
    private Material material;
    private bool unavailable;

    internal void Draw(Camera camera, int layer, double seconds)
    {
        if (unavailable || RoomController.World == null) return;
        try
        {
            points.Clear();
            colors.Clear();
            triangles.Clear();
            var view = camera.transform;
            foreach (Vector3 site in TideVents.Sites)
            {
                if ((view.position - site).sqrMagnitude > 75f * 75f ||
                    RoomController.IsRoomValid(RoomController.World.GetRoom(site + Vector3.up))) continue;
                float t = (float)(seconds % 3600d) + site.x;
                Stack(site, 1.42f, 0.69f, site.z);
                Stack(site + new Vector3(0.73f, 0f, 0.28f), 0.86f, 0.45f, site.x);
                Stack(site + new Vector3(-0.38f, 0f, -0.71f), 0.63f, 0.42f, site.z + 1f);
                float level = TideSchedule.SeaLevelAt(site.x);
                float rise = level - site.y - 1.56f;
                if (rise <= 0.1f) continue;
                Vector3 flow = TideSchedule.OceanFrame is { } frame ? TideLunar.Flow(site, frame) : Vector3.zero;
                for (int n = 0; n < 60; n++)
                {
                    bool bubble = n >= 22;
                    float phase = n * 2.39996f;
                    float age = Mathf.Repeat(t * (bubble ? 0.75f : 0.5f) + n * 0.618034f, 1f);
                    float spread = 0.065f + age * (bubble ? 0.55f : 0.29f);
                    Vector3 axis = site + Vector3.up * (1.44f + rise * age) + flow * (age * age * 0.54f);
                    Vector3 center = axis + new Vector3(Mathf.Cos(phase + age * 4f), 0, Mathf.Sin(phase + age * 3f)) * spread;
                    float radius = bubble ? 0.013f + 0.02f * age : 0.18f + 0.55f * age;
                    radius = Mathf.Min(radius, level - center.y);
                    float alpha = Mathf.Min(1f, age * 15f) * (1f - age * age);
                    Color32 core = bubble ? new Color32(190, 241, 255, (byte)(195f * alpha))
                        : new Color32(110, 154, 150, (byte)(92f * alpha));
                    Disc(center, view.right * radius, view.up * radius, core);
                }
            }
            if (points.Count == 0) return;
            if (!material)
            {
                Shader shader = Shader.Find("Sprites/Default");
                if (!shader || !shader.isSupported) throw new InvalidOperationException("Sprite shader unavailable");
                material = new Material(shader) { name = "Miller vent minerals", hideFlags = HideFlags.HideAndDontSave };
                mesh = new Mesh { name = "Miller vent plumes", hideFlags = HideFlags.HideAndDontSave };
                mesh.MarkDynamic();
            }
            mesh.Clear();
            mesh.SetVertices(points);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            Graphics.DrawMesh(mesh, Matrix4x4.identity, material, layer, camera, 0, null,
                ShadowCastingMode.Off, false, null, LightProbeUsage.Off);
        }
        catch (Exception error)
        {
            unavailable = true;
            Dispose();
            Debug.LogWarning($"Miller's Tide could not draw seabed vents. {error}");
        }
    }

    private void Stack(Vector3 origin, float height, float width, float seed)
    {
        // Uneven basalt base, mineral crust, sulfur lip, then a dark, recessed throat.
        Ring(origin, -0.38f, width, seed, new Color32(15, 21, 24, 255), false);
        Ring(origin, 0.26f * height, 0.69f * width, seed, new Color32(57, 74, 74, 255), true);
        Ring(origin, 0.80f * height, 0.39f * width, seed, new Color32(31, 44, 47, 255), true);
        Ring(origin, 0.96f * height, 0.42f * width, seed, new Color32(154, 89, 29, 255), true);
        Ring(origin, height, 0.30f * width, seed, new Color32(255, 181, 68, 255), true);
        Ring(origin, height * 0.81f, 0f, seed, new Color32(20, 9, 5, 255), true);
    }

    private void Ring(Vector3 origin, float y, float radius, float seed, Color32 color, bool connect)
    {
        int start = points.Count;
        for (int i = 0; i < Sides; i++)
        {
            float a = i * (2f * Mathf.PI / Sides) + seed;
            float r = radius * (1f + 0.19f * Mathf.Cos(a * 4f + seed));
            float shade = 0.82f + 0.18f * Mathf.Sin(a * 3f);
            points.Add(origin + new Vector3(r * Mathf.Cos(a) + y * 0.06f, y + r * 0.14f * Mathf.Sin(a * 2f), r * Mathf.Sin(a)));
            colors.Add(new Color32((byte)(color.r * shade), (byte)(color.g * shade), (byte)(color.b * shade), color.a));
            if (!connect) continue;
            int v = start + i, w = start + (i + 1) % Sides;
            Face(v - Sides, v, w);
            Face(v - Sides, w, w - Sides);
        }
    }

    private void Disc(Vector3 center, Vector3 right, Vector3 up, Color32 color)
    {
        int start = points.Count;
        points.Add(center);
        colors.Add(color);
        color.a = 0;
        for (int i = 0; i < 8; i++)
        {
            float a = i * (Mathf.PI / 4f);
            points.Add(center + right * Mathf.Cos(a) + up * Mathf.Sin(a));
            colors.Add(color);
            Face(start, start + i + 1, start + (i + 1) % 8 + 1);
        }
    }

    private void Face(int a, int b, int c)
    {
        triangles.Add(a);
        triangles.Add(b);
        triangles.Add(c);
    }

    public void Dispose()
    {
        if (mesh) UnityEngine.Object.Destroy(mesh);
        if (material) UnityEngine.Object.Destroy(material);
    }
}
