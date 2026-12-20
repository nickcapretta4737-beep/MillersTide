using System;
using System.IO;
using UnityEngine;

namespace MillersTide;

// tools/DestinationSurfaces.mjs bakes the spherical fields offline. The caller
// owns each returned texture and can reuse it across visits to the same body.
internal static class TideDestinationSurface
{
    internal static Texture2D Create(string kind)
    {
        if (kind is not ("Mann" or "Edmunds" or "Saturn" or "Wormhole"))
            throw new ArgumentOutOfRangeException(nameof(kind));
        string root = Path.GetDirectoryName(typeof(TideDestinationSurface).Assembly.Location);
        var bytes = File.ReadAllBytes(Path.Combine(root, "GameData/Worlds/MillerTide/Textures", "Orbit" + kind + ".png"));
        var surface = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true, linear: false);
        try
        {
            if (!ImageConversion.LoadImage(surface, bytes, markNonReadable: true))
                throw new InvalidDataException($"Cannot read the orbital texture for {kind}.");
            surface.name = "Miller's Tide orbit " + kind;
            surface.wrapModeU = TextureWrapMode.Repeat;
            surface.wrapModeV = TextureWrapMode.Clamp;
            surface.filterMode = FilterMode.Trilinear;
            surface.anisoLevel = 4;
            return surface;
        }
        catch
        {
            UnityEngine.Object.Destroy(surface);
            throw;
        }
    }
}
