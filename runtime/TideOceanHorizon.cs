using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MillersTide;

internal sealed class TideOceanHorizon
{
    internal const float StartHeight = 54f;
    internal const float SurfaceExtent = 2400f;
    private const float FullHeight = 105f;
    private const float CurvatureStart = 4200f;
    private const float VirtualRadius = 36000f;
    private const float SurfaceClearance = 0.20f;
    private const int Segments = 64;
    private const int InteriorRings = 7;
    private const int CurvedRings = 6;
    private const int HorizonRings = InteriorRings + CurvedRings;
    private const int Rows = HorizonRings + 2;
    private const float OpenHorizonOpacity = 0.55f;
    private static readonly Color DayWater = new(0.104f, 0.235f, 0.335f, 1f);
    private static readonly Color TwilightWater = new(0.062f, 0.125f, 0.201f, 1f);
    private static readonly Color DayHaze = new(0.39f, 0.58f, 0.70f, 1f);
    private static readonly Color TwilightHaze = new(0.10f, 0.16f, 0.25f, 1f);
    private static readonly Color NightHaze = new(0.045f, 0.079f, 0.137f, 1f);

    private readonly Vector2[] bearings = new Vector2[Segments];
    private readonly Vector3[] positions = new Vector3[Rows * Segments];
    private readonly Color[] colors = new Color[Rows * Segments];
    private readonly float[] straightRadii = new float[InteriorRings];
    private bool ready;
    private bool hasFrame;
    private Vector3 lastDirection;
    private Vector3 lastEye;
    private float lastFar;
    private float lastNear;
    private TideOceanReflection lastReflection;
    private float lastRoomRadius;
    private bool lastPerspective;

    internal static bool IsInFlightRange(float cameraHeight, float seaLevel, float gravityLimit) =>
        cameraHeight - seaLevel > StartHeight && cameraHeight < gravityLimit + 160f;

