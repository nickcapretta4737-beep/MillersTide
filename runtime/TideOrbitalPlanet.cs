using System;
using System.Collections.Generic;
using System.IO;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using HarmonyLib;
using TerrainSystem.Lods;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

internal sealed class TideOrbitalPlanet : IDisposable
{
    private const float PreloadBeforeOrbit = 125f;
    private const float OrbitalTerrainHeight = 1024f;
    private const int LongitudeSegments = 96;
    private const int LatitudeSegments = 48;
    private const int LightWidth = 96;
    private const int LightHeight = 48;
    private const float LightingCheckInterval = 0.20f;
    private const float MinimumDirectionDot = 0.99985f;
    private const float MinimumEclipseChange = 0.018f;
    private const string OceanTexture = "GameData/Worlds/MillerTide/Textures/OrbitalOcean.png";

    private static TideOrbitalPlanet instance;
    private readonly TideLunarTransit transit;
    private readonly Harmony patches = new(TidePlugin.ModId + ".orbitalPlanet");
    private readonly List<LodMeshRenderer> terrainMeshes;
    private readonly AccessTools.FieldRef<LodMeshRenderer, MeshRenderer> terrainRenderer;
    private Vector3[] lightingNormals;
    private Color32[] shade;
    private GameObject globe;
    private GameObject shadowLayer;
    private Transform globeTransform;
    private Camera globeCamera;
    private Mesh sphere;
    private Texture2D ocean;
    private readonly Dictionary<string, Texture2D> destinations = new();
    private string appearance;
    private GameObject rings;
    private Mesh ringMesh;
    private Material ringMaterial;
    private Texture2D lighting;
    private Material surfaceMaterial;
    private Material shadowMaterial;
    private Vector3 globeCenter;
    private Vector2 parallaxAnchor;
    private float globeRadius;
    private Quaternion globeRotation;
    private LightingState lastLighting;
    private float nextLightingCheck;
    private bool lightingReady;
    private bool visible;
    private bool failed;

