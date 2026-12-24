using System;
using UnityEngine;
using Link = System.Tuple<System.Func<int, int>, System.Func<int, int, int, int, float, int, UnityEngine.Vector4[], object>, System.Action>;

namespace MillersTide;

// Only CLR and Unity types cross this boundary. With no provider, every
// call returns the original rendering path without loading another assembly.
internal static class TideGpu
{
    private const string Slot = "local.millerstide.sphere.compute/views/v2";
    private static Link active, rejected;
    private static float next;
    private static int lastFrame = -1;
    private static readonly int[] levels = new int[12];
    internal static bool Connected => active != null;
    internal static bool ReceivedOutput { get; private set; }

    internal static void Begin()
    {
        if (Time.frameCount == lastFrame) return;
        lastFrame = Time.frameCount;
        ReceivedOutput = false;
        if (active == null && Time.unscaledTime < next) return;
        var found = AppDomain.CurrentDomain.GetData(Slot) as Link;
        if (found == null || ReferenceEquals(found, rejected))
        {
            End();
            next = Time.unscaledTime + .5f;
            return;
        }
        if (!ReferenceEquals(active, found)) End();
        active = found;
        try
        {
            for (int i = 1; i < levels.Length; ++i) levels[i] = active.Item1(i);
        }
        catch (Exception e) { Fail(e); }
    }

    internal static int Level(int effect) => (uint)effect < (uint)levels.Length ? levels[effect] : 0;

    internal static Texture2D Texture(int effect, int pass, int w, int h, float hz, bool linear, bool wrapU, bool wrapV, Vector4[] args) =>
        Call(effect, pass, w, h, hz, (linear ? 1 : 0) | (wrapU ? 2 : 0) | (wrapV ? 4 : 0), args) as Texture2D;

    internal static uint[] Data(int effect, int pass, int w, int h, float hz, Vector4[] args) =>
        Call(effect, pass, w, h, hz, 8, args) as uint[];

    private static object Call(int effect, int pass, int w, int h, float hz, int flags, Vector4[] args)
    {
        if (active == null || Level(effect) == 0) return null;
        try
        {
            object result = active.Item2(effect, pass, w, h, hz, flags, args);
            ReceivedOutput |= (flags & 8) != 0 ? result is uint[] : result is Texture2D;
            return result;
        }
        catch (Exception e) { Fail(e); return null; }
    }

    private static void Fail(Exception e)
    {
        rejected = active;
        End();
        Debug.LogWarning("Optional graphics disabled. " + e);
    }

    internal static void LeaveWorld()
    {
        // Quarantine only for this session. The add-on can stay loaded
        // between worlds, including reconnects to the same server.
        End();
        rejected = null;
        ReceivedOutput = false;
        next = 0;
    }

    internal static void End()
    {
        var link = active;
        active = null;
        if (link == null) return;
        Array.Clear(levels, 0, levels.Length);
        try { link.Item3(); }
        catch (Exception e) { Debug.LogWarning("Optional graphics cleanup failed. " + e.Message); }
    }
}