    internal bool Update(Mesh mesh, Camera camera, float seaLevel, in TideOceanReflection reflection, float roomRadius)
    {
        Vector3 position = camera.transform.position;
        Vector3 eye = new(position.x, position.y - seaLevel, position.z);
        Vector3 direction = camera.transform.forward;
        float far = camera.farClipPlane;
        float near = camera.nearClipPlane;
        bool perspective = !camera.orthographic && !camera.stereoEnabled;
        if (!(eye.y > StartHeight) || !(far > near) || !float.IsFinite(far))
            return false;
        if (hasFrame && eye.Equals(lastEye) && (!perspective || direction.Equals(lastDirection)) && far == lastFar &&
            near == lastNear && lastReflection.MatchesHorizon(reflection) && lastRoomRadius == roomRadius &&
            perspective == lastPerspective)
            return true;

        float blend = TideOceanPattern.Smooth(StartHeight, FullHeight, eye.y);
        float visibleReach = Mathf.Sqrt(Mathf.Max(0f, far * far * 0.86f * 0.86f - eye.y * eye.y));
        float insideEdge = Mathf.Max(roomRadius, Mathf.Clamp(0.22f * visibleReach, 0f, 440f));
        float outsideEdge = Mathf.Max(insideEdge + 60f, Mathf.Min(0.62f * visibleReach, 1350f));
        float bend = Mathf.Max(CurvatureStart, roomRadius + 128f);
        float tangent = Mathf.Sqrt(bend * bend + 2f * VirtualRadius * (eye.y - SurfaceClearance));
        float skyFadeStart = Mathf.Lerp(bend, tangent, 0.65f);
        float tangentHeight = HorizonHeight(tangent, bend);
        float hazeHeight = eye.y + 0.009f * tangent;
        float compressionStart = perspective ? Mathf.Max(near, far * 0.86f) : far;
        float compressionSpan = far * 0.986f - compressionStart;
        var localEye = new Vector3(0f, eye.y, 0f);
        Color water = Color.Lerp(Color.Lerp(TwilightWater, DayWater, reflection.Daylight), TideOceanReflection.NightWater, reflection.Night);
        Color haze = Color.Lerp(Color.Lerp(TwilightHaze, DayHaze, reflection.Daylight), NightHaze, reflection.Night);
        bool linearColor = QualitySettings.activeColorSpace == ColorSpace.Linear;

        if (!ready)
        {
            for (int i = 0; i < Segments; i++)
            {
                float angle = i * (2f * Mathf.PI / Segments);
                bearings[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            }
        }

        straightRadii[0] = insideEdge;
        straightRadii[1] = Mathf.Lerp(insideEdge, outsideEdge, 0.3f);
        straightRadii[2] = Mathf.Lerp(insideEdge, outsideEdge, 0.7f);
        straightRadii[3] = outsideEdge;
        straightRadii[4] = Mathf.Lerp(outsideEdge, bend, 0.36f);
        straightRadii[5] = Mathf.Lerp(outsideEdge, bend, 0.70f);
        straightRadii[6] = bend;
        for (int row = 0; row < Rows; row++)
        {
            bool atmosphericRing = row >= HorizonRings;
            float aboveTangent = atmosphericRing ? (row - HorizonRings + 1f) * 0.5f : 0f;
            float radius = row < InteriorRings ? straightRadii[row] :
                Mathf.Lerp(bend, tangent, Mathf.Min(1f, (row - InteriorRings + 1f) / CurvedRings));
            float height = atmosphericRing ? Mathf.Lerp(tangentHeight, hazeHeight, aboveTangent) : HorizonHeight(radius, bend);
            float nearBlend = TideOceanPattern.Smooth(insideEdge, outsideEdge, radius);
            float opacity = atmosphericRing ? OpenHorizonOpacity * (1f - aboveTangent) * (1f - aboveTangent) :
                Mathf.Lerp(blend, 1f, nearBlend) * nearBlend *
                Mathf.Lerp(1f, OpenHorizonOpacity, TideOceanPattern.Smooth(skyFadeStart, tangent, radius));
            float mist = TideOceanPattern.Smooth(outsideEdge, tangent, radius);
            for (int segment = 0; segment < Segments; segment++)
            {
                int index = row * Segments + segment;
                Vector2 bearing = bearings[segment];
                var point = new Vector3(radius * bearing.x, height, radius * bearing.y);
                Vector3 ray = point - localEye;
                float depth = Vector3.Dot(ray, direction);
                positions[index] = compressionSpan > 0f && depth > compressionStart
                    ? TideWaveDepth.CompressRay(localEye, ray, depth, compressionStart, compressionSpan) : point;

                // Broad stationary currents give the aerial ocean texture without a repeating strip pattern.
                float worldX = point.x + eye.x;
                float worldZ = point.z + eye.z;
                float current = Mathf.Sin(worldX * 0.0061f + worldZ * 0.0039f) *
                    Mathf.Sin(worldZ * 0.0072f - worldX * 0.0015f);
                Color color = Color.Lerp(water * (1f + current * 0.105f), haze, mist);
                if (linearColor)
                    color = color.linear;
                color.a = opacity;
                colors[index] = color;
            }
        }

        mesh.SetVertices(positions, 0, positions.Length, MeshUpdateFlags.DontRecalculateBounds);
        mesh.SetColors(colors);
        if (!ready)
        {
            mesh.uv = new Vector2[positions.Length];
            var indices = new List<int>((Rows - 1) * Segments * 6);
            for (int row = 0; row < Rows - 1; row++)
            for (int i = 0; i < Segments; i++)
            {
                int a = row * Segments + i;
                int b = row * Segments + (i + 1) % Segments;
                indices.Add(a);
                indices.Add(a + Segments);
                indices.Add(b);
                indices.Add(b);
                indices.Add(a + Segments);
                indices.Add(b + Segments);
            }
            mesh.SetTriangles(indices, 0, calculateBounds: false);
            ready = true;
        }
        // Compressed vertices move toward the camera and may be higher than the unprojected surface.
        mesh.bounds = new Bounds(new Vector3(0f, (tangentHeight + hazeHeight) * 0.5f, 0f),
            new Vector3(tangent * 2f, hazeHeight - tangentHeight, tangent * 2f));
        lastEye = eye;
        lastDirection = direction;
        lastFar = far;
        lastNear = near;
        lastReflection = reflection;
        lastRoomRadius = roomRadius;
        lastPerspective = perspective;
        hasFrame = true;
        return true;
    }

    private static float HorizonHeight(float distance, float bend)
    {
        float drop = Mathf.Max(0f, distance - bend);
        return SurfaceClearance - drop * drop / (2f * VirtualRadius);
    }
}
