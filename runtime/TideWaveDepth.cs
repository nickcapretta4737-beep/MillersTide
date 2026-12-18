using UnityEngine;
using UnityEngine.Rendering;

namespace MillersTide;

internal static class TideWaveDepth
{
    internal const float CompressionStart = 0.90f;
    internal const float CompressionLimit = 0.99f;
    internal const float DiskDistance = 0.90f;

    // A compressed crest can be farther from the camera than the sky sprites.
    // Draw the solid, depth-writing face after the cloud rim (2983) but before
    // lightning (2985) and the sea. Foreground geometry still wins the depth test.
    internal const int DiskQueue = (int)RenderQueue.Transparent - 20;
    internal const int SolidWaveQueue = (int)RenderQueue.Transparent - 16;
    internal const int SeaQueue = (int)RenderQueue.Transparent - 14;
    internal const int FallbackWaveQueue = (int)RenderQueue.Transparent - 5;

    internal static bool MayExceed(Bounds bounds, Vector3 eye, Vector3 view, float compressionStart)
    {
        Vector3 extents = bounds.extents;
        float furthest = Vector3.Dot(bounds.center - eye, view) +
            extents.x * Mathf.Abs(view.x) + extents.y * Mathf.Abs(view.y) + extents.z * Mathf.Abs(view.z);
        return furthest > compressionStart;
    }

    // Eye and forward are in the same coordinate space as the mesh, with view normalized.
    internal static bool Project(Vector3[] source, Vector3[] destination, Vector3 eye, Vector3 view,
        float compressionStart, float maxDepth)
    {
        float span = maxDepth - compressionStart;
        if (!(compressionStart > 0f) || !(span > 0f))
            return false;

        bool changed = false;
        for (int i = 0; i < source.Length; i++)
        {
            Vector3 point = source[i];
            Vector3 ray = point - eye;
            float depth = Vector3.Dot(ray, view);
            if (depth > compressionStart)
            {
                // Smoothly fit remote vertices before the far plane without changing their view rays.
                point = CompressRay(eye, ray, depth, compressionStart, span);
                changed = true;
            }
            destination[i] = point;
        }
        return changed;
    }

    internal static Vector3 CompressRay(Vector3 eye, Vector3 ray, float depth, float start, float span)
    {
        float beyond = depth - start;
        float compressedDepth = start + span * (beyond / (beyond + span));
        return eye + ray * (compressedDepth / depth);
    }
}
