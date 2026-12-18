using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

internal sealed class TideWaveMist : IDisposable
{
    internal const float SprayDuration = 2.3f;
    private const float LaneSpacing = 78f;
    private const int LanesPerSide = 30;
    private const int LaneCount = 2 * LanesPerSide + 1;
    private const int TileSize = 64;
    private const int MistTileCount = 4;
    private const int FoamTile = MistTileCount;
    private const int TileCount = MistTileCount + 1;
    private const int ShelterSubdivisions = 3;

    private static readonly TideWaveSpray[] Bands = TideWaveSpray.Bands;

    private readonly GameObject container;
    private readonly Mesh mesh;
    private readonly Material material;
    private readonly Texture2D texture;
    private readonly List<Vector3> vertices = new(4 * (2 * LanesPerSide + 1) * Bands.Length);
    private readonly List<Vector2> uvs = new(4 * (2 * LanesPerSide + 1) * Bands.Length);
    private readonly List<Color32> colors = new(4 * (2 * LanesPerSide + 1) * Bands.Length);
    private readonly List<int> indices = new(6 * (2 * LanesPerSide + 1) * Bands.Length);
    private readonly TideWaveShore shore = new();
    private readonly Emitter[] emitters = new Emitter[LaneCount * Bands.Length];
    private IReadOnlyList<Bounds> interiors;
    private int lastFrame = -1;
    private Camera lastCamera;

    internal TideWaveMist(Shader shader, int queue)
    {
        texture = CreateTexture();
        material = new Material(shader)
        {
            name = "Miller's Tide crest mist",
            hideFlags = HideFlags.HideAndDontSave,
            mainTexture = texture,
            renderQueue = queue
        };
        container = new GameObject("Miller's Tide crest mist") { hideFlags = HideFlags.HideAndDontSave };
        container.SetActive(false);
        mesh = new Mesh { name = container.name, hideFlags = HideFlags.HideAndDontSave };
        mesh.MarkDynamic();
        container.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = container.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.allowOcclusionWhenDynamic = false;
    }

