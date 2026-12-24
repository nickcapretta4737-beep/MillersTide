using System;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

internal sealed class TideLeakFeedback : IDisposable
{
    private const float Range = 14f;
    private readonly TideLeakSource[] nearest = new TideLeakSource[TideLeakGeometry.Capacity];
    private readonly float[] distances = new float[TideLeakGeometry.Capacity];
    private readonly TideLeakAudio audio = new();
    private TideLeakSource[] sources;
    private float expires, nextSearch;
    private int count;
    private TideLeakGeometry batch;
    private Mesh mesh;
    private Texture2D texture;
    private Material material;
    private bool unavailable;

    internal void Tick(Camera camera, TideLeakSource[] update)
    {
        if (Application.isBatchMode || GameManager.IsBatchMode) return;
        float now = Time.unscaledTime;
        if (update != null)
        {
            sources = update.Length > 0 ? update : null;
            expires = now + Mathf.Max(2f, 4f * (float)GameManager.GameTickSpeedSeconds);
            nextSearch = 0f;
        }
        if (now >= expires) sources = null;
        if (sources == null || !camera || !camera.isActiveAndEnabled || camera.orthographic ||
            GameManager.GameState != GameState.Running || WorldManager.IsGamePaused ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId)
        {
            if (count != 0) audio.Stop();
            count = 0;
            nextSearch = 0f;
            return;
        }

        var view = camera.transform;
        Vector3 eye = view.position;
        if (now >= nextSearch)
        {
            nextSearch = now + .12f;
            int found = TideLeakSource.Nearest(sources, eye, Range, nearest, distances);
            count = 0;
            for (int i = 0; i < found; ++i)
            {
                // A local repair or door opening can beat the next host snapshot.
                // Soil outlets have no Thing and expire with the host update.
                if (!nearest[i].IsGroundwater && (!Thing.TryFind(nearest[i].Id, out Thing thing) || thing is not Structure panel ||
                    !panel || panel.IsBeingDestroyed || panel.IsBroken || panel.CanAirPass ||
                    WaveImpact.LeakRate(panel.DamageState) <= 0d)) continue;
                nearest[count] = nearest[i];
                distances[count++] = distances[i];
            }
            if (count == 0) audio.Stop();
        }
        if (count == 0) return;
        audio.Tick(nearest, distances, count, Time.time);
        if (unavailable) return;
        try
        {
            int layer = TideVisuals.WorldLayer(camera.cullingMask);
            if (layer < 0) return;
            if (!mesh) Prepare();
            batch.Begin(Time.time, view.right, view.up, Mathf.Abs(WorldManager.WorldGravity));
            for (int i = count - 1; i >= 0; --i)
                batch.Add(nearest[i], Mathf.Clamp01((Range - Mathf.Sqrt(distances[i])) / 3f));
            int vertices = batch.Vertices;
            bool changed = mesh.vertexCount != vertices;
            if (mesh.vertexCount > vertices) mesh.SetTriangles(Array.Empty<int>(), 0, false);
            const MeshUpdateFlags flags = MeshUpdateFlags.DontRecalculateBounds;
            mesh.SetVertices(batch.Points, 0, vertices, flags);
            mesh.SetColors(batch.Colors, 0, vertices, flags);
            mesh.SetUVs(0, batch.UV, 0, vertices, flags);
            if (changed) mesh.SetTriangles(batch.Indices, 0, vertices / 4 * 6, 0, false);
            mesh.bounds = new Bounds(eye, new Vector3(36f, 36f, 36f));
            Graphics.DrawMesh(mesh, Matrix4x4.identity, material, layer, camera, 0, null,
                ShadowCastingMode.Off, receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
        }
        catch (Exception error)
        {
            unavailable = true;
            Debug.LogWarning($"Miller's Tide disabled leak visuals for this session. {error.Message}");
        }
    }

    private void Prepare()
    {
        var shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported) throw new InvalidOperationException("Missing sprite shader.");
        const string name = "Miller's Tide leaks";
        const int size = 32;
        texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            name = name, hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp
        };
        var pixels = new Color32[size * size];
        for (int i = 0; i < pixels.Length; ++i)
        {
            float x = (i % size + .5f) / size * 2f - 1f, y = (i / size + .5f) / size * 2f - 1f;
            float a = Mathf.Clamp01(1f - x * x - y * y);
            byte shine = (byte)(154 + 101 * Mathf.Clamp01(1f - Mathf.Abs(x + .3f) * 4f));
            pixels[i] = new Color32(shine, (byte)(112 + shine / 2), 255, (byte)(255f * a));
        }
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        material = new Material(shader)
        {
            name = name, hideFlags = HideFlags.HideAndDontSave, mainTexture = texture,
            renderQueue = (int)RenderQueue.Transparent + 12
        };
        mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
        mesh.MarkDynamic();
        batch = new TideLeakGeometry();
    }

    // The analyser and the effects expire together. Allow inspection even when
    // this specific leak was beyond the eight nearest jets in the render batch.
    internal bool TryInspect(Structure panel, out TideLeakSource leak)
    {
        leak = default;
        if (sources == null || !panel || panel.IsBeingDestroyed || panel.IsBroken || panel.CanAirPass ||
            WaveImpact.LeakRate(panel.DamageState) <= 0d) return false;
        foreach (var candidate in sources)
        {
            if (candidate.IsGroundwater || candidate.Id != panel.ReferenceId) continue;
            leak = candidate;
            return true;
        }
        return false;
    }

    internal void ResetSession()
    {
        audio.Dispose();
        if (mesh) Object.Destroy(mesh);
        if (material) Object.Destroy(material);
        if (texture) Object.Destroy(texture);
        mesh = null;
        material = null;
        texture = null;
        sources = null;
        batch = null;
        count = 0;
        nextSearch = expires = 0f;
        unavailable = false;
    }

    public void Dispose() => ResetSession();
}