    internal TideOrbitalPlanet(TideLunarTransit transit)
    {
        this.transit = transit;
        if (Application.isBatchMode || GameManager.IsBatchMode)
            return;

        try
        {
            var atmosphere = AccessTools.DeclaredMethod(typeof(OrbitalViewController), "UpdateAtmosphereLayer",
                new[] { typeof(Camera), typeof(float), typeof(Vector3), typeof(float), typeof(float), typeof(float) });
            var update = AccessTools.DeclaredMethod(typeof(OrbitalViewController), nameof(OrbitalViewController.Update));
            var setMesh = AccessTools.DeclaredMethod(typeof(LodMeshRenderer), nameof(LodMeshRenderer.SetMesh),
                new[] { typeof(Mesh), typeof(bool), typeof(Material) });
            var setShouldRender = AccessTools.DeclaredMethod(typeof(LodMeshRenderer), nameof(LodMeshRenderer.SetShouldRender),
                new[] { typeof(bool) });
            terrainMeshes = AccessTools.DeclaredField(typeof(LodMeshRenderer), "AllRenderers")?.GetValue(null) as List<LodMeshRenderer>;
            terrainRenderer = AccessTools.FieldRefAccess<LodMeshRenderer, MeshRenderer>("_meshRenderer");
            if (atmosphere == null || update == null || setMesh == null || terrainMeshes == null)
                throw new MissingMethodException("Stationeers' orbital rendering hooks could not be found.");

            patches.Patch(atmosphere,
                prefix: new HarmonyMethod(typeof(TideOrbitalPlanet), nameof(ProjectFromMoon)),
                postfix: new HarmonyMethod(typeof(TideOrbitalPlanet), nameof(UpdateGlobe)));
            patches.Patch(update, postfix: new HarmonyMethod(typeof(TideOrbitalPlanet), nameof(HideOutsideOrbit)));
            try { TideFlightView.Register(patches); }
            catch (Exception error) { Debug.LogWarning($"Miller's Tide could not select the orbital flight sky. {error.Message}"); }
            patches.Patch(setMesh, postfix: new HarmonyMethod(typeof(TideOrbitalPlanet), nameof(UpdateTerrainRenderer)));
            if (setShouldRender != null)
                patches.Patch(setShouldRender, postfix: new HarmonyMethod(typeof(TideOrbitalPlanet), nameof(UpdateTerrainRenderer)));
            GameManager.OnGameStateChange += OnGameStateChanged;
            instance = this;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static bool CanDraw(Camera camera) =>
        GameManager.GameState == GameState.Running && WorldSetting.Current?.Id == TidePlugin.WorldId &&
        camera && camera.isActiveAndEnabled && TideVisuals.WorldLayer(camera.cullingMask) >= 0;

    private static bool InOrbit(Camera camera, float blend) => float.IsFinite(blend) && CanDraw(camera) &&
        (TideDestinationView.Flying || TideDestinationView.Vertical.AboveSurface ||
         blend > 0f && camera.transform.position.y >= PlanetaryAtmosphereSimulation.SpaceHeight);

    internal static bool IsReplacingSurface(Camera camera) => instance is { visible: true } planet &&
        camera && planet.globeCamera == camera && planet.globe && planet.globe.activeInHierarchy &&
        (camera.cullingMask & (1 << planet.globe.layer)) != 0;

    private static void HideOutsideOrbit()
    {
        TideOrbitalPlanet planet = instance;
        if (planet == null || planet.failed)
            return;

        Camera camera = CameraController.CurrentCamera;
        if (InOrbit(camera, OrbitalViewController.SpaceBlend))
            return;

        planet.SetVisible(false);
        if (!planet.globe && camera &&
            camera.transform.position.y >= PlanetaryAtmosphereSimulation.SpaceHeight - PreloadBeforeOrbit && CanDraw(camera))
            planet.EnsureGlobe();
    }

    private static void OnGameStateChanged()
    {
        if (WorldSetting.Current?.Id != TidePlugin.WorldId || GameManager.GameState is not (GameState.Running or GameState.Paused))
            instance?.ReleaseGlobe();
        else if (GameManager.GameState == GameState.Paused)
            instance?.SetVisible(false);
    }

    // Move the native rim and the ocean together. Only the local traveller's
    // transfer changes the view, never a chase camera or a distant player.
    private static void ProjectFromMoon(Camera __0, ref float __1, ref Vector3 __2, ref float __3, ref float __4)
    {
        var planet = instance;
        if (planet == null || planet.failed || !InOrbit(__0, __1) || !planet.EnsureGlobe())
            return;
        // The stock renderer resets its far plane before this call on every
        // orbital frame. Keep Miller's asteroid belt and other sites offstage.
        if (TideDestinationView.Vertical.AboveSurface)
        {
            float clip = __0.farClipPlane;
            TideDestinationView.Vertical.Project(__0.transform.position, ref clip, ref __2, ref __3);
            __0.farClipPlane = clip;
            __4 = __3 * .033f;
        }
        else if (TideDestinationView.Distant)
        {
            __0.farClipPlane = Mathf.Min(__0.farClipPlane, 680f);
            if (TideDestinationView.Flying)
                TideDestinationView.Passage.Project(__0.transform.position, __0.farClipPlane, out __2, out __3);
            else TideDestinationSky.Project(TideDestinationView.ActiveId, __0.transform.position, __0.farClipPlane, ref __2, ref __3);
            if (TideDestinationView.Kind == "Gargantua") __3 = .005f;
            __4 = Mathf.Max(.001f, __3 * .033f);
            __1 = TideDestinationView.Kind is "Gargantua" or "Wormhole" ? 0f :
                TideDestinationView.Flying ? Mathf.Clamp01(TideDestinationView.Passage.Rim) : 1f;
        }
        else if (planet.transit.OnMap)
            TideCelestialView.ProjectMiller(__0.transform.position, __0.farClipPlane, ref __2, ref __3);
        else if (TideDestinationView.Kind != null)
            TideDestinationSky.Project(TideDestinationView.ActiveId, __0.transform.position, __0.farClipPlane, ref __2, ref __3);
    }

    private static void UpdateGlobe(Camera __0, float __1, Vector3 __2, float __3)
    {
        var planet = instance;
        if (planet == null || planet.failed || !InOrbit(__0, TideDestinationView.Distant ? 1f : __1))
            return;
        if (!(__3 > 0f) || !float.IsFinite(__3) || !float.IsFinite(__2.sqrMagnitude) || !planet.EnsureGlobe())
        {
            planet.SetVisible(false);
            return;
        }

        try
        {
            Vector3 observer = __0.transform.position;
            // The native atmosphere has already received this center and radius.
            // Keep both ocean layers on that sphere, including near the Moon.
            if (TideDestinationView.Distant && __3 <= .005f)
            {
                planet.EmptySky(__0);
                return;
            }
            planet.SetAppearance(planet.transit.OnMap ? null : TideDestinationView.Kind);
            string texture = TideDestinationSky.Texture(planet.appearance);
            if (texture != null && !planet.destinations[texture])
            {
                planet.EmptySky(__0);
                return;
            }
            planet.SetGlobeGeometry(observer, __2, __3);
            if (planet.appearance != "Wormhole") planet.DrawLighting(observer);
            int layer = TideVisuals.WorldLayer(__0.cullingMask);
            if (planet.globe.layer != layer)
            {
                planet.globe.layer = layer;
                planet.shadowLayer.layer = layer;
                if (planet.rings) planet.rings.layer = layer;
            }
            planet.globeCamera = __0;
            planet.SetVisible(true);
            if (!planet.globe.activeSelf) planet.globe.SetActive(true);
        }
        catch (Exception error)
        {
            planet.DisableGlobe(error);
        }
    }

    private bool EnsureGlobe()
    {
        if (globe)
            return true;

        try
        {
            CreateGlobe();
            return true;
        }
        catch (Exception error)
        {
            DisableGlobe(error);
            return false;
        }
    }

    private void DisableGlobe(Exception error)
    {
        failed = true;
        ReleaseGlobe();
        Debug.LogWarning($"Miller's Tide kept the native orbital view after the ocean globe could not be drawn: {error.Message}");
    }

    private void SetAppearance(string kind)
    {
        if (appearance == kind) return;
        string key = TideDestinationSky.Texture(kind);
        if (key != null && !destinations.ContainsKey(key))
        {
            try { destinations[key] = TideDestinationSurface.Create(key); }
            catch (Exception error)
            {
                Debug.LogWarning($"Miller's Tide could not load {key}. {error.Message}");
                destinations[key] = null;
            }
        }
        surfaceMaterial.mainTexture = key != null && destinations[key] ? destinations[key] : ocean;
        shadowLayer.SetActive(kind != "Wormhole");
        if (key == "Saturn" && !rings)
        {
            ringMesh = TideSaturnRings.Create();
            rings = new GameObject("Saturn's rings") { layer = globe.layer };
            rings.transform.SetParent(globeTransform, false);
            ringMaterial = new Material(shadowMaterial.shader)
            {
                mainTexture = Texture2D.whiteTexture, renderQueue = (int)RenderQueue.GeometryLast - 25
            };
            AddRenderer(rings, ringMaterial);
            rings.GetComponent<MeshFilter>().sharedMesh = ringMesh;
        }
        if (rings) rings.SetActive(key == "Saturn");
        appearance = kind;
        globeRadius = 0f;
        lightingReady = false;
    }

    private void SetGlobeGeometry(Vector3 observer, Vector3 center, float radius)
    {
        // The plateau is in a separate region. Walking there must not roll the sea map.
        var anchor = transit.OnMap || appearance != null ? Vector2.zero : new Vector2(observer.x, observer.z);
        bool scaleChanged = radius != globeRadius;
        bool rotationChanged = scaleChanged || !anchor.Equals(parallaxAnchor);
        if (rotationChanged)
        {
            // Native orbital geometry stays beneath the viewer. The water map rolls with horizontal
            // travel so its geography still moves across the disc with parallax.
            float parallax = Mathf.Rad2Deg / radius;
            globeRotation = appearance switch
            {
                "Wormhole" => Quaternion.LookRotation(observer - center),
                "Saturn" or "Cooper" => Quaternion.LookRotation(observer - center) * Quaternion.Euler(19f, 0f, -21f),
                _ => Quaternion.Euler(-anchor.y * parallax, 23f, anchor.x * parallax - 12f)
            };
            parallaxAnchor = anchor;
        }

        if (rotationChanged || !center.Equals(globeCenter))
        {
            globeTransform.SetPositionAndRotation(center, globeRotation);
            globeCenter = center;
        }
        if (scaleChanged)
        {
            if (!TideDestinationView.Travelling) nextLightingCheck = 0f;
            globeTransform.localScale = Vector3.one * radius;
            globeRadius = radius;
        }
    }

    private void CreateGlobe()
    {
        // A scene transition can remove its GameObjects before the persistent plug-in unloads.
        ReleaseGlobe();
        Shader unlit = Shader.Find("Unlit/Texture");
        Shader colored = Shader.Find("Sprites/Default");
        if (!unlit || !unlit.isSupported || !colored || !colored.isSupported)
            throw new InvalidOperationException("The globe's opaque and lighting shaders are unavailable.");

        string root = Path.GetDirectoryName(typeof(TideOrbitalPlanet).Assembly.Location);
        ocean = new Texture2D(2, 2, TextureFormat.RGB24, true)
        {
            name = "Miller's Tide ocean and cloud cover",
            wrapModeU = TextureWrapMode.Repeat,
            wrapModeV = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 4
        };
        if (!ImageConversion.LoadImage(ocean, File.ReadAllBytes(Path.Combine(root, OceanTexture)), markNonReadable: true))
            throw new InvalidDataException("The orbital ocean texture could not be read.");

        sphere = CreateSphere();
        lighting = CreateLightingTexture();
        surfaceMaterial = new Material(unlit) { mainTexture = ocean };
        shadowMaterial = new Material(colored)
        {
            mainTexture = lighting,
            renderQueue = (int)RenderQueue.GeometryLast - 30
        };
        globe = new GameObject("Miller's Tide orbital globe");
        globe.SetActive(false);
        globeTransform = globe.transform;
        AddRenderer(globe, surfaceMaterial);

        // The opaque surface writes depth. The slightly raised lighting pass shades that
        // surface without covering craft or terrain in front of it.
        shadowLayer = new GameObject("Orbital day and night");
        shadowLayer.transform.SetParent(globeTransform, false);
        shadowLayer.transform.localScale = Vector3.one * 1.00012f;
        AddRenderer(shadowLayer, shadowMaterial);
    }

    private void AddRenderer(GameObject target, Material material)
    {
        target.AddComponent<MeshFilter>().sharedMesh = sphere;
        var renderer = target.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    private Mesh CreateSphere()
    {
        int rowSize = LongitudeSegments + 1;
        var vertices = new Vector3[rowSize * (LatitudeSegments + 1)];
        var uv = new Vector2[vertices.Length];
        var white = new Color32[vertices.Length];
        var indices = new int[6 * LongitudeSegments * LatitudeSegments];
        int nextIndex = 0;
        for (int row = 0; row <= LatitudeSegments; row++)
        {
            float v = row / (float)LatitudeSegments;
            float theta = Mathf.PI * v;
            float y = row == 0 ? 1f : row == LatitudeSegments ? -1f : Mathf.Cos(theta);
            float horizontal = row == 0 || row == LatitudeSegments ? 0f : Mathf.Sin(theta);
            for (int column = 0; column <= LongitudeSegments; column++)
            {
                float u = column / (float)LongitudeSegments;
                float phi = 2f * Mathf.PI * (column == LongitudeSegments ? 0f : u);
                int index = row * rowSize + column;
                vertices[index] = new Vector3(horizontal * Mathf.Cos(phi), y, horizontal * Mathf.Sin(phi));
                uv[index] = new Vector2(u, 1f - v);
                white[index] = new Color32(255, 255, 255, 255);
                if (row == LatitudeSegments || column == LongitudeSegments)
                    continue;
                int below = index + rowSize;
                indices[nextIndex++] = index;
                indices[nextIndex++] = index + 1;
                indices[nextIndex++] = below;
                indices[nextIndex++] = index + 1;
                indices[nextIndex++] = below + 1;
                indices[nextIndex++] = below;
            }
        }

        var mesh = new Mesh { name = "Orbital ocean globe" };
        mesh.vertices = vertices;
        mesh.uv = uv;
        mesh.colors32 = white;
        mesh.triangles = indices;
        mesh.UploadMeshData(markNoLongerReadable: true);
        return mesh;
    }

    private Texture2D CreateLightingTexture()
    {
        lightingNormals = new Vector3[LightWidth * LightHeight];
        shade = new Color32[lightingNormals.Length];
        for (int y = 0; y < LightHeight; y++)
        {
            float theta = Mathf.PI * (1f - (y + 0.5f) / LightHeight);
            float horizontal = Mathf.Sin(theta);
            float vertical = Mathf.Cos(theta);
            for (int x = 0; x < LightWidth; x++)
            {
                float phi = 2f * Mathf.PI * (x + 0.5f) / LightWidth;
                lightingNormals[y * LightWidth + x] = new Vector3(horizontal * Mathf.Cos(phi), vertical, horizontal * Mathf.Sin(phi));
            }
        }

        return new Texture2D(LightWidth, LightHeight, TextureFormat.RGBA32, mipChain: false, linear: true)
        {
            name = "Miller's Tide orbital lighting",
            wrapModeU = TextureWrapMode.Repeat,
            wrapModeV = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
    }

    private Vector4[] orbitArgs;
    private bool enhancedLighting;

    private void DrawLighting(Vector3 observer)
    {
        int quality = TideGpu.Level(11);
        if (quality > 0 && (appearance == null || appearance == "Miller"))
        {
            orbitArgs ??= new Vector4[3];
            Quaternion inverseRotation = Quaternion.Inverse(globeRotation);
            Vector3 sun = inverseRotation * NormalizeLightDirection(OrbitalSimulation.WorldSunVector, Vector3.zero);
            Vector3 view = inverseRotation * NormalizeLightDirection(observer - globeCenter, Vector3.up);
            orbitArgs[0] = new Vector4(sun.x, sun.y, sun.z, sun.sqrMagnitude > .5f ? 1f - .87f * Mathf.Clamp01(OrbitalSimulation.EclipseRatio) : 0f);
            orbitArgs[1] = new Vector4(view.x, view.y, view.z, Time.time);
            orbitArgs[2] = new Vector4(TideGpu.Level(7), TideGpu.Level(6), TideGpu.Level(3), 0f);
            int width = 128 << quality;
            var detail = TideGpu.Texture(11, 40, width, width / 2, 2 + 2 * quality, true, true, false, orbitArgs);
            if (detail)
            {
                if (shadowMaterial.mainTexture != detail) shadowMaterial.mainTexture = detail;
                enhancedLighting = true;
                return;
            }
        }
        if (enhancedLighting)
        {
            shadowMaterial.mainTexture = lighting;
            lightingReady = enhancedLighting = false;
            nextLightingCheck = 0f;
        }
        UpdateLighting(observer);
    }

    private void UpdateLighting(Vector3 observer)
    {
        float now = Time.unscaledTime;
        if (lightingReady && now < nextLightingCheck)
            return;
        nextLightingCheck = now + LightingCheckInterval;

        Quaternion inverseRotation = Quaternion.Inverse(globeRotation);
        Vector3 sun = inverseRotation * NormalizeLightDirection(OrbitalSimulation.WorldSunVector, Vector3.zero);
        Vector3 view = inverseRotation * NormalizeLightDirection(observer - globeCenter, Vector3.up);
        float eclipse = OrbitalSimulation.EclipseRatio;
        var state = new LightingState(sun, view, float.IsFinite(eclipse) ? Mathf.Clamp01(eclipse) : 1f);
        if (lightingReady && !state.ChangedFrom(lastLighting))
            return;

        lastLighting = state;
        float sunIntensity = sun.sqrMagnitude > 0.5f ? 1f - 0.87f * state.Eclipse : 0f;
        Vector3 reflection = NormalizeLightDirection(sun + view, Vector3.zero);
        for (int i = 0; i < lightingNormals.Length; i++)
        {
            Vector3 normal = lightingNormals[i];
            shade[i] = LightTexel(Vector3.Dot(normal, sun), Vector3.Dot(normal, view),
                Vector3.Dot(normal, reflection), sunIntensity);
        }

        lighting.SetPixels32(shade);
        lighting.Apply(updateMipmaps: false, makeNoLongerReadable: false);
        lightingReady = true;
    }

    private static Vector3 NormalizeLightDirection(Vector3 vector, Vector3 fallback)
    {
        float squaredLength = vector.sqrMagnitude;
        return squaredLength > 0.00001f && float.IsFinite(squaredLength) ? vector / Mathf.Sqrt(squaredLength) : fallback;
    }

    internal static Color32 LightTexel(float sunDot, float viewDot, float reflectionDot, float sunIntensity)
    {
        float daylight = Mathf.InverseLerp(-0.16f, 0.61f, sunDot);
        float sunlit = daylight * daylight * (3f - 2f * daylight) * sunIntensity;
        // Hold the night side above black. Cool ambient light leaves the oceans, clouds and
        // current bands readable through a full eclipse as well as along the night limb.
        float shadow = Mathf.LerpUnclamped(0.57f, 0.035f, sunlit);
        float limb = 1f - Mathf.Clamp01(viewDot);
        float rim = 0.14f * limb * limb * limb;
        float glint = Mathf.Clamp01(reflectionDot);
        glint *= glint;
        glint *= glint;
        glint *= glint;
        glint *= glint;
        glint *= glint;
        float highlight = (0.26f + 0.74f * sunlit) * rim + 0.13f * sunlit * glint;
        float opacity = highlight + (1f - highlight) * shadow;
        var shadowTint = new Color(0.048f, 0.092f, 0.163f);
        float twilight = Mathf.InverseLerp(-0.10f, 0.10f, sunDot) *
            (1f - Mathf.InverseLerp(0.10f, 0.31f, sunDot)) * sunIntensity;
        var lightTint = Color.LerpUnclamped(new Color(0.42f, 0.66f, 0.93f), new Color(0.83f, 0.63f, 0.46f), twilight * 0.44f);
        Color tint = Color.LerpUnclamped(shadowTint, lightTint, highlight / opacity);
        tint.a = opacity;
        return tint;
    }

    internal readonly struct LightingState
    {
        internal readonly Vector3 Sun;
        internal readonly Vector3 View;
        internal readonly float Eclipse;

        internal LightingState(Vector3 sun, Vector3 view, float eclipse)
        {
            Sun = sun;
            View = view;
            Eclipse = eclipse;
        }

        internal bool ChangedFrom(LightingState previous) => Mathf.Abs(Eclipse - previous.Eclipse) >= MinimumEclipseChange ||
            DirectionChanged(Sun, previous.Sun) || DirectionChanged(View, previous.View);

        private static bool DirectionChanged(Vector3 current, Vector3 previous) =>
            !current.Equals(previous) && Vector3.Dot(current, previous) < MinimumDirectionDot;
    }

    private static void UpdateTerrainRenderer(MeshRenderer ____meshRenderer)
    {
        if (instance?.visible == true)
            instance.SetTerrainVisibility(____meshRenderer);
    }

    private void SetTerrainVisibility(MeshRenderer renderer)
    {
        if (!renderer)
            return;
        if (renderer.transform.position.y >= OrbitalTerrainHeight)
            TideTerrainMask.Surface.Release(renderer);
        else
            TideTerrainMask.Surface.Hide(renderer);
    }

    // Keep the surface mask across a leg without a visible body. Releasing
    // it here would briefly re-enable terrain and rescan every LOD on return.
    private void EmptySky(Camera camera)
    {
        globeCamera = camera;
        SetVisible(true);
        if (globe.activeSelf) globe.SetActive(false);
    }

    private void SetVisible(bool value)
    {
        if (!value)
            globeCamera = null;
        if (visible == value)
            return;
        visible = value;
        if (globe)
            globe.SetActive(value);
        if (value)
        {
            foreach (LodMeshRenderer mesh in terrainMeshes)
            {
                if (mesh)
                    SetTerrainVisibility(terrainRenderer(mesh));
            }
        }
        else
        {
            nextLightingCheck = 0f;
            TideTerrainMask.Surface.ReleaseAll();
        }
    }

    private void ReleaseGlobe()
    {
        SetVisible(false);
        Object.Destroy(globe);
        Object.Destroy(ringMesh);
        Object.Destroy(ringMaterial);
        rings = null;
        ringMesh = null;
        ringMaterial = null;
        appearance = null;
        foreach (Texture2D t in destinations.Values) if (t) Object.Destroy(t);
        destinations.Clear();
        Object.Destroy(sphere);
        Object.Destroy(ocean);
        Object.Destroy(lighting);
        Object.Destroy(surfaceMaterial);
        Object.Destroy(shadowMaterial);
        globe = null;
        shadowLayer = null;
        globeTransform = null;
        sphere = null;
        ocean = null;
        lighting = null;
        surfaceMaterial = null;
        shadowMaterial = null;
        lightingNormals = null;
        shade = null;
        globeRadius = 0f;
        lightingReady = false;
        nextLightingCheck = 0f;
    }

    public void Dispose()
    {
        if (instance == this)
            instance = null;
        GameManager.OnGameStateChange -= OnGameStateChanged;
        ReleaseGlobe();
        patches.UnpatchSelf();
    }
}
