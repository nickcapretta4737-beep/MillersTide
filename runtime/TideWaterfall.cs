using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

// One transient camera draw. No GameObjects, colliders, pooled particle
// emitters or residual effects left behind when a breach closes.
internal sealed class TideWaterfall : IDisposable
{
    private const float Range = 64f;
    private readonly Plane[] planes = new Plane[6];
    private readonly TideWaterfallTracking tracking = new();
    private readonly TideSpillStream[] nearest = new TideSpillStream[TideWaterfallGeometry.MaxFalls];
    private readonly float[] distances = new float[TideWaterfallGeometry.MaxFalls];
    private TideWaterfallGeometry batch;
    private Texture2D atlas;
    private Material material;
    private Mesh mesh;
    private bool unavailable;

    internal void Draw(Camera camera, IReadOnlyList<TideSpillStream> streams)
    {
        if (unavailable || !camera || !camera.isActiveAndEnabled || streams == null || streams.Count == 0)
        {
            tracking.Clear();
            return;
        }
        try
        {
            int layer = TideVisuals.WorldLayer(camera.cullingMask);
            if (layer < 0) return;
            Transform view = camera.transform;
            Vector3 eye = view.position;
            GeometryUtility.CalculateFrustumPlanes(camera, planes);
            int count = 0;
            for (int i = 0; i < streams.Count; i++)
            {
                var s = streams[i];
                if (!TideWaterfallGeometry.Valid(s)) continue;
                Vector3 delta = s.Direction * s.Reach - Vector3.up * s.Distance;
                var bounds = new Bounds(s.Lip + delta * .5f,
                    new Vector3(Mathf.Abs(delta.x) + s.Width + 2f, s.Distance + 1f, Mathf.Abs(delta.z) + s.Width + 2f));
                float d = bounds.SqrDistance(eye);
                if (d >= Range * Range || !GeometryUtility.TestPlanesAABB(planes, bounds)) continue;
                int index = count;
                while (index > 0 && d < distances[index - 1])
                {
                    if (index < nearest.Length)
                    {
                        nearest[index] = nearest[index - 1];
                        distances[index] = distances[index - 1];
                    }
                    index--;
                }
                if (index == nearest.Length) continue;
                nearest[index] = s;
                distances[index] = d;
                if (count < nearest.Length) count++;
            }
            if (count == 0) return;
            tracking.Update(nearest, Time.frameCount, Time.unscaledDeltaTime, count);
            if (!mesh) Initialize();

            var sun = RenderSettings.sun;
            float daylight = sun ? TideDayCycle.DaylightAt(-sun.transform.forward.y) : .65f;
            float gravity = Mathf.Clamp(Mathf.Abs(WorldManager.WorldGravity), 1f, 30f);
            batch.Begin(Time.time, view.right, view.up, daylight, gravity);
            // Draw distant translucent sheets before near ones.
            Bounds boundsToDraw = default;
            for (int i = tracking.Count - 1; i >= 0; i--)
            {
                var s = tracking[i];
                batch.Add(s, Mathf.Sqrt(distances[i]));
                // Include the smoothed lip, splash rings and outward spray.
                Vector3 delta = s.Direction * s.Reach - Vector3.up * s.Distance;
                float spread = 1.6f * s.Width + 2.4f;
                var bounds = new Bounds(s.Lip + delta * .5f,
                    new Vector3(Mathf.Abs(delta.x) + spread, s.Distance + 2f, Mathf.Abs(delta.z) + spread));
                if (i == tracking.Count - 1) boundsToDraw = bounds;
                else boundsToDraw.Encapsulate(bounds);
            }
            // Motion changes positions, colour and UVs. The index buffer
            // survives until one of the visible streams changes layout.
            if (batch.IndicesChanged && mesh.vertexCount > batch.Vertices)
                mesh.SetTriangles(Array.Empty<int>(), 0, calculateBounds: false);
            const MeshUpdateFlags flags = MeshUpdateFlags.DontRecalculateBounds;
            mesh.SetVertices(batch.Points, 0, batch.Vertices, flags);
            mesh.SetColors(batch.Colors, 0, batch.Vertices, flags);
            mesh.SetUVs(0, batch.UV, 0, batch.Vertices, flags);
            if (batch.IndicesChanged)
                mesh.SetTriangles(batch.Indices, 0, batch.Triangles * 3, 0, calculateBounds: false);
            mesh.bounds = boundsToDraw;
            Graphics.DrawMesh(mesh, Matrix4x4.identity, material, layer, camera, 0, null, ShadowCastingMode.Off,
                receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
        }
        catch (Exception error)
        {
            ResetSession();
            unavailable = true;
            Debug.LogWarning("Miller's Tide disabled waterfall effects for this session. " + error);
        }
    }

    private void Initialize()
    {
        var shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported)
            throw new InvalidOperationException("Missing transparent sprite shader.");
        const string name = "Miller's Tide waterfall";
        int size = TideWaterfallAtlas.Size;
        atlas = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            name = name, hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear
        };
        atlas.SetPixels32(TideWaterfallAtlas.Create());
        atlas.Apply(true, true);
        material = new Material(shader)
        {
            name = name, hideFlags = HideFlags.HideAndDontSave, mainTexture = atlas,
            renderQueue = (int)RenderQueue.Transparent + 2
        };
        mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
        mesh.MarkDynamic();
        batch = new TideWaterfallGeometry();
    }

    internal void ResetSession()
    {
        tracking.Clear();
        if (mesh) Object.Destroy(mesh);
        if (material) Object.Destroy(material);
        if (atlas) Object.Destroy(atlas);
        mesh = null;
        material = null;
        atlas = null;
        batch = null;
        unavailable = false;
    }

    public void Dispose()
    {
        ResetSession();
        unavailable = true;
    }
}
