using MillersTide;
using UnityEngine;
using Assets.Scripts;

namespace UnityEngine
{
    internal readonly record struct Vector4(float x, float y, float z, float w)
    {
        internal static Vector4 zero => default;
    }
}

namespace Assets.Scripts.GridSystem
{
    internal static class RoomController { internal static readonly object World = new(); }
}

namespace MillersTide
{
    internal static class TideSurfProfile { internal const float MaximumCrest = .8f; }
    internal sealed class TideUnderwaterView : UnityEngine.Object
    {
        internal Camera ViewCamera;
        internal float ClearWater, WaterDepth;
    }
    internal static class TideUnderwaterSurface
    {
        internal static object room;
        internal static object ViewRoom(Vector3 eye, object rooms, out Vector3 occupied)
        {
            occupied = eye;
            return room;
        }
    }
}

internal static class ComputeSkyChecks
{
    internal static void Run(Action<bool, string> check)
    {
        const string slot = "local.millerstide.sphere.compute/views/v2";
        var camera = new Camera { farClipPlane = 2700 };
        var sun = OrbitalSimulation.WorldSun = new Light { cookieSize = 17 };
        camera.transform.position = new Vector3(100, 22, -312);
        var water = new TideUnderwaterView { ClearWater = 1f, WaterDepth = 4, ViewCamera = camera };
        camera.component = water;
        using var sky = new TideSkyClouds();
        var requested = new List<int>();
        var mask = new Texture2D(192, 192, TextureFormat.RGBA32, false);
        var image = new Texture2D(512, 256, TextureFormat.RGBA32, false);
        bool ready = false;
        int level = 2, ends = 0;
        object Texture(int effect, int pass, int w, int h, float rate, int flags, Vector4[] args)
        {
            requested.Add(pass);
            bool cookie = pass == 22 || pass == 23;
            check(args.Length == 10 && args[0].y == 1 && args[1].x == 100 && args[1].w == 1, "Sky uniforms");
            check(cookie ? w == h && flags == 1 : w == 2 * h && flags == 2, "Sky color space, wrap and projection");
            check(effect == (pass < 23 ? pass - 15 : 8), "Sky pass effect mismatch");
            return ready ? (cookie ? mask : image) : null;
        }
        void Frame(float immersion = 0f)
        {
            camera.Finish();
            Graphics.Calls.Clear();
            requested.Clear();
            Time.frameCount++;
            Time.time++;
            TideGpu.Begin();
            sky.Draw(camera, 7, Vector3.up, default, 0f, immersion);
        }
        Frame();
        var native = Graphics.Calls.Single(d => d.Queue == 2982);
        check(sun.cookie != mask && sun.cookie != null, "Stock cloud cookie when provider absent");
        var provider = Tuple.Create<Func<int, int>, Func<int, int, int, int, float, int, Vector4[], object>, Action>(
            _ => level, Texture, () => ++ends);
        AppDomain.CurrentDomain.SetData(slot, provider);
        try
        {
            Frame();
            check(requested.Order().SequenceEqual(new[] { 20, 21, 22 }), "All sky textures requested");
            check(Graphics.Calls.Single(d => d.Queue == 2982).Points == native.Points && sun.cookie != mask,
                "CPU sky preserved during GPU warmup");
            ready = true;
            Frame();
            var volume = Graphics.Calls.Single(d => d.Queue == 2982);
            check(volume.Points != native.Points && Graphics.Calls.Single(d => d.Queue == 2951).Points == volume.Points,
                "Integrated sky replaces only the low deck and horizon");
            check(volume.Points.All(p => MathF.Abs(p.sqrMagnitude - 1) < 1e-5f), "Sky projection radius");
            check(sun.cookie == mask && sun.cookieSize == 800f, "Projected cloud coverage");
            new Camera().Finish();
            check(sun.cookie == mask, "Unrelated camera should not clear mask");
            camera.Finish();
            check(sun.cookie == null && sun.cookieSize == 17f, "Restore previous light");
            sun.cookie = image;
            Frame();
            check(!requested.Contains(22) && sun.cookie == image && sun.cookieSize == 17, "Preserve external cookie");
            sun.cookie = null;
            camera.transform.position = new Vector3(100, 14, -312);
            Frame(1);
            check(requested.Order().SequenceEqual(new[] { 23, 24 }) && sun.cookieSize == 28, "Diving effects");
            TideUnderwaterSurface.room = new object();
            Frame(1);
            check(!requested.Contains(23) && !requested.Contains(24), "No underwater sun rays in sealed rooms");
            TideUnderwaterSurface.room = null;
            water.ClearWater = 0;
            Frame(1);
            check(!requested.Contains(23) && !requested.Contains(24), "No underwater sun rays in opaque waves");
            level = 0;
            Frame();
            check(requested.Count == 0 && Graphics.Calls.Single(d => d.Queue == 2982).Points == native.Points,
                "Restore CPU sky on quality toggle");
            level = 2;
            Frame();
            sky.RestoreLighting();
            check(sun.cookie == null && sun.cookieSize == 17, "Interrupted frame cleanup");
        }
        finally
        {
            AppDomain.CurrentDomain.SetData(slot, null);
            TideGpu.End();
            camera.Finish();
        }
        Frame();
        check(ends == 1 && !requested.Any() && sun.cookie != mask, "Provider unload fallback");
    }
}
