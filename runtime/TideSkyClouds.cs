using System;
using System.IO;
using Assets.Scripts;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

internal sealed partial class TideSkyClouds : IDisposable
{
    partial void DrawComputeSky(Camera camera, int layer, Vector3 sun, Vector3 strikePoint, float flash,
        float immersion, float space, float flightFade, float night,
        ref bool atmosphere, ref bool banks, ref bool cookie);
    partial void RestoreComputeLight();
    partial void DisposeComputeSky();

    private const string CloudAsset = "GameData/Worlds/MillerTide/Textures/SkyClouds.png";
    private const string CirrusAsset = "GameData/Worlds/MillerTide/Textures/SkyCirrus.png";
    private const int Segments = 36;
    private const float MaximumReach = 4700f;
    private const float LowerTile = 2800f;
    private const float UpperTile = 4100f;
    private const float UvUploadThreshold = 0.00030f;
    private const float TwilightTop = 0.70f;
    private const float HazeTop = 0.42f;
    private static readonly float[] Rings = { 0.032f, 0.076f, 0.14f, 0.23f, 0.36f, 0.53f, 0.72f, 0.89f, 1f };
    private static readonly Vector3[] Surface = CreateSurface();
    private static readonly Vector3[] SkyRays = CreateSkyRays();
    private static readonly int[] Triangles = CreateTriangles();
    private static readonly int TwilightStart = HorizonStart(TwilightTop);
    private static readonly int HazeStart = HorizonStart(HazeTop);
    private static readonly float[] EdgeFade = CreateEdgeFade();
    private static readonly float[] BearingLength = CreateBearingLengths();
    private static readonly Color CloudFlash = new(0.89f, 0.94f, 1f);

    private readonly Vector2[] upperUv = new Vector2[Surface.Length];
    private readonly Vector2[] lowerUv = new Vector2[Surface.Length];
    private bool rimUvDirty;
    private readonly Color32[] colors = new Color32[Surface.Length];
    private readonly Color32[] rimColors = new Color32[Surface.Length];
    private readonly Color32[] horizonColors = new Color32[Surface.Length];
    private readonly Vector3[] skyVertices = new Vector3[Surface.Length];
    private readonly Texture2D cloudTexture;
    private readonly Texture2D cirrusTexture;
    private readonly TideCloudRim rim;
    private readonly Mesh lower;
    private readonly Mesh upper;
    private readonly Mesh horizon;
    private readonly Mesh rimMesh;
    private readonly Material lowerMaterial;
    private readonly Material upperMaterial;
    private readonly Material horizonMaterial;
    private readonly Material rimMaterial;
    private Vector2 lowerTravel;
    private Vector2 upperTravel;
    private Vector2 wind;
    private DeckUpload lowerUpload;
    private DeckUpload upperUpload;
    private Vector3? horizonView;
    private int horizonStart;
    private float lastNightGlow = -1f;
    private Vector2 lastSunward;
    private Color lastSunlight;
    private float lastDaylight, lastOpacity, lastNightHaze;
    private bool horizonLinear;
    private float stormCover;
    private float galeBlend;
    private float lastTime = -1f;
    private TideNightSky nightSky;
    private bool nightUnavailable;
    private TideCloudShadows shadows;

    internal TideNightSky ReflectedSky => SurfaceStarlight > 0f ? nightSky : null;
    internal float SurfaceStarlight { get; private set; }

    private struct DeckUpload
    {
        internal bool UvsReady;
        internal Vector2 Offset;
        internal float Reach;
        internal bool ColorsReady;
        internal bool HadFlash;
        internal Color32 Color;
        internal Color32 SunColor;
        internal Vector2 Sunward;
    }

