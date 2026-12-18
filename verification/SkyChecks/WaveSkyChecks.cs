using MillersTide;
using UnityEngine;

internal static class WaveSkyChecks
{
    internal static void Run(Draw[] sunset, Action<bool, string> check)
    {
        // Recreate the depth inversion on both horizons, including a disk near
        // the edge of the screen. The disk's sprite does not write depth.
        foreach (float sign in new[] { -1f, 1f })
        foreach (float far in new[] { 500f, 1000f, 2400f })
        foreach (float yaw in new[] { 0f, 0.5f })
        {
            var eye = new Vector3(0, 24, 0);
            var ray = new Vector3(sign, 0.012f, 0).normalized;
            var view = new Vector3(sign * MathF.Cos(yaw), 0, MathF.Sin(yaw));
            float diskDepth = Vector3.Dot(ray, view) * Mathf.Lerp(0.1f, far, TideWaveDepth.DiskDistance);
            var points = new[] { eye + ray * 30, eye + ray * 3100 };
            var output = new Vector3[2];
            bool projected = TideWaveDepth.Project(points, output, eye, view,
                far * TideWaveDepth.CompressionStart, far * TideWaveDepth.CompressionLimit);
            float depth = Vector3.Dot(output[1] - eye, view);
            check(projected && diskDepth < depth && depth < far && points[0] == output[0],
                "The low disk must be nearer than this distant crest, and local points must stay put");
            check(Vector3.Dot((output[1] - eye).normalized, ray) > 0.99999f,
                "Depth compression must preserve the crest silhouette");
        }

        int skyEnd = Math.Max(TideWaveDepth.DiskQueue, sunset.Max(layer => layer.Queue));
        check(skyEnd < TideWaveDepth.SolidWaveQueue && TideWaveDepth.SolidWaveQueue < 2985 &&
            TideWaveDepth.SolidWaveQueue < TideWaveDepth.SeaQueue,
            "Distant solid water must cover the disk and clouds before lightning and sea effects");
        check(skyEnd < TideWaveDepth.FallbackWaveQueue && TideWaveDepth.FallbackWaveQueue < 2999,
            "Fallback water must cover the sky before the window pass");
    }
}
