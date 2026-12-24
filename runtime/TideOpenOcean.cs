using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using UnityEngine;

namespace MillersTide;

// Room membership and the exact waterline are checked by every caller. Only
// reuse the terrain route briefly, so a gate or a dig can change the result.
// Physics, rendering and atmosphere workers must not share a traversal.
internal sealed class TideOpenOcean
{
    private const int SampleFrames = 4;
    private const int MaximumOrigins = 4096;
    [ThreadStatic] private static TideOpenOcean current;
    private readonly WeakReference<GridController> owner = new(null);
    private readonly TideSeaAccess routes = new();
    // An interrupted search cannot mark the whole tunnel dry. Remember the
    // answer only at this origin to avoid repeating it for each body probe.
    private readonly Dictionary<Grid3, bool> origins = new();
    private int firstFrame;

    internal static bool Connected(GridController world, WorldGrid grid)
    {
        if (world == null) return false;
        var cache = current ??= new TideOpenOcean();
        int frame = GameManager.FixedUpdateFrame;
        if (cache.origins.Count >= MaximumOrigins || unchecked((uint)(frame - cache.firstFrame)) >= SampleFrames ||
            !cache.owner.TryGetTarget(out var previous) || !ReferenceEquals(previous, world))
        {
            cache.owner.SetTarget(world);
            cache.origins.Clear();
            cache.routes.BeginSample();
            cache.firstFrame = frame;
        }
        if (cache.origins.TryGetValue(grid.Value, out bool connected)) return connected;
        return cache.origins[grid.Value] = cache.routes.ReachesSea(world, grid.Value);
    }

    // A swell can reach a swimmer or a pane in the cell immediately above
    // the mean surface. Test the water beneath that swell, not the air above.
    internal static bool HasSurface(GridController world, WorldGrid grid, float sea)
    {
        if (grid.Value.y * .1f - 1f >= sea)
            grid = new WorldGrid(new Vector3(grid.Value.x * .1f, sea - .01f, grid.Value.z * .1f));
        return Connected(world, grid);
    }
}