    internal TideSkyClouds()
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported)
            throw new InvalidOperationException("The cloud deck needs the stock transparent sprite shader.");

        try
        {
            string modFolder = Path.GetDirectoryName(typeof(TideSkyClouds).Assembly.Location);
            cloudTexture = LoadTexture(modFolder, CloudAsset, "Miller's Tide low cloud banks", readable: true);
            rim = new TideCloudRim(cloudTexture);
            cirrusTexture = LoadTexture(modFolder, CirrusAsset, "Miller's Tide high cirrus", readable: true);
            try { shadows = new TideCloudShadows(cloudTexture, cirrusTexture); }
            catch (Exception error) { DisableShadows(error); }
            cloudTexture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            cirrusTexture.Apply(updateMipmaps: false, makeNoLongerReadable: true);

            // The sky sits behind the distant ocean (-48) and Gargantua (-20).
            horizon = MakeMesh("Miller's Tide twilight");
            horizon.bounds = new Bounds(Vector3.zero, Vector3.one * 20f);
            horizon.uv = new Vector2[SkyRays.Length];
            horizonMaterial = MakeMaterial(shader, Texture2D.whiteTexture, (int)RenderQueue.Transparent - 49);
            upper = MakeMesh("Miller's Tide upper clouds");
            lower = MakeMesh("Miller's Tide lower clouds");
            rimMesh = MakeMesh("Miller's Tide sunlit cloud edges");
            // Draw after Gargantua so clouds can pass in front of the disk, and before bolt glow, spray, and rain.
            upperMaterial = MakeMaterial(shader, cirrusTexture, (int)RenderQueue.Transparent - 19);
            lowerMaterial = MakeMaterial(shader, cloudTexture, (int)RenderQueue.Transparent - 18);
            rimMaterial = MakeMaterial(shader, rim.Texture, (int)RenderQueue.Transparent - 17);
            float offset = (uint)WorldManager.Seed % 997u / 997f;
            lowerTravel = new Vector2(offset * LowerTile, (1f - offset) * LowerTile);
            upperTravel = new Vector2(0.47f * UpperTile, offset * UpperTile);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal static Texture2D LoadTexture(string folder, string path, string name, bool readable = false)
    {
        byte[] png = File.ReadAllBytes(Path.Combine(folder, path));
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true)
        {
            name = name,
            hideFlags = HideFlags.HideAndDontSave,
            filterMode = FilterMode.Trilinear,
            wrapMode = TextureWrapMode.Repeat,
            anisoLevel = 4
        };
        if (ImageConversion.LoadImage(texture, png, markNonReadable: !readable))
            return texture;
        Object.Destroy(texture);
        throw new InvalidOperationException($"Could not decode sky texture {path}.");
    }

    internal static bool CanRender(Camera camera, int layer) => camera && layer >= 0 && !camera.orthographic &&
        float.IsFinite(camera.transform.position.y) && camera.farClipPlane > 0f;

    internal void Draw(Camera camera, int layer, Vector3 solarDirection, Vector3 strikePoint, float flash, float immersion, bool inFlight = false)
    {
        RestoreLighting();
        SurfaceStarlight = 0f;
        if (!CanRender(camera, layer))
            return;

        Vector3 eye = camera.transform.position;
        // Finish covering the native skybox before the game swaps it for the orbital one.
        // The same altitude gives the same view on ascent, reentry and a direct load.
        float space = inFlight ? 1f : Smooth(PlanetaryAtmosphereSimulation.SpaceHeight - 280f,
            PlanetaryAtmosphereSimulation.SpaceHeight - 40f, eye.y);
        float flightFade = 1f - space;
        if (flightFade > 0f)
            AdvanceWeather();
        else
            lastTime = -1f;
        bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
        float night = TideMoon.Visibility(solarDirection) * Mathf.Lerp(1f, 0.28f, stormCover) * (1f - galeBlend) * (1f - immersion);
        float stars = Mathf.Lerp(night, 1f, space);
        if ((stars > 0.003f || TideMoon.Eclipse > 0.003f && immersion < 0.01f) && !nightUnavailable)
        {
            try
            {
                nightSky ??= new TideNightSky();
                nightSky.Draw(camera, layer, solarDirection, Mathf.Max(stars, 0.0001f), space, linear, inFlight);
                SurfaceStarlight = night * flightFade;
            }
            catch (Exception exception)
            {
                nightUnavailable = true;
                nightSky?.Dispose();
                nightSky = null;
                Debug.LogWarning($"Miller's Tide could not draw the night sky. {exception.Message}");
            }
        }
        bool gpuAtmosphere = false, gpuBanks = false, gpuCookie = false;
        if (space < 1f)
            DrawComputeSky(camera, layer, solarDirection, strikePoint, flash, immersion, space, flightFade,
                night, ref gpuAtmosphere, ref gpuBanks, ref gpuCookie);
        if (flightFade <= 0f)
            return;

        TideDayCycle cycle = TideDayCycle.Sample(solarDirection);
        float daylight = cycle.Daylight;
        Vector2 sunward = new Vector2(solarDirection.x, solarDirection.z).normalized;
        float twilight = sunward.sqrMagnitude > 0.5f
            ? cycle.Twilight * Mathf.Lerp(1f, 0.30f, stormCover) * (1f - galeBlend) : 0f;
        Color flashTint = flash > 0f && linear ? CloudFlash.linear : CloudFlash;
        Color sunlight = twilight > 0f && linear ? cycle.Horizon.linear : cycle.Horizon;
        sunlight.a = twilight;
        float nightHaze = nightUnavailable ? 0f : night * (linear ? 0.09f : 0.21f);
        if (!gpuAtmosphere && (twilight + nightHaze) * flightFade > 0.003f)
            DrawHorizon(camera, layer, sunward, sunlight, daylight, flightFade, nightHaze, linear);

        // The high wisps still catch the light after the undersides of the banks are in shadow.
        float moonlight = night * TideMoon.Fraction * Smooth(0.18f, 0.40f, -cycle.Elevation);
        Color highColor = Color.Lerp(new Color(0.22f, 0.28f, 0.39f), new Color(0.92f, 0.96f, 1f), daylight);
        highColor = Color.Lerp(highColor, new Color(0.43f, 0.54f, 0.70f), moonlight);
        highColor = Color.Lerp(highColor, Color.Lerp(new Color(0.14f, 0.20f, 0.31f),
            new Color(0.58f, 0.66f, 0.75f), daylight), stormCover);
        highColor = Color.Lerp(highColor, new Color(0.18f, 0.24f, 0.35f), galeBlend);
        var high = DrawDeck(camera, layer, eye, upper, upperMaterial, TideSchedule.SeaLevel + Mathf.Lerp(450f, 315f, stormCover),
            UpperTile, upperTravel, true, linear ? highColor.linear : highColor, sunward, sunlight,
            flightFade * Mathf.Lerp(0.56f + 0.32f * twilight, 0.84f, stormCover), strikePoint, flash * 0.72f, flashTint,
            Mathf.Lerp(420f, 680f, galeBlend), ref upperUpload);

        Color lowColor = Color.Lerp(new Color(0.13f, 0.19f, 0.29f), new Color(0.90f, 0.94f, 0.98f), daylight);
        lowColor = Color.Lerp(lowColor, new Color(0.24f, 0.35f, 0.49f), moonlight);
        lowColor = Color.Lerp(lowColor, Color.Lerp(new Color(0.075f, 0.12f, 0.19f),
            new Color(0.47f, 0.54f, 0.65f), daylight), stormCover);
        lowColor = Color.Lerp(lowColor, new Color(0.105f, 0.15f, 0.22f), galeBlend);
        sunlight.a *= Smooth(-0.15f, -0.01f, cycle.Elevation);
        float cloudHeight = Mathf.Lerp(250f, 181f, stormCover) - 45f * galeBlend;
        var low = gpuBanks ? default : DrawDeck(camera, layer, eye, lower, lowerMaterial, TideSchedule.SeaLevel + cloudHeight,
            LowerTile, lowerTravel, false, linear ? lowColor.linear : lowColor, sunward, sunlight,
            flightFade * Mathf.Lerp(0.83f, 0.99f, stormCover), strikePoint, flash, flashTint,
            Mathf.Lerp(290f, 515f, galeBlend), ref lowerUpload);
        if (gpuCookie) return;
        try { shadows?.Apply(camera, solarDirection.normalized, low, high); }
        catch (Exception error) { DisableShadows(error); }
    }

    internal void RestoreLighting()
    {
        RestoreComputeLight();
        shadows?.Restore();
    }

    private void DisableShadows(Exception error)
    {
        shadows?.Dispose();
        shadows = null;
        Debug.LogWarning($"Miller's Tide disabled cloud shadows for this session. {error.Message}");
    }

    private void DrawHorizon(Camera camera, int layer, Vector2 sunward, Color sunlight, float daylight, float opacity,
        float nightHaze, bool linear)
    {
        // The upper cap has zero alpha on every corner. Keep the last
        // transparent ring as the boundary of the interpolated fade.
        int start = sunlight.a > 0f ? TwilightStart : HazeStart;
        if (horizonStart != start)
        {
            horizon.SetTriangles(Triangles, start, Triangles.Length - start, 0, calculateBounds: false);
            horizonStart = start;
        }

        // The projection depends only on the camera's forward vector. The draw
        // matrix still tracks position and far clip every frame.
        Vector3 view = camera.transform.forward;
        if (!horizonView.HasValue || !horizonView.Value.Equals(view))
        {
            for (int i = 0; i < SkyRays.Length; ++i)
            {
                Vector3 ray = SkyRays[i];
                skyVertices[i] = ray * (0.998f / Mathf.Max(0.10f, Vector3.Dot(view, ray)));
            }
            horizon.SetVertices(skyVertices, 0, skyVertices.Length, MeshUpdateFlags.DontRecalculateBounds);
            horizonView = view;
        }

        // After twilight, only the blue haze remains. Preserve it on the mesh
        // until weather, immersion, altitude or color space changes.
        float glow = opacity * nightHaze;
        // During twilight camera rotation still changes projection every
        // frame, even when the sky clock has not advanced since the last draw.
        bool changed = sunlight.a == 0f ? glow != lastNightGlow :
            lastNightGlow >= 0f || !sunward.Equals(lastSunward) || !sunlight.Equals(lastSunlight) ||
            daylight != lastDaylight || opacity != lastOpacity || nightHaze != lastNightHaze;
        if (changed || linear != horizonLinear)
        {
            UpdateHorizonColors(sunward, sunlight, daylight, opacity, nightHaze, linear);
            lastNightGlow = sunlight.a == 0f ? glow : -1f;
            lastSunward = sunward;
            lastSunlight = sunlight;
            lastDaylight = daylight;
            lastOpacity = opacity;
            lastNightHaze = nightHaze;
            horizonLinear = linear;
        }
        Matrix4x4 world = Matrix4x4.TRS(camera.transform.position, Quaternion.identity, Vector3.one * camera.farClipPlane);
        Graphics.DrawMesh(horizon, world, horizonMaterial, layer, camera, 0, null, ShadowCastingMode.Off,
            receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
    }

    private void UpdateHorizonColors(Vector2 sunward, Color sunlight, float daylight, float opacity, float nightHaze, bool linear)
    {
        // A broad, cool counterglow falls away more slowly than the golden band around the disk.
        Color haze = Color.Lerp(new Color(0.24f, 0.22f, 0.46f), new Color(0.77f, 0.59f, 0.72f), daylight);
        Color blue = new Color(0.24f, 0.39f, 0.63f);
        if (linear)
        {
            haze = haze.linear;
            blue = blue.linear;
        }
        // Lighting changes more finely than the mesh's byte channels.
        bool changed = false;
        // The zenith is a single vertex, followed by equal-height rings.
        for (int start = 0, end = 1; start < SkyRays.Length; start = end, end += Segments)
        {
            float height = SkyRays[start].y;
            float glow = opacity * nightHaze * Smooth(0f, 0.16f, height) * (1f - Smooth(0f, HazeTop, height));
            if (sunlight.a == 0f)
            {
                // Rain, immersion and ascent only vary the blue haze by
                // elevation at night. Repack one color per ring.
                blue.a = glow;
                Color32 ring = blue;
                if (lastNightGlow >= 0f && SameTint(horizonColors[start], ring)) continue;
                for (int i = start; i < end; ++i) horizonColors[i] = ring;
                changed = true;
                continue;
            }
            float warmthFade = 1f - Smooth(0.04f, 0.48f, height);
            float vertical = Smooth(-0.05f, 0f, height) * (1f - Smooth(0f, TwilightTop, height));
            for (int i = start; i < end; ++i)
            {
                Vector3 ray = SkyRays[i];
                float facing = 0.5f + 0.5f * (ray.x * sunward.x + ray.z * sunward.y);
                float broad = facing * facing;
                float warmth = broad * broad * warmthFade;
                Color tint = Color.Lerp(haze, sunlight, warmth);
                tint.a = opacity * sunlight.a * vertical * (0.13f + 0.25f * broad + 0.39f * warmth);
                if (nightHaze > 0f)
                {
                    float alpha = tint.a + glow * (1f - tint.a);
                    tint = Color.Lerp(blue, tint, tint.a / Mathf.Max(0.0001f, alpha));
                    tint.a = alpha;
                }
                Color32 packed = tint;
                if (!changed && !SameTint(horizonColors[i], packed)) changed = true;
                horizonColors[i] = packed;
            }
        }
        if (changed)
            horizon.SetColors(horizonColors, 0, horizonColors.Length, MeshUpdateFlags.DontRecalculateBounds);
    }

    private void AdvanceWeather()
    {
        float now = Time.time;
        if (now == lastTime)
            return;
        bool gale = TideDawnStorm.IsActive;
        float cover = gale || TideRainVisuals.IsRainingAt(TideSchedule.SeaLevel) ? 1f : 0f;
        if (!TideWind.TryGetCoastalAir(out Vector3 direction, out float speed))
        {
            if (!TideWind.TryGetDownwind(out direction))
                direction = new Vector3(0.78f, 0f, 0.625f);
            speed = Mathf.Lerp(8f, 19f, cover);
        }

        var targetWind = new Vector2(direction.x, direction.z) * Mathf.Clamp(speed * 1.34f, 6f, gale ? 80f : 32f);
        float delta = lastTime < 0f ? 0f : Mathf.Clamp(now - lastTime, 0f, 0.25f);
        float target = gale ? 1f : 0f;
        galeBlend = lastTime < 0f ? target : Mathf.MoveTowards(galeBlend, target, delta * 0.18f);
        float response = gale || galeBlend > 0f ? 18f : 3f;
        wind = lastTime < 0f ? targetWind : Vector2.MoveTowards(wind, targetWind, delta * response);
        stormCover = lastTime < 0f ? cover : Mathf.MoveTowards(stormCover, cover, delta * (gale ? 0.18f : 0.075f));
        lastTime = now;
        lowerTravel = Wrap(lowerTravel + wind * delta, LowerTile);
        // Offset the other deck's pattern and give it a different wind speed and a small crosswind drift.
        var upperWind = new Vector2(wind.y + wind.x * 0.21f, -wind.x + wind.y * 0.21f) * 1.31f;
        upperTravel = Wrap(upperTravel + upperWind * delta, UpperTile);
    }

    private TideCloudShadows.Deck DrawDeck(Camera camera, int layer, Vector3 eye, Mesh mesh, Material material, float height, float tile,
        Vector2 travel, bool upperDeck, Color baseColor, Vector2 sunward, Color sunlight, float opacity, Vector3 strikePoint,
        float flash, Color flashTint, float flashReach, ref DeckUpload upload)
    {
        float heightDifference = height - eye.y;
        opacity *= Smooth(8f, 44f, Mathf.Abs(heightDifference));
        float far = camera.farClipPlane * 0.88f;
        float reach = Mathf.Min(MaximumReach, Mathf.Sqrt(Mathf.Max(0f, far * far - heightDifference * heightDifference)));
        if (reach < 100f || opacity <= 0.003f)
            return default;

        var origin = upperDeck ? new Vector2(eye.z, -eye.x) : new Vector2(eye.x, eye.z);
        Vector2 offset = Wrap(origin - travel, tile) / tile;
        // Move the deck by the signed residual between UV uploads. This keeps
        // the texture moving at full frame rate even during a slow walk, and
        // crosses the repeating texture seam without jumping by a whole tile.
        float du = UvShift(upload.Offset.x, offset.x);
        float dv = UvShift(upload.Offset.y, offset.y);
        Vector3 center = new(eye.x, height, eye.z);
        bool resize = !upload.UvsReady || Mathf.Abs(upload.Reach - reach) >= 0.1f;
        if (resize || Mathf.Abs(du) >= UvUploadThreshold || Mathf.Abs(dv) >= UvUploadThreshold)
        {
            // On a continuous drift use both halves of the existing sub-texel
            // tolerance. Lead in the direction of travel and let the draw
            // transform absorb that lead. The texture stays at its exact UV.
            du = resize ? 0f : Lead(du);
            dv = resize ? 0f : Lead(dv);
            Vector2 anchor = offset + new Vector2(du, dv);
            Vector2[] uv = upperDeck ? upperUv : lowerUv;
            float scale = reach / tile;
            for (int index = 0; index < Surface.Length; index++)
            {
                Vector3 point = Surface[index];
                uv[index] = anchor + (upperDeck ? new Vector2(point.z, -point.x) : new Vector2(point.x, point.z)) * scale;
            }
            mesh.SetUVs(0, uv, 0, uv.Length, MeshUpdateFlags.DontRecalculateBounds);
            if (!upperDeck)
                rimUvDirty = true;
            upload.UvsReady = true;
            upload.Offset = anchor;
            upload.Reach = reach;
        }
        else
        {
            // Keep scale paired with the cached UVs through tiny head bob.
            reach = upload.Reach;
        }
        center += upperDeck ? new Vector3(-dv * tile, 0f, du * tile) : new Vector3(du * tile, 0f, dv * tile);

        baseColor.a = opacity;
        Color32 tintKey = baseColor;
        Color32 sunKey = sunlight.a > 0.003f ? (Color32)sunlight : default;
        bool lit = sunKey.a > 0;
        bool showRim = lit && !upperDeck;
        bool hasFlash = flash > 0f;
        if (hasFlash || upload.HadFlash || !upload.ColorsReady || !SameTint(tintKey, upload.Color) ||
            !SameTint(sunKey, upload.SunColor) || (lit && (sunward - upload.Sunward).sqrMagnitude > 0.00001f))
        {
            float flashReachSquared = flashReach * flashReach;
            float rimFade = 1f - Mathf.Clamp01(flash);
            if (!lit && !hasFlash)
            {
                // All vertices in a ring share an edge fade. Without a
                // directional light their packed colors are identical.
                for (int start = 0, end = 1; start < Surface.Length; start = end, end += Segments)
                {
                    baseColor.a = opacity * EdgeFade[start];
                    Color32 packed = baseColor;
                    for (int j = start; j < end; j++) colors[j] = packed;
                }
            }
            else for (int index = 0; index < Surface.Length; index++)
            {
                Vector3 point = Surface[index];
                Color tint = baseColor;
                if (lit)
                {
                    // Surface.y is minus the squared radius. Soften the bearing near the zenith
                    // to keep a single smooth gradient as the viewer turns under a cloud.
                    float facing = (point.x * sunward.x + point.z * sunward.y) / BearingLength[index];
                    float amount = 0.5f + 0.5f * facing;
                    amount *= amount;
                    float warmth = upperDeck ? 0.16f + 0.84f * amount : 0.42f * amount;
                    tint = Color.Lerp(baseColor, sunlight, sunlight.a * warmth);
                    if (showRim)
                    {
                        Color edge = sunlight;
                        edge.a *= (0.18f + 0.82f * amount) * opacity * EdgeFade[index] * rimFade;
                        rimColors[index] = edge;
                    }
                }
                if (hasFlash)
                {
                    float dx = center.x + point.x * reach - strikePoint.x;
                    float dz = center.z + point.z * reach - strikePoint.z;
                    float localLight = flashReachSquared / (flashReachSquared + dx * dx + dz * dz);
                    tint = Color.Lerp(tint, flashTint, flash * (0.24f + 0.90f * localLight));
                }
                tint.a = opacity * EdgeFade[index];
                colors[index] = tint;
            }
            mesh.SetColors(colors, 0, colors.Length, MeshUpdateFlags.DontRecalculateBounds);
            if (showRim)
                rimMesh.SetColors(rimColors, 0, rimColors.Length, MeshUpdateFlags.DontRecalculateBounds);
            upload.ColorsReady = true;
            upload.HadFlash = hasFlash;
            upload.Color = tintKey;
            upload.SunColor = sunKey;
            upload.Sunward = sunward;
        }

        float sag = Mathf.Min(102f, reach * 0.024f);
        Matrix4x4 world = Matrix4x4.TRS(center, Quaternion.identity,
            new Vector3(reach, sag, reach));
        Graphics.DrawMesh(mesh, world, material, layer, camera, 0, null, ShadowCastingMode.Off,
            receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
        if (showRim)
        {
            if (rimUvDirty)
            {
                rimMesh.SetUVs(0, lowerUv, 0, lowerUv.Length, MeshUpdateFlags.DontRecalculateBounds);
                rimUvDirty = false;
            }
            rim.Update(sunward);
            Graphics.DrawMesh(rimMesh, world, rimMaterial, layer, camera, 0, null, ShadowCastingMode.Off,
                receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
        }
        return heightDifference > 0f
            ? new TideCloudShadows.Deck(offset, heightDifference, tile, reach, sag, opacity, upperDeck)
            : default;
    }

    private static float UvShift(float a, float b)
    {
        float delta = a - b;
        return delta > 0.5f ? delta - 1f : delta < -0.5f ? delta + 1f : delta;
    }

    private static float Lead(float shift)
    {
        if (Mathf.Abs(shift) < UvUploadThreshold || Mathf.Abs(shift) > 2f * UvUploadThreshold) return 0f;
        return (shift < 0f ? .98f : -.98f) * UvUploadThreshold;
    }

    private static bool SameTint(Color32 a, Color32 b) => a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;

    private static float Smooth(float start, float end, float value) =>
        Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, end, value));

    private static Vector2 Wrap(Vector2 value, float size) =>
        new(Mathf.Repeat(value.x, size), Mathf.Repeat(value.y, size));

    internal static Material MakeMaterial(Shader shader, Texture2D texture, int queue) => new(shader)
    {
        name = "Miller's Tide cloud deck",
        mainTexture = texture,
        renderQueue = queue,
        hideFlags = HideFlags.HideAndDontSave
    };

    private static Mesh MakeMesh(string name)
    {
        var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
        mesh.MarkDynamic();
        mesh.vertices = Surface;
        mesh.triangles = Triangles;
        mesh.bounds = new Bounds(new Vector3(0f, -0.5f, 0f), new Vector3(2f, 1f, 2f));
        return mesh;
    }

    private static Vector3[] CreateSurface()
    {
        var points = new Vector3[1 + Rings.Length * Segments];
        for (int segment = 0; segment < Segments; segment++)
        {
            float angle = segment * (2f * Mathf.PI / Segments);
            var heading = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            for (int ring = 0; ring < Rings.Length; ring++)
            {
                float radius = Rings[ring];
                points[1 + ring * Segments + segment] = new Vector3(heading.x * radius, -radius * radius, heading.y * radius);
            }
        }
        return points;
    }

    private static Vector3[] CreateSkyRays()
    {
        // Share the cloud mesh topology, concentrating the rows near the horizon.
        var rays = new Vector3[Surface.Length];
        rays[0] = Vector3.up;
        for (int i = 1; i < rays.Length; i++)
        {
            Vector3 point = Surface[i];
            float radius = Mathf.Sqrt(-point.y);
            float elevation = 0.93f * (1f - Mathf.Sqrt(radius)) - 0.05f;
            float horizontal = Mathf.Sqrt(1f - elevation * elevation) / radius;
            rays[i] = new Vector3(point.x * horizontal, elevation, point.z * horizontal);
        }
        return rays;
    }

    internal static float DeckFade(float radiusSquared) => 1f - Smooth(0.43f, 1f, radiusSquared);

    private static float[] CreateEdgeFade()
    {
        var fade = new float[Surface.Length];
        for (int i = 0; i < fade.Length; i++)
            fade[i] = DeckFade(-Surface[i].y);
        return fade;
    }

    private static float[] CreateBearingLengths()
    {
        var lengths = new float[Surface.Length];
        for (int i = 0; i < lengths.Length; ++i) lengths[i] = Mathf.Sqrt(0.006f - Surface[i].y);
        return lengths;
    }

    private static int HorizonStart(float height)
    {
        // The fan at the zenith is followed by strips in descending order.
        int start = 0;
        for (int i = 1; i < SkyRays.Length && SkyRays[i].y >= height; i += Segments)
            start += Segments * (i == 1 ? 3 : 6);
        return start;
    }

    private static int[] CreateTriangles()
    {
        var indices = new int[Segments * (3 + (Rings.Length - 1) * 6)];
        int next = 0;
        for (int segment = 0; segment < Segments; segment++)
        {
            int first = 1 + segment;
            int second = 1 + (segment + 1) % Segments;
            indices[next++] = 0;
            indices[next++] = second;
            indices[next++] = first;
        }
        for (int ring = 0; ring < Rings.Length - 1; ring++)
        for (int segment = 0; segment < Segments; segment++)
        {
            int first = 1 + ring * Segments + segment;
            int second = 1 + ring * Segments + (segment + 1) % Segments;
            indices[next++] = first;
            indices[next++] = second;
            indices[next++] = second + Segments;
            indices[next++] = first;
            indices[next++] = second + Segments;
            indices[next++] = first + Segments;
        }
        return indices;
    }

    public void Dispose()
    {
        DisposeComputeSky();
        shadows?.Dispose();
        shadows = null;
        nightSky?.Dispose();
        nightSky = null;
        Object.Destroy(horizon);
        Object.Destroy(horizonMaterial);
        Object.Destroy(rimMesh);
        Object.Destroy(rimMaterial);
        rim?.Dispose();
        Object.Destroy(lower);
        Object.Destroy(upper);
        Object.Destroy(lowerMaterial);
        Object.Destroy(upperMaterial);
        Object.Destroy(cloudTexture);
        Object.Destroy(cirrusTexture);
    }
}
