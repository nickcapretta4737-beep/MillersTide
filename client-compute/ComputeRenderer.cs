using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace ComputeShaders;

// All Unity calls stay on the main thread. Only the optional mod creates a
// worker, and only when a globe actually asks for a lighting texture.
internal sealed class ComputeRenderer
{
    internal const string Standby = "Ready. Join a world to start.";
    private const int Width = 512, Height = 256;
    private readonly Action<string> report;
    private OrbitalLighting worker;
    private Color32[] pixels;
    private Texture2D texture;
    private float started;
    private bool pending, failed, stopped, showing;

    internal ComputeRenderer(Action<string> report) => this.report = report;

    internal static string UnsupportedReason()
    {
        if (Application.platform != RuntimePlatform.WindowsPlayer || !Environment.Is64BitProcess)
            return "Requires a 64-bit Windows client.";
        if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
            return "Requires Direct3D 11.";
        if (!SystemInfo.supportsComputeShaders || SystemInfo.graphicsShaderLevel < 50)
            return "Requires compute shaders and Shader Model 5.";
        return null;
    }

    internal bool IsPending() => pending;
    internal bool Showing => showing;

    internal Texture2D Poll(Vector3 sun, Vector3 view, float eclipse, float now)
    {
        if (failed || stopped) return null;
        try
        {
            if (worker == null)
            {
                worker = new OrbitalLighting();
                pixels = new Color32[Width * Height];
                report("Starting GPU lighting. Standard lighting is active.");
            }

            if (!pending) started = now;
            if (!worker.TryShade(pixels, Width, Height, sun, view, eclipse))
            {
                if (worker.Failed) return Fail(worker.Failure);
                pending = true;
                if (now - started < .2f) return texture;
                if (now - started > 5f) return Fail("The GPU took too long to respond.");
                if (showing)
                {
                    showing = false;
                    report("CPU lighting active. Waiting for the next GPU frame.");
                }
                return null;
            }

            pending = false;
            if (!texture)
            {
                texture = new Texture2D(Width, Height, TextureFormat.RGBA32, mipChain: false, linear: true)
                {
                    name = "Compute Shaders orbital lighting",
                    wrapModeU = TextureWrapMode.Repeat,
                    wrapModeV = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
            }
            texture.SetPixels32(pixels);
            texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            if (!showing)
            {
                showing = true;
                report("GPU active. Orbital lighting at 512 × 256.");
            }
            return texture;
        }
        catch (Exception ex) { return Fail(ex.Message); }
    }

    private Texture2D Fail(string reason)
    {
        failed = true;
        Release();
        report("CPU fallback. " + reason + " Toggle lighting off and on to retry.");
        return null;
    }

    internal void Stop()
    {
        stopped = true;
        Release();
    }

    internal void Release()
    {
        bool used = worker != null;
        pending = showing = false;
        try { worker?.Dispose(); }
        catch (Exception ex) { Debug.LogWarning("Compute Shaders lighting cleanup failed. " + ex.Message); }
        worker = null;
        pixels = null;
        if (texture) UnityEngine.Object.Destroy(texture);
        texture = null;
        if (used && !failed && !stopped) report(Standby);
    }
}
