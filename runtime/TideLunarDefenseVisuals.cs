using System;
using System.Collections.Generic;
using System.IO;
using Assets.Scripts.Objects.Pipes;
using UnityEngine;
using UnityEngine.Rendering;
using static MillersTide.TideLightningRodVisuals;
using Stage = MillersTide.TideLunarDefenseMesh.Stage;
using Object = UnityEngine.Object;

namespace MillersTide;

internal static class TideLunarDefenseVisuals
{
    private enum Finish { Body, Carbon, Steel, Amber, Copper, Ceramic, Lens }
    internal static Shader Fallback;
    private static Material[] materials;
    private static readonly string Directory = Path.Combine(Path.GetDirectoryName(typeof(TideLunarDefense).Assembly.Location)
        ?? "", "GameData", "Worlds", "MillerTide", "Turret");

    private static Texture2D Load(string file, bool linear = false, bool mipmaps = true)
    {
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, mipmaps, linear)
        {
            name = "Lunar Defense " + file,
            filterMode = FilterMode.Trilinear, anisoLevel = 4,
            wrapMode = TextureWrapMode.Clamp
        };
        try
        {
            if (ImageConversion.LoadImage(texture, File.ReadAllBytes(Path.Combine(Directory, file)), true))
                return texture;
            throw new InvalidDataException("Failed to decode " + file);
        }
        catch
        {
            Object.Destroy(texture);
            throw;
        }
    }

    private static Material[] Palette()
    {
        if (materials != null) return materials;
        var shader = FindShader("Standard") ?? FindShader("Legacy Shaders/Diffuse") ?? FindShader("Sprites/Default") ?? Fallback;
        if (!shader) throw new InvalidOperationException("Lunar laser material shader unavailable.");
        var body = Material(shader, "Lunar turret", new Color32(159, 70, 40, 255), .32f, .48f);
        if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
        {
            try
            {
                body.mainTexture = Load("Albedo.jpg");
                body.color = Color.white;
                if (body.HasProperty("_MetallicGlossMap"))
                {
                    var mask = Load("Metallic.png", linear: true);
                    body.SetTexture("_MetallicGlossMap", mask);
                    body.SetTexture("_OcclusionMap", mask);
                    body.SetFloat("_GlossMapScale", 1f);
                    body.EnableKeyword("_METALLICGLOSSMAP");
                }
                if (body.HasProperty("_BumpMap"))
                {
                    body.SetTexture("_BumpMap", Load("Normal.png", linear: true));
                    body.EnableKeyword("_NORMALMAP");
                }
            }
            catch (Exception error)
            {
                Debug.LogWarning($"Miller's Tide turret texture missing or damaged. {error.Message}");
            }
        }
        return materials = new[]
        {
            body,
            Material(shader, "Graphite", new Color32(30, 42, 56, 255), .26f, .28f),
            Material(shader, "Cold steel", new Color32(126, 151, 167, 255), .60f, .53f),
            Material(shader, "Switch orange", new Color32(250, 106, 20, 255), .09f, .36f),
            Material(shader, "Copper", new Color32(198, 100, 52, 255), .58f, .65f),
            Material(shader, "Ceramic", new Color32(228, 230, 216, 255), .16f, .43f),
            Material(shader, "Sapphire lens", new Color32(57, 206, 237, 255), .34f, .92f)
        };
    }

    internal static TideLunarDefenseMesh LoadTurret()
    {
        // Dedicated servers only need stage objects and the physical colliders.
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return null;
        try { return new TideLunarDefenseMesh(Path.Combine(Directory, "Defense.mesh")); }
        catch (Exception error)
        {
            // A partial installation must still register both native prefab IDs.
            Debug.LogWarning($"Miller's Tide turret mesh unavailable. Using a simple model. {error.Message}");
            return null;
        }
    }

    internal static GameObject Create(Transform parent, Stage stage, TideLunarDefenseMesh data)
    {
        var palette = Palette();
        string name = $"Lunar Defense Laser {stage}";
        if (data == null)
        {
            var proxy = new ModelBuilder<Finish>(palette);
            proxy.Box(new(0, -.9f, 0), new(1.33f, .20f, 1.04f), Finish.Carbon);
            if (stage != Stage.Wreck) proxy.Box(new(0, -.715f, 0), new(.69f, .215f, .69f), Finish.Steel);
            if (stage is Stage.Housing or Stage.Ready)
                proxy.Box(new(0, -.32f, 0), new(.80f, .56f, .59f), Finish.Body);
            if (stage == Stage.Ready)
            {
                var tip = TideLunarDefense.Muzzle;
                proxy.Tube(tip - Vector3.right * .60f, tip, .06f, .05f, 12, Finish.Steel);
                proxy.Box(new(0, -.84f, .59f), new(.34f, .32f, .18f), Finish.Carbon);
                proxy.Box(TideLunarDefense.Switch, new(.20f, .10f, .06f), Finish.Amber);
                proxy.Box(new(0, -.873f, .684f), new(.105f, .065f, .008f), Finish.Ceramic);
                var plug = TideLunarDefense.CableContact(.50f);
                proxy.Tube(plug + Vector3.back * .10f, plug, .035f, .035f, 12, Finish.Copper);
            }
            return AddRenderer(parent, name, proxy.Build(name), true);
        }

        var mesh = new Mesh { name = name, vertices = data.Vertices, normals = data.Normals, uv = data.UV };
        var surfaces = data.Surfaces(stage);
        var finishes = new List<Material>();
        mesh.subMeshCount = Array.FindAll(surfaces, indices => indices != null).Length;
        for (int i = 0; i < surfaces.Length; i++)
        {
            if (surfaces[i] == null) continue;
            mesh.SetTriangles(surfaces[i], finishes.Count, calculateBounds: false);
            finishes.Add(palette[i]);
        }
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        return AddRenderer(parent, name, new Model(mesh, finishes.ToArray()), true);
    }

    internal static void AddIndicator(Device laser, Renderer panel)
    {
        // Only the bolt label uses ceramic on the wired model. Locate the
        // actual slot since the fallback mesh omits unused finishes.
        var finishes = panel.sharedMaterials;
        int slot = Array.IndexOf(finishes, Palette()[(int)Finish.Ceramic]);
        if (slot < 0) return;
        var shader = FindShader("Unlit/Color") ?? finishes[slot].shader;
        var lamp = Material(shader, "Laser ready indicator", new Color32(38, 63, 62, 255), 0f, .2f);
        if (lamp.HasProperty("_EmissionColor")) lamp.EnableKeyword("_EMISSION");
        finishes[slot] = lamp;
        panel.sharedMaterials = finishes;
        panel.gameObject.AddComponent<TideLunarDefenseIndicator>().Bind(laser, panel, slot);
    }

    internal static void Kit(Transform parent)
    {
        var model = new ModelBuilder<Finish>(Palette());
        model.Box(Vector3.zero, new(.35f, .13f, .21f), Finish.Carbon);
        model.Box(new(0, .043f, 0), new(.36f, .06f, .218f), Finish.Ceramic);
        foreach (float x in new[] { -.132f, .132f })
            model.Box(new(x, .005f, 0), new(.034f, .148f, .228f), Finish.Amber);
        model.Tube(new(0, .073f, 0), new(0, .086f, 0), .068f, .068f, 16, Finish.Lens);
        model.Ring(new(0, .073f, 0), new(0, .09f, 0), .081f, .058f, 16, Finish.Carbon);
        AddRenderer(parent, "Laser optical case", model.Build("Laser optical case"), false);
    }

    internal static Sprite Icon(bool kit)
    {
        if (!kit)
        {
            try
            {
                var texture = Load("Icon.png", mipmaps: false);
                return Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f, .5f), texture.width);
            }
            catch (Exception error)
            {
                Debug.LogWarning($"Miller's Tide turret thumbnail unavailable. {error.Message}");
            }
        }

        const int size = 64;
        var pixels = new Color32[size * size];
        void RectFill(int x, int y, int w, int h, Color32 color) =>
            FillIconFace(pixels, size, color, new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h));
        var dark = new Color32(27, 42, 59, 255);
        var amber = new Color32(253, 119, 28, 255);
        RectFill(4, 13, 56, 32, dark);
        RectFill(4, 22, 56, 24, new Color32(227, 232, 226, 255));
        RectFill(10, 12, 6, 35, amber);
        RectFill(48, 12, 6, 35, amber);
        RectFill(22, 25, 20, 18, dark);
        RectFill(26, 28, 12, 12, new Color32(46, 222, 250, 255));
        return CreateIcon(pixels, size, kit ? "Lunar Defense Laser kit" : "Lunar Defense Laser");
    }
}
