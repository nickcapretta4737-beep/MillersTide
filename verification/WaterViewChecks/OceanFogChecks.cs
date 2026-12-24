using System.Reflection;
using MillersTide;
using UnityEngine;

namespace MillersTide;

internal static class TideDaylightLighting
{
    internal static float WaterImmersion;
}

// FogOpeningChecks exercises the actual face geometry and depth attenuation.
// Here record the parameters sent to that renderer by the weather camera.
internal sealed class TideFogOpenings : IDisposable
{
    internal static int Draws;
    internal static (Camera Camera, int Layer, Color Tint, float Density, float Start, float End) Last;
    internal void Draw(Camera camera, int layer, Color tint, float density, float start, float end)
    {
        Draws++;
        Last = (camera, layer, tint, density, start, end);
    }
    public void Dispose() { }
}

internal static class OceanFogChecks
{
    internal static void Run()
    {
        static void Require(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
        }
        const int seed = 41;
        static TideWeatherFront At(double t) => TideWeatherFront.At(t, seed, t - 600, 1200 - t, 1200);
        int start = Enumerable.Range(600, 600).First(t => At(t).FogActive);
        var camera = new Camera { depthTextureMode = DepthTextureMode.DepthNormals };
        TideOceanFog fog = null;
        Shader.Missing = Shader.Unsupported = null;
        void Draw(double elapsed, bool indoors = false, float y = 2f, bool surfaceAir = true)
        {
            TideWeatherFront.Current = At(start + elapsed);
            camera.transform.position = new Vector3(0, TideSchedule.SeaLevel + y, 0);
            TideOceanFog.UpdateView(ref fog, camera, surfaceAir, indoors, 7, 0.8f);
        }
        Draw(-1);
        Require(!fog, "Visibility changed before the fog warning ended");
        Draw(11);
        var material = Material.Created.Last();
        Require(fog.enabled && material["_DepthLevel"] == 0.5f, "Fog did not roll in gradually");
        Draw(22);
        Require(material["_DepthLevel"] == 1f && material["_Far"] * camera.farClipPlane is >= 13 and <= 23 &&
            material["_Near"] * camera.farClipPlane > 2f, "Unexpected bank visibility");
        Graphics.Calls.Clear();
        typeof(TideOceanFog).GetMethod("OnRenderImage", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(fog, [new RenderTexture(), new RenderTexture()]);
        Require(Graphics.Calls.Single().Effect == material && camera.depthTextureMode == DepthTextureMode.DepthNormals,
            "Fog render leaked the camera's depth request");
        Draw(22, indoors: true);
        var pane = TideFogOpenings.Last;
        Require(!fog.enabled && TideFogOpenings.Draws == 1 && pane.Camera == camera && pane.Layer == 7,
            "Looking out from shelter must draw exterior fog only");
        Require(pane.Tint == material.LastColor && pane.Density == material["_DepthLevel"] &&
            Math.Abs(pane.Start - material["_Near"] * camera.farClipPlane) < 0.001f &&
            Math.Abs(pane.End - material["_Far"] * camera.farClipPlane) < 0.001f,
            "Fog bank changed color, density or range at the door");
        Draw(23);
        Require(fog.enabled && TideFogOpenings.Draws == 1, "Opening door rendered both passes");
        Draw(24, indoors: true);
        Require(!fog.enabled && TideFogOpenings.Draws == 2 && camera.depthTextureMode == DepthTextureMode.DepthNormals,
            "Room entry leaked the outdoor pass or left the window clear");
        Draw(24, indoors: true, surfaceAir: false);
        Require(!fog.enabled && TideFogOpenings.Draws == 2, "Closed cabin or submerged camera received fog");
        Draw(25, y: 64);
        Require(!fog.enabled, "High-altitude observer inside fog");
        Draw(26, y: 41);
        Require(fog.enabled && material["_DepthLevel"] == 0.5f, "Missing vertical falloff");
        TideDaylightLighting.WaterImmersion = 0.2f;
        Draw(27);
        Draw(27, indoors: true);
        Require(!fog.enabled && TideFogOpenings.Draws == 2, "Fog overlapped underwater transition");
        TideDaylightLighting.WaterImmersion = 0f;
        camera.orthographic = true;
        Draw(28);
        Draw(28, indoors: true);
        Require(!fog.enabled && TideFogOpenings.Draws == 2, "Orthographic camera drew fog");
        camera.orthographic = false;
        camera.depthTextureMode = DepthTextureMode.Depth;
        Draw(169);
        Require(fog.enabled && material["_DepthLevel"] == 0.5f, "Missing clearing fade");
        Draw(169, indoors: true);
        Require(!fog.enabled && TideFogOpenings.Draws == 3 && TideFogOpenings.Last.Density == 0.5f,
            "Fog did not fade through the window");
        Draw(180);
        Require(fog == null && TideFogOpenings.Draws == 3 && camera.depthTextureMode == DepthTextureMode.Depth,
            "Fog altered external depth settings after clearing");
        Draw(30, indoors: true);
        Require(fog && !fog.enabled && TideFogOpenings.Draws == 4, "A bank starting inside needed an outdoor visit");
        TideOceanFog.Release(ref fog);
        Console.WriteLine("PASS ocean fog depth, exterior openings, doorway changes, altitude, submersion, fade and camera cleanup.");
    }
}