    internal void Update(Camera camera, int layer, Vector3 forward, float front, float seaLevel,
        float waveAnchor, float waveTime, Vector3[] waveVertices, int columns,
        float daylight, float crosswind, Bounds? shelter,
        float compressionStart, float compressionEnd, TideOceanCoast coast, TideStructureImpactFeedback.SprayContact? structureContact,
        IReadOnlyList<Bounds> roomVolumes = null)
    {
        if (lastFrame == Time.frameCount && lastCamera == camera && container.activeSelf)
            return;
        lastFrame = Time.frameCount;
        lastCamera = camera;
        interiors = roomVolumes;

        Transform pose = camera.transform;
        var view = new View(pose.position, pose.forward, pose.right, pose.up,
            Mathf.Max(0.1f, camera.nearClipPlane), compressionStart, compressionEnd - compressionStart);
        Vector3 across = Vector3.Cross(Vector3.up, forward);
        Vector3 origin = across * waveAnchor + forward * front + Vector3.up * seaLevel;
        float observerLateral = Vector3.Dot(view.Eye, across);
        int nearestLane = Mathf.RoundToInt(observerLateral / LaneSpacing);
        byte light = (byte)Mathf.RoundToInt(Mathf.Lerp(182f, 236f, daylight));

        vertices.Clear();
        uvs.Clear();
        colors.Clear();
        indices.Clear();
        for (int lane = nearestLane - LanesPerSide; lane <= nearestLane + LanesPerSide; lane++)
        {
            float lateral = lane * LaneSpacing;
            float edge = 1f - Smooth(0.78f, 1f, Mathf.Abs(lateral - observerLateral) / (LaneSpacing * LanesPerSide));
            if (edge <= 0f)
                continue;
            // The lane's lateral anchor and random seed are fixed in world space.
            // Only replace the slot that enters view as the camera moves.
            int slot = ((lane % LaneCount + LaneCount) % LaneCount) * Bands.Length;
            for (int bandIndex = 0; bandIndex < Bands.Length; bandIndex++)
            {
                TideWaveSpray band = Bands[bandIndex];
                ref var source = ref emitters[slot + bandIndex];
                if (source.Rate == 0f || source.Lane != lane)
                    source = Emitter.At(lane, bandIndex, lateral);
                float variation = source.Variation;
                float age = Mathf.Repeat(waveTime * source.Rate + source.Offset, 1f);
                float fade = edge * Smooth(0f, 0.19f, age) * (1f - Smooth(0.56f, 1f, age));
                if (fade <= 0.005f)
                    continue;

                band.Place(waveVertices, columns, origin, forward, across, source.Lateral - waveAnchor,
                    age, variation, crosswind, out Vector3 center, out Vector3 span, out Vector3 vertical);
                Vector3 relative = center - view.Eye;
                float distance = relative.magnitude;
                float halfWidth = .5f * span.magnitude;
                fade *= TideWaveSpray.Visibility(span, relative);
                fade *= Smooth(0.23f, 0.65f, distance / halfWidth) * (1f - Smooth(2950f, 4850f, distance));
                float eyeDepth = Vector3.Dot(relative, view.Forward) + .5f *
                    (Mathf.Abs(Vector3.Dot(span, view.Forward)) + Mathf.Abs(Vector3.Dot(vertical, view.Forward)));
                if (fade <= 0.005f || eyeDepth <= view.NearPlane + 0.45f)
                    continue;

                byte alpha = (byte)Mathf.RoundToInt(255f * fade * band.Opacity * Mathf.Lerp(0.72f, 1f, variation));
                var tint = new Color32(light, (byte)Mathf.Min(255, light + 13), (byte)Mathf.Min(255, light + 23), alpha);
                AddCard(center, span, vertical, source.Tile, tint, shelter, view);
            }
        }

        AddBowFoam(waveVertices, columns, forward, across, front, seaLevel, waveAnchor, waveTime, light, shelter, view);
        foreach (TideWaveShore.ShoreContact contact in shore.ContactsNear(coast, view.Eye, forward, across, front, seaLevel))
        {
            float age = (front - Vector3.Dot(contact.Point, forward)) / TideWaveShore.CrestSpeed;
            AddImpactSpray(contact.Point, forward, across, age + 0.28f, Mathf.Lerp(0.45f, 1f, contact.Steepness),
                contact.Seed, light, shelter, view);
            AddRetreatFoam(contact, TideWaveShore.FoamAge(age), light, shelter, view);
        }

        if (structureContact is TideStructureImpactFeedback.SprayContact hit && hit.Direction == forward.x)
        {
            int seed = Mathf.RoundToInt(hit.Point.x * 31f + hit.Point.z * 17f);
            AddImpactSpray(hit.Point, forward, across, hit.Age, hit.Load, seed, light, shelter, view);
        }

        if (indices.Count == 0)
        {
            Hide();
            return;
        }

        // Update the draw count before shrinking the vertex buffer after a cull or a room cutout.
        if (mesh.vertexCount > vertices.Count)
            mesh.SetTriangles(Array.Empty<int>(), 0, calculateBounds: false);
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uvs);
        mesh.SetColors(colors);
        mesh.SetTriangles(indices, 0, calculateBounds: true);
        container.layer = layer;
        if (!container.activeSelf)
            container.SetActive(true);
    }

    private readonly record struct Emitter(int Lane, float Variation, float Rate, float Offset, float Lateral, int Tile)
    {
        internal static Emitter At(int lane, int index, float lateral)
        {
            float variation = TideWaveLook.Noise(lane, index, 79);
            float spawn = lateral + (TideWaveLook.Noise(lane, index, 701) - 0.5f) * LaneSpacing * 0.65f;
            return new Emitter(lane, variation, Mathf.Lerp(0.17f, 0.29f, variation),
                TideWaveLook.Noise(lane, index, 271), spawn, MistTile(lane, index));
        }
    }

    private static int MistTile(int seed, int index) =>
        Mathf.Min(MistTileCount - 1, (int)(TideWaveLook.Noise(seed, index, 2111) * MistTileCount));

    private void AddImpactSpray(Vector3 point, Vector3 forward, Vector3 across, float age, float force,
        int seed, byte light, Bounds? shelter, View view)
    {
        if (!(age > 0f && age < SprayDuration) || (point - view.Eye).sqrMagnitude > 125f * 125f)
            return;

        for (int billow = 0; billow < 3; billow++)
        {
            float varied = TideWaveLook.Noise(seed, billow, 881);
            float progress = (age - 0.13f * billow) / (SprayDuration - 0.13f * billow);
            if (!(progress > 0f))
                continue;
            float fade = Smooth(0f, 0.13f, progress) * (1f - Smooth(0.42f, 1f, progress));
            float throwHeight = (8f + 4f * billow) * Mathf.Lerp(0.72f, 1.18f, varied) * force;
            float lift = 1.4f + throwHeight * (1f - (1f - progress) * (1f - progress));
            Vector3 center = point + forward * (8f + (TideWaveShore.CrestSpeed + 1.8f * billow) * age) +
                across * ((varied - 0.5f) * (7f + 12f * progress)) + Vector3.up * lift;
            if (Vector3.Dot(center - view.Eye, view.Forward) <= view.NearPlane + 0.3f)
                continue;
            Vector3 width = view.Right * Mathf.Lerp(3.8f, 12f, progress);
            Vector3 height = view.Up * Mathf.Lerp(3.6f, 15f, progress) * Mathf.Lerp(0.68f, 1f, force);
            AddCard(center, width, height, MistTile(seed, billow),
                SprayTint(light, 220f * fade * Mathf.Lerp(0.70f, 1f, force)), shelter, view);
        }
    }

    // Fine streaks roll down the bow into the leading froth. Sample the
    // actual render rows, so the foam stays attached across column changes.
    // Reuse the clipped spray atlas and draw call only near the observer.
    private void AddBowFoam(Vector3[] wave, int columns, Vector3 forward, Vector3 across, float front,
        float seaLevel, float anchor, float time, byte light, Bounds? shelter, View view)
    {
        const float reach = 145f, pitch = 2.8f;
        float ahead = Vector3.Dot(view.Eye, forward) - front;
        if (ahead < -10f || ahead > reach + 21f || Mathf.Abs(view.Eye.y - seaLevel) > reach) return;
        float eyeX = Vector3.Dot(view.Eye, across);
        int first = Mathf.CeilToInt((eyeX - reach) / pitch);
        int last = Mathf.FloorToInt((eyeX + reach) / pitch);
        Vector3 origin = across * anchor + forward * front + Vector3.up * seaLevel;
        float step = wave[1].x - wave[0].x;
        for (int lane = first; lane <= last; lane++)
        {
            float variation = TideWaveLook.Noise(lane, 0, 919);
            float x = lane * pitch + (variation - .5f) * pitch;
            float cell = (x - anchor - wave[0].x) / step;
            int left = Mathf.FloorToInt(cell);
            float t = cell - left;
            int lower = 3 * columns + left;
            // The mesh's X axis runs along the crest and its Z axis points
            // forward. Rotate both ends of the streak just like the mesh.
            Vector3 low = ToWorld(Vector3.Lerp(wave[lower], wave[lower + 1], t));
            Vector3 high = ToWorld(Vector3.Lerp(wave[lower + columns], wave[lower + columns + 1], t));
            float age = Mathf.Repeat(time * (.84f + .48f * variation) + TideWaveLook.Noise(lane, 1, 991), 1f);
            Vector3 point = Vector3.Lerp(high, low, age) + (forward + Vector3.up) * .08f;
            Vector3 ray = point - view.Eye;
            if (ray.sqrMagnitude >= reach * reach || Vector3.Dot(ray, view.Forward) < view.NearPlane + .35f) continue;
            float opacity = Smooth(0f, .18f, age) * (1f - Smooth(.59f, 1f, age)) *
                (1f - Smooth(85f, reach, ray.magnitude));
            Vector3 streak = across * (3.1f + 2f * variation + age);
            Vector3 slope = (high - low) * (1.3f + age);
            AddCard(point, slope, streak, FoamTile, SprayTint(light, 205f * opacity), shelter, view);
            float lift = 4f * age * (1f - age);
            Vector3 cloud = point + (forward * .45f + Vector3.up * (.25f + variation)) * lift;
            AddCard(cloud, across * (2.3f + 2f * age), Vector3.up * (1.1f + variation),
                MistTile(lane, 3), SprayTint(light, 128f * opacity), shelter, view);
        }

        Vector3 ToWorld(Vector3 p) => origin + across * p.x + Vector3.up * p.y + forward * p.z;
    }

    private void AddRetreatFoam(TideWaveShore.ShoreContact contact, float age, byte light, Bounds? shelter, View view)
    {
        if (!(age > 0f && age < 1f))
            return;

        float variation = TideWaveLook.Noise(contact.Seed, 0, 593);
        float reach = Mathf.Lerp(10f, 20f, variation);
        Vector3 center = contact.Point + contact.Offshore * (reach * (0.26f + 0.70f * age)) + Vector3.up * 0.11f;
        if (Vector3.Dot(center - view.Eye, view.Forward) <= view.NearPlane + 0.3f)
            return;

        Vector3 side = Vector3.Cross(Vector3.up, contact.Offshore) * Mathf.Lerp(4.4f, 9.1f, variation);
        Vector3 length = contact.Offshore * (reach * (0.48f + 0.52f * age));
        float opacity = Smooth(0f, 0.16f, age) * (1f - Smooth(0.39f, 1f, age));
        AddCard(center, side, length, FoamTile, SprayTint(light, 207f * opacity), shelter, view);
    }

    private static Color32 SprayTint(byte light, float opacity) =>
        new(light, (byte)Mathf.Min(255, light + 10), (byte)Mathf.Min(255, light + 20), (byte)Mathf.RoundToInt(opacity));

    private void AddCard(Vector3 center, Vector3 right, Vector3 up, int tile, Color32 tint, Bounds? shelter, View view)
    {
        Vector3 origin = center - (right + up) * 0.5f;
        if (shelter is not Bounds room || !Overlaps(room, origin, origin + right, origin + up, origin + right + up))
        {
            Emit(origin, origin + right, origin + up, origin + right + up, tile, 0f, 0f, 1f, 1f, tint, view);
            return;
        }

        // Keep exterior portions visible at a window even when the original billboard crosses the room.
        if (interiors is not { Count: > 1 } && room.Contains(origin) && room.Contains(origin + right) && room.Contains(origin + up) &&
            room.Contains(origin + right + up))
            return;
        const float step = 1f / ShelterSubdivisions;
        Vector3 width = right * step;
        Vector3 height = up * step;
        for (int row = 0; row < ShelterSubdivisions; row++)
        for (int column = 0; column < ShelterSubdivisions; column++)
        {
            Vector3 a = origin + width * column + height * row;
            Vector3 b = a + width;
            Vector3 c = a + height;
            Vector3 d = b + height;
            if (!Overlaps(room, a, b, c, d))
                Emit(a, b, c, d, tile, column * step, row * step, (column + 1) * step, (row + 1) * step, tint, view);
        }
    }

    private void Emit(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int tile, float u0, float v0, float u1, float v1,
        Color32 tint, View view)
    {
        int start = vertices.Count;
        AddVertex(a, tile, u0, v0, tint, view);
        AddVertex(b, tile, u1, v0, tint, view);
        AddVertex(c, tile, u0, v1, tint, view);
        AddVertex(d, tile, u1, v1, tint, view);
        indices.Add(start);
        indices.Add(start + 2);
        indices.Add(start + 1);
        indices.Add(start + 1);
        indices.Add(start + 2);
        indices.Add(start + 3);
    }

    private void AddVertex(Vector3 point, int tile, float u, float v, Color32 tint, View view)
    {
        Vector3 ray = point - view.Eye;
        float depth = Vector3.Dot(ray, view.Forward);
        if (view.CompressionSpan > 0f && depth > view.CompressionStart)
            point = TideWaveDepth.CompressRay(view.Eye, ray, depth, view.CompressionStart, view.CompressionSpan);
        vertices.Add(point);
        uvs.Add(new Vector2((tile * TileSize + 0.5f + (TileSize - 1) * u) / (TileCount * TileSize),
            (0.5f + (TileSize - 1) * v) / TileSize));
        colors.Add(tint);
    }

    private bool Overlaps(Bounds room, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        Vector3 min = Vector3.Min(Vector3.Min(a, b), Vector3.Min(c, d));
        Vector3 max = Vector3.Max(Vector3.Max(a, b), Vector3.Max(c, d));
        if (!Intersects(room, min, max)) return false;
        if (interiors is not { Count: > 1 }) return true;
        for (int i = 0; i < interiors.Count; i++)
            if (Intersects(interiors[i], min, max)) return true;
        return false;
    }

    private static bool Intersects(Bounds room, Vector3 min, Vector3 max)
    {
        Vector3 roomMin = room.min;
        Vector3 roomMax = room.max;
        return max.x >= roomMin.x && min.x <= roomMax.x && max.y >= roomMin.y && min.y <= roomMax.y &&
            max.z >= roomMin.z && min.z <= roomMax.z;
    }

    private static Texture2D CreateTexture()
    {
        var pixels = new Color32[TileSize * TileSize * TileCount];
        for (int tile = 0; tile < TileCount; tile++)
        for (int row = 0; row < TileSize; row++)
        for (int column = 0; column < TileSize; column++)
        {
            float x = 2f * column / (TileSize - 1) - 1f;
            float y = 2f * row / (TileSize - 1) - 1f;
            int index = row * TileCount * TileSize + tile * TileSize + column;
            if (tile == FoamTile)
            {
                pixels[index] = RetreatFoamTexel(x, y);
                continue;
            }
            uint seed = 67u + (uint)tile * 131u;
            float curl = Noise(x * 2.1f, y * 2.4f, seed);
            float billows = Noise(x * 3.7f + curl * 0.8f, y * 2.7f, seed + 23u);
            float strands = Noise(x * 8.3f, y * 9.8f + curl * 1.4f, seed + 97u);
            float warpedY = y + 0.48f * (curl - 0.5f) + 0.12f * x;
            float radius = Mathf.Sqrt(0.74f * x * x + 1.48f * warpedY * warpedY);
            float envelope = (1f - Smooth(0.19f, 0.96f, radius)) *
                (1f - Smooth(0.79f, 1f, Mathf.Max(Mathf.Abs(x), Mathf.Abs(y))));
            float density = Smooth(0.25f, 0.79f, 0.75f * billows + 0.25f * strands);
            pixels[index] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * envelope * density));
        }
        var atlas = new Texture2D(TileSize * TileCount, TileSize, TextureFormat.RGBA32, true)
        {
            name = "Miller's Tide spray atlas",
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear
        };
        atlas.SetPixels32(pixels);
        atlas.Apply(true, true);
        return atlas;
    }

    private static Color32 RetreatFoamTexel(float x, float y)
    {
        float current = 0.19f * Mathf.Sin(5.1f * y) + 0.14f * (Noise(2.7f * x, 3.0f * y, 123u) - 0.5f);
        float width = Mathf.Lerp(0.28f, 0.11f, 0.5f * (y + 1f));
        float trunk = 1f - Smooth(0.06f, width, Mathf.Abs(x - current));
        float forkStart = Smooth(-0.83f, -0.24f, y);
        float left = 1f - Smooth(0.021f, 0.14f, Mathf.Abs(x - current + 0.41f * (y + 0.80f)));
        float right = 1f - Smooth(0.015f, 0.11f, Mathf.Abs(x - current - 0.37f * (y + 0.63f)));
        float forks = forkStart * (0.75f * left + 0.62f * right);
        float ends = 1f - Smooth(0.62f, 1f, Mathf.Abs(y));
        float bubbles = Mathf.Lerp(0.26f, 1f, Noise(13.5f * x, 7.7f * y, 193u));
        return new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * ends * bubbles * Mathf.Clamp01(trunk + forks)));
    }

    private static float Noise(float x, float y, uint seed)
    {
        int left = Mathf.FloorToInt(x);
        int bottom = Mathf.FloorToInt(y);
        float u = Smooth(0f, 1f, x - left);
        float v = Smooth(0f, 1f, y - bottom);
        float lower = Mathf.Lerp(TideWaveLook.Noise(left, bottom, seed), TideWaveLook.Noise(left + 1, bottom, seed), u);
        float upper = Mathf.Lerp(TideWaveLook.Noise(left, bottom + 1, seed), TideWaveLook.Noise(left + 1, bottom + 1, seed), u);
        return Mathf.Lerp(lower, upper, v);
    }

    private static float Smooth(float from, float to, float value)
    {
        float t = Mathf.InverseLerp(from, to, value);
        return t * t * (3f - 2f * t);
    }

    internal void Hide()
    {
        if (container.activeSelf)
            container.SetActive(false);
    }

    public void Dispose()
    {
        Object.Destroy(container);
        Object.Destroy(mesh);
        Object.Destroy(material);
        Object.Destroy(texture);
    }

    private readonly record struct View(Vector3 Eye, Vector3 Forward, Vector3 Right, Vector3 Up, float NearPlane,
        float CompressionStart, float CompressionSpan);
}
