using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;

[assembly: AssemblyVersion("0.2.0.0")]
[assembly: AssemblyTitle("Compute Shaders")]

namespace ComputeShaders;

// All D3D work, including startup, readback and disposal, stays on one private
// thread. The caller owns the Unity texture and never lends us its array.
public sealed class OrbitalLighting : IDisposable
{
    private readonly object gate = new();
    private readonly int driver;
    private Thread worker;
    private bool closed, pending, busy;
    private Lighting requested, running, completed;
    private byte[] ready;
    private volatile string failure;

    public bool Failed => failure != null;
    public string Failure => failure;

    public OrbitalLighting() : this(1) { } // D3D_DRIVER_TYPE_HARDWARE
    internal OrbitalLighting(int driver) => this.driver = driver; // WARP for offline checks

    // Poll using the same values until true. A changed request supersedes the
    // queued work. False always leaves the destination untouched.
    public bool TryShade(Color32[] pixels, int width, int height, Vector3 sun, Vector3 view, float eclipse)
    {
        if (width < 1 || width > 2048 || height < 1 || height > 1024 ||
            pixels == null || pixels.Length != width * height ||
            !float.IsFinite(eclipse) || !(sun.sqrMagnitude <= 1.01f) || !(view.sqrMagnitude <= 1.01f))
            return false;

        var request = new Lighting(width, height, sun, view, Math.Min(1f, Math.Max(0f, eclipse)));
        lock (gate)
        {
            if (closed || Failed)
                return false;
            if (ready != null && request.Matches(completed))
            {
                pending = false;
                ready.AsSpan().CopyTo(MemoryMarshal.AsBytes(pixels.AsSpan()));
                return true;
            }
            requested = request;
            pending = !busy || !request.Matches(running);
            if (worker == null)
            {
                if (Environment.OSVersion.Platform != PlatformID.Win32NT || !Environment.Is64BitProcess ||
                    !BitConverter.IsLittleEndian || Marshal.SizeOf<Color32>() != 4 || Marshal.SizeOf<Lighting>() != 48)
                {
                    failure = "Unsupported platform or lighting buffer layout.";
                    return false;
                }
                worker = new Thread(Work) { IsBackground = true, Name = "Sphere orbital lighting" };
                worker.Start();
            }
            if (pending)
                Monitor.Pulse(gate);
            return false;
        }
    }

    private void Work()
    {
        try
        {
            using var gpu = new ComputeDevice();
            gpu.Open(driver);
            byte[] buffer = null;
            while (true)
            {
                lock (gate)
                {
                    while (!closed && !pending)
                        Monitor.Wait(gate);
                    if (closed)
                        return;
                    running = requested;
                    pending = false;
                    busy = true;
                }

                int length = running.Width * running.Height * 4;
                if (buffer == null || buffer.Length != length)
                    buffer = new byte[length];
                gpu.Render(running, buffer);

                lock (gate)
                {
                    if (closed)
                        return;
                    (ready, buffer) = (buffer, ready);
                    completed = running;
                    busy = false;
                }
            }
        }
        catch (Exception error)
        {
            // Let the client keep its CPU map for this session on device loss.
            failure = error.Message;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            closed = true;
            ready = null;
            Monitor.Pulse(gate);
        }
    }
}

// Three 16-byte constant registers, in the same order as OrbitalLighting.hlsl.
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal readonly struct Lighting
{
    private readonly Vector3 sun;
    private readonly float intensity;
    private readonly Vector3 view;
    internal readonly int Width;
    private readonly Vector3 reflection;
    internal readonly int Height;

    internal Lighting(int width, int height, Vector3 sun, Vector3 view, float eclipse)
    {
        Width = width;
        Height = height;
        this.sun = sun;
        this.view = view;
        intensity = sun.sqrMagnitude > 0.5f ? 1f - 0.87f * eclipse : 0f;
        Vector3 half = sun + view;
        float length = half.sqrMagnitude;
        reflection = length > 0.00001f ? half / (float)Math.Sqrt(length) : Vector3.zero;
    }

    internal bool Matches(Lighting other) => Width == other.Width && Height == other.Height &&
        intensity == other.intensity && sun.Equals(other.sun) && view.Equals(other.view);
}
