using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using UnityEngine;

namespace ComputeShaders;

// Main thread owns all Unity objects. Queued jobs are immutable until the
// worker publishes Done. Busy slots skip requests instead of building a backlog.
internal sealed class EffectRuntime : IDisposable
{
    private sealed class Slot
    {
        internal int Pass, Quality, Width, Height, Flags, UploadedMask;
        internal float Next, Started, Uploaded = -100f, LastUse;
        internal Vector4[] Inputs;
        internal byte[] Pixels;
        internal uint[] Records;
        internal Texture2D Texture;
        internal volatile bool Done;
        internal bool Busy, Disabled;
        internal string Failure;
        internal double KernelMs;

        internal void Clear()
        {
            if (Texture) UnityEngine.Object.Destroy(Texture);
            Texture = null;
            Records = null;
        }

        internal void Upload()
        {
            if ((Flags & 8) != 0)
            {
                Records ??= new uint[Width * Height];
                Buffer.BlockCopy(Pixels, 0, Records, 0, Pixels.Length);
                return;
            }
            bool mip = Pass is 10 or 11 or 13;
            if (!Texture)
                Texture = new Texture2D(Width, Height, TextureFormat.RGBA32, mip, (Flags & 1) != 0)
                {
                    name = "Compute Shaders " + Pass,
                    anisoLevel = mip ? (Quality == 3 ? 8 : 4) : 1,
                    wrapModeU = (Flags & 2) != 0 ? TextureWrapMode.Repeat : TextureWrapMode.Clamp,
                    wrapModeV = (Flags & 4) != 0 ? TextureWrapMode.Repeat : TextureWrapMode.Clamp,
                    filterMode = mip ? FilterMode.Trilinear : FilterMode.Bilinear
                };
            Texture.SetPixelData(Pixels, 0);
            Texture.Apply(mip, false);
        }
    }

    private readonly Slot[] slots = new Slot[41];
    private readonly Queue<Slot> queue = new(16);
    private Thread worker;
    private volatile string fatal;
    private volatile bool closed;
    private bool reported;
    private double kernelTotal;
    private int completed, timed, transfers;

    internal object Request(int effect, int quality, int pass, int width, int height, float hz, int flags, Vector4[] args)
    {
        if (closed || quality < 1 || quality > 3 || args == null || args.Length > 64 ||
            width < 1 || height < 1 || width > 1024 || height > 1024 || !(hz > 0 && hz <= 60) ||
            pass is not (10 or 11 or 12 or 13 or 20 or 21 or 22 or 23 or 24 or 30 or 31 or 40) ||
            ((flags & 8) != 0) != (pass == 30 || pass == 31)) return null;
        if (fatal != null)
        {
            if (!reported) Debug.LogWarning("Compute Shaders fell back to standard graphics. " + fatal);
            reported = true;
            return null;
        }
        float now = Time.unscaledTime;
        Slot slot = slots[pass];
        if (slot != null && slot.Disabled) return null;
        if (slot != null && slot.Busy && !slot.Done && now - slot.Started > 5f)
            return Disable(slot,"GPU timeout");
        if (slot == null || slot.Width != width || slot.Height != height || slot.Quality != quality ||
            slot.Flags != flags || slot.Inputs.Length != args.Length)
        {
            // Let any prior writer finish before replacing the slot.
            if (slot != null && slot.Busy && !slot.Done) return null;
            slot?.Clear();
            slots[pass] = slot = new Slot { Pass = pass, Width = width, Height = height, Flags = flags,
                Quality = quality, Pixels = new byte[width * height * 4], Inputs = new Vector4[args.Length] };
        }

