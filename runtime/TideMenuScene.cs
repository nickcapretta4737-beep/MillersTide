using System;
using System.IO;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Serialization;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

// The cutscene owns the original mannequin, its pose, and the game's menu camera.
// Keep all new geometry under that root so the page controller hides it too.
internal sealed class TideMenuScene : IDisposable
{
    private MenuCutscene scene;
    private GameObject mars, dust, stage;
    private Light sun;
    private Color daylight;
    private float intensity, start;
    private bool hadMars, hadDust, replaced, failed, audioFailed;
    private Texture2D sky;
    private Material panorama;
    private Mesh horizon;
    private TideMenuBreakers crest;
    private TideMenuSurf surf;
    private TideMenuAmbience sound;
    private readonly TideMenuTheme theme = new();
    private readonly TideMenuSelector selector = new();

    internal void Tick(ConfigFile config)
    {
        // The singleton getter creates a blank manager if queried during the loader scene.
        if (failed || Application.isBatchMode || GameManager.IsBatchMode || !GameManager.IsInitialized)
            return;
        try
        {
            var cut = GameManager.GameState == GameState.None && GameManager.Instance
                ? GameManager.Instance.MenuCutscene : null;
            if (!cut || !cut.isActiveAndEnabled || Settings.CurrentData == null || Settings.CurrentData.MenuLite)
            {
                Dispose();
                return;
            }
            // The selector belongs to the home page and survives a return to Mars.
            if (!selector.UseTide(config))
            {
                RestoreMars();
                return;
            }

            Camera camera = CameraController.CurrentCamera;
            if (!camera || !camera.isActiveAndEnabled || camera.orthographic)
                return;
            if (scene != cut || !stage)
            {
                if (replaced) RestoreMars();
                Begin(cut);
            }
            // Keep the moon round as the game changes from its startup window
            // to the player's chosen resolution. Extend the wings on ultrawide.
            Transform t = stage.transform;
            t.SetPositionAndRotation(camera.transform.position, camera.transform.rotation);
            float scale = 2f * Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f);
            t.localScale = new Vector3(scale, scale, 1f);
            float time = Time.unscaledTime - start;
            surf.Tick(time);
            crest.Tick(time);
            theme.Tick(time);
            if (sun) sun.intensity = 0.62f + 0.025f * Mathf.Sin(time * 1.3f);
            if (!audioFailed)
            {
                try
                {
                    sound ??= new TideMenuAmbience();
                    sound.Tick();
                }
                catch (Exception ex)
                {
                    audioFailed = true;
                    sound?.Dispose();
                    sound = null;
                    Debug.LogWarning($"Miller's Tide could not play menu surf. {ex}");
                }
            }
        }
        catch (Exception ex)
        {
            failed = true;
            Dispose();
            Debug.LogWarning($"Miller's Tide left the original menu in place. {ex}");
        }
    }

    private void Begin(MenuCutscene cut)
    {
        scene = cut;
        mars = cut.transform.Find("MenuSceneMars01")?.gameObject;
        dust = cut.transform.Find("Dust")?.gameObject;
        sun = cut.transform.Find("MainLight")?.GetComponent<Light>();
        if (!mars || !cut.transform.Find("Character Mannequin Variant"))
            throw new InvalidOperationException("The menu scene layout has changed.");
        hadMars = mars.activeSelf;
        hadDust = dust && dust.activeSelf;
        if (sun)
        {
            daylight = sun.color;
            intensity = sun.intensity;
        }
        int layer = mars.layer;
        stage = new GameObject("Miller's Tide coast") { hideFlags = HideFlags.HideAndDontSave, layer = layer };
        stage.transform.SetParent(cut.transform, false);
        var shader = Shader.Find("Unlit/Texture");
        if (!shader || !shader.isSupported) throw new InvalidOperationException("Missing menu sky shader.");
        // This plane fills the screen. World texture limits can otherwise turn
        // a 4K backdrop into 960 x 540 before the camera even samples it.
        string folder = Path.GetDirectoryName(typeof(TideMenuScene).Assembly.Location);
        byte[] coast = File.ReadAllBytes(Path.Combine(folder, "GameData/Worlds/MillerTide/Textures/TidalNight.png"));
        sky = CreateMenuTexture(2, 2, "Miller's Tide night coast");
        if (!ImageConversion.LoadImage(sky, coast, markNonReadable: true))
            throw new InvalidOperationException("Could not decode the menu panorama.");
        sky.wrapModeU = TextureWrapMode.Mirror;
        sky.wrapModeV = TextureWrapMode.Clamp;
        panorama = new Material(shader) { mainTexture = sky, hideFlags = HideFlags.HideAndDontSave };
        const float depth = 35f, half = depth * 0.501f, width = depth * 16f / 9f * 1.6f;
        horizon = new Mesh
        {
            name = "Night horizon", hideFlags = HideFlags.HideAndDontSave,
            vertices = new[] { new Vector3(-width,-half,depth), new Vector3(-width,half,depth),
                new Vector3(width,half,depth), new Vector3(width,-half,depth) },
            uv = new[] { new Vector2(-1.1f,-.001f), new Vector2(-1.1f,1.001f),
                new Vector2(2.1f,1.001f), new Vector2(2.1f,-.001f) },
            triangles = new[] { 0,1,2,0,2,3 }
        };
        Attach(stage, horizon, panorama);
        crest = new TideMenuBreakers(stage.transform,layer);
        surf = new TideMenuSurf(stage.transform,layer);
        start = Time.unscaledTime;
        // Only swap once all visual resources exist. Never touch the global sky,
        // time of day, character equipment or the menu's button hierarchy.
        replaced = true;
        mars.SetActive(false);
        if (dust) dust.SetActive(false);
        if (sun) sun.color = new Color(0.63f,0.79f,1f);
        var rim = new GameObject("Silver rim") { hideFlags = HideFlags.HideAndDontSave, layer = layer };
        rim.transform.SetParent(stage.transform,false);
        rim.transform.localRotation = Quaternion.LookRotation(new Vector3(.8f,-.65f,-1f));
        var light = rim.AddComponent<Light>();
        light.type = LightType.Directional;
        light.shadows = LightShadows.None;
        light.color = new Color(.38f,.74f,1f);
        light.intensity = .84f;
        light.cullingMask = 1 << cut.transform.Find("Character Mannequin Variant").gameObject.layer;
        var bounce = new GameObject("Moonlight off the surf") { hideFlags = HideFlags.HideAndDontSave, layer = layer };
        bounce.transform.SetParent(stage.transform,false);
        bounce.transform.localRotation = Quaternion.LookRotation(new Vector3(.63f,.19f,1f));
        var fill = bounce.AddComponent<Light>();
        fill.type = LightType.Directional;
        fill.shadows = LightShadows.None;
        fill.color = new Color(.63f,.84f,1f);
        fill.intensity = .4f;
        fill.cullingMask = light.cullingMask;
    }

    // Ignore the user's global limit only on the menu textures. A complete mip
    // chain still gives the camera a filtered 1920 x 1080 level on HD displays.
    internal static Texture2D CreateMenuTexture(int width, int height, string name) =>
        new(width, height, TextureFormat.RGBA32, Texture.GenerateAllMips, linear: false,
            createUninitialized: false, ignoreMipmapLimit: true, mipmapLimitGroupName: null)
        {
            name = name, hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Trilinear
        };

    internal static void Attach(GameObject owner, Mesh mesh, Material material)
    {
        owner.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = owner.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    public void Dispose()
    {
        selector.Dispose();
        RestoreMars();
    }

    private void RestoreMars()
    {
        if (!replaced && !stage && scene == null) return;
        theme.Dispose();
        if (stage) stage.SetActive(false);
        if (replaced)
        {
            replaced = false;
            if (mars) mars.SetActive(hadMars);
            if (dust) dust.SetActive(hadDust);
            if (sun) { sun.color = daylight; sun.intensity = intensity; }
        }
        sound?.Dispose();
        sound = null;
        surf?.Dispose();
        surf = null;
        crest?.Dispose();
        crest = null;
        Object.Destroy(stage);
        Object.Destroy(horizon);
        Object.Destroy(panorama);
        Object.Destroy(sky);
        scene = null;
        stage = null;
        horizon = null;
        panorama = null;
        sky = null;
    }
}