        bool returning = now - slot.LastUse > .55f;
        slot.LastUse = now;
        if (returning) slot.Uploaded = -100f;
        if (slot.Busy && slot.Done)
        {
            slot.Busy = false;
            if (slot.Failure != null) return Disable(slot,slot.Failure);
            if (now - slot.Started < .55f)
            {
                try { slot.Upload(); }
                catch (Exception e) { return Disable(slot,e.Message); }
                // The next job can be queued below while this result is still
                // displayed. Count the effect flags from the completed job.
                slot.UploadedMask = pass == 12 && slot.Inputs.Length >= 6
                    ? (slot.Inputs[5].x > 0 ? 1 << 3 : 0) | (slot.Inputs[5].y > 0 ? 1 << 4 : 0)
                    : 1 << effect;
                slot.Uploaded = now;
                completed++;
                transfers += slot.Pixels.Length;
                if (slot.KernelMs >= 0) { timed++; kernelTotal += slot.KernelMs; }
            }
        }
        if (!slot.Busy && now >= slot.Next)
        {
            Array.Copy(args,slot.Inputs,args.Length);
            slot.Started = now;
            slot.Next = now + 1f / hz;
            slot.Busy = true;
            slot.Done = false;
            lock (queue)
            {
                if (worker == null)
                {
                    worker = new Thread(Loop) { IsBackground = true, Name = "Compute Shaders visuals" };
                    worker.Start();
                }
                queue.Enqueue(slot);
                Monitor.Pulse(queue);
            }
        }
        if (now - slot.Uploaded > .55f) return null;
        return (flags & 8) != 0 ? (object)slot.Records : slot.Texture;
    }

    private static object Disable(Slot slot, string reason)
    {
        slot.Disabled = true;
        slot.Clear();
        Debug.LogWarning($"Compute Shaders pass {slot.Pass} disabled. {reason}");
        return null;
    }

    private void Loop()
    {
        try
        {
            using var gpu = new ComputeDevice();
            gpu.Open(1);
            while (true)
            {
                Slot slot;
                lock (queue)
                {
                    while (!closed && queue.Count == 0) Monitor.Wait(queue);
                    if (closed) return;
                    slot = queue.Dequeue();
                }
                try
                {
                    slot.KernelMs = gpu.Run(slot.Pass, slot.Quality, slot.Width, slot.Height, slot.Inputs, slot.Pixels);
                }
                catch (Exception error) { slot.Failure = error.Message; }
                finally { slot.Done = true; }
            }
        }
        catch (Exception error) { fatal = error.Message; }
    }

    internal void ResetMetrics()
    {
        completed = timed = transfers = 0;
        kernelTotal = 0;
    }

    internal string Summary(float now, float elapsed, string[] names, out int count, out bool fallback)
    {
        int mask = 0, failed = 0;
        foreach (Slot slot in slots)
        {
            if (slot == null) continue;
            if (slot.Disabled) { failed++; continue; }
            if (now - slot.LastUse <= .35f && now - slot.Uploaded <= .55f) mask |= slot.UploadedMask;
        }
        count = 0;
        string failure = fatal;
        fallback = failure != null || (mask == 0 && failed > 0);
        if (mask == 0 || failure != null)
        {
            if (elapsed > 0f) ResetMetrics();
            if (failure != null) return "Standard graphics • " + failure;
            return failed > 0 ? $"Standard graphics • {failed} failed passes" : "Waiting for a visible effect";
        }
        var text = new StringBuilder();
        // A settings panel opened between samples can show live effects
        // immediately without consuming the monitor's timing counters.
        if (elapsed > 0f)
        {
            text.Append(timed > 0 ? $"{kernelTotal/timed:F3} ms GPU/dispatch" : "GPU time unavailable");
            text.Append(" • ").AppendLine($"{completed / elapsed:F0} uploads/s  {transfers / elapsed / 1048576f:F1} MiB/s");
            ResetMetrics();
        }
        for (int i = 1; i < names.Length; ++i)
            if ((mask & (1 << i)) != 0)
            {
                if (count > 0) text.Append(count % 3 == 0 ? "\n" : " • ");
                text.Append(names[i]);
                count++;
            }
        if (failed > 0) text.Append($"\n{failed} failed passes • standard fallback");
        return text.ToString();
    }

    public void Dispose()
    {
        lock (queue)
        {
            closed = true;
            queue.Clear();
            Monitor.Pulse(queue);
        }
        foreach (Slot slot in slots) slot?.Clear();
    }
}
