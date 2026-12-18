using UnityEngine;
using UnityEngine.Rendering;
using static MillersTide.TideLightningRodVisuals;

namespace MillersTide;

internal static partial class TideOverflowVisuals
{
    // One shared, mipmapped moulding. UVs span both the flange and the moving disk.
    private static void StampLid(Material green)
    {
        const int size = 384;
        var ink = new bool[size * size];
        var pixels = new Color32[ink.Length];
        for (int i = 0; i < ink.Length; i++)
        {
            float x = (i % size + .5f) * 2f / size - 1f;
            float z = (i / size + .5f) * 2f / size - 1f;
            float radius = Mathf.Sqrt(x * x + z * z);
            if (radius > .7f && radius < .90f)
            {
                string label = z < 0 ? "POP-UP" : "OVERFLOW";
                int row = (int)((z < 0 ? radius - .70f : .90f - radius) * 35f);
                int column = Mathf.FloorToInt(Mathf.Atan2(x, Mathf.Abs(z)) * 28f + label.Length * 3f - .5f);
                if (column >= 0 && column < label.Length * 6 && column % 6 < 5 && row < 7)
                    ink[i] = (Glyph(label[column / 6])[column % 6] & (1 << row)) != 0;
                if (Mathf.Abs(z) < .035f && radius > .765f && radius < .835f) ink[i] = true;
            }
            else if (radius < .54f)
            {
                // A drop over two ripples, with a glint recessed into its left edge.
                float drop = x * x + (z - .067f) * (z - .067f);
                float wave = z + .211f - .033f * Mathf.Sin(15f * x);
                ink[i] = (z < .163f ? drop < .037f : Mathf.Abs(x) < (.43f - z) * .628f)
                    && !(x < -.035f && z < .07f && drop > .012f && drop < .02f)
                    || Mathf.Abs(x) < .383f && Mathf.Abs(wave) < .021f
                    || Mathf.Abs(x) < .247f && Mathf.Abs(wave + .097f) < .021f;
            }
        }

        var grain = new System.Random(614);
        for (int i = 0; i < ink.Length; i++)
        {
            bool bevel = i > size && ink[i - size - 1] != ink[i];
            float shade = (ink[i] ? bevel ? .38f : .62f : bevel ? 1.45f : 1f) + grain.Next(-7, 8) * .01f;
            Color c = colors[(int)Finish.Green];
            pixels[i] = new Color(c.r * shade, c.g * shade, c.b * shade);
        }
        green.mainTexture = Surface("Overflow lid moulding", pixels, size);
        green.color = Color.white;
    }

    private static Texture2D Surface(string name, Color32[] pixels, int size)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            name = name, filterMode = FilterMode.Trilinear, anisoLevel = 4, wrapMode = TextureWrapMode.Clamp
        };
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        return texture;
    }

    // Five columns of seven bits each, top to bottom.
    private static string Glyph(char c) => c switch
    {
        'P' => "\x7f\x09\x09\x09\x06", 'O' => "\x3e\x41\x41\x41\x3e",
        'U' => "\x3f\x40\x40\x40\x3f", 'V' => "\x1f\x20\x40\x20\x1f",
        'E' => "\x7f\x49\x49\x49\x41", 'R' => "\x7f\x09\x19\x29\x46",
        'F' => "\x7f\x09\x09\x09\x01", 'L' => "\x7f\x40\x40\x40\x40",
        'W' => "\x3f\x40\x38\x40\x3f", _ => "\x08\x08\x08\x08\x08"
    };

    // The pipe kit shows this three-quarter view in the construction selector.
    internal static Sprite StructureIcon()
    {
        if (icon) return icon;
        const int size = 96;
        var pixels = new Color32[size * size];
        Color32 dark = new(20, 27, 34, 255), light = new(163, 183, 195, 255);
        Color32 green = new(100, 166, 87, 255), edge = new(52, 90, 51, 255);
        void Oval(float x, float y, float rx, float ry, Color32 low, Color32 high)
        {
            for (int j = 0; j < size; j++)
            for (int i = 0; i < size; i++)
            {
                float u = (i - x) / rx, v = (j - y) / ry;
                if (u * u + v * v <= 1f)
                    pixels[j * size + i] = Color32.Lerp(low, high, .48f - u * .27f + v * .37f);
            }
        }
        for (int i = 0; i <= 30; i++)
        {
            float t = i / 30f;
            Oval(55 - 22 * t * t, 70 - 42 * t * (2 - t), 24, 22, dark, new(108, 129, 151, 255));
        }
        Oval(34, 30, 22, 24, dark, light);
        Oval(31, 29, 22, 24, colors[3], new(113, 210, 252, 255));
        Oval(26, 27, 22, 24, dark, light);
        Oval(26, 27, 18, 20, colors[0], dark);
        Oval(55, 67, 38, 19, dark, edge);
        Oval(55, 71, 38, 19, edge, new(174, 214, 136, 255));
        Oval(55, 71, 25, 13, dark, edge);
        Oval(55, 72, 23, 11, green, new(161, 205, 133, 255));
        FillIconFace(pixels, size, edge, new(49, 72), new(55, 79), new(61, 72), new(55, 70));
        Oval(55, 72, 6, 3, edge, edge);
        Oval(55, 66, 9, 1, edge, edge);
        return icon = CreateIcon(pixels, size, "Pop-up overflow icon");
    }

    private static Model sheet;
    private static Material spray, vapour;

    private static Texture2D RunoffTexture()
    {
        const int size = 128;
        var pixels = new Color32[size * size];
        for (int i = 0; i < pixels.Length; i++)
        {
            float x = (i % size + .5f) * 2f / size - 1f, z = (i / size + .5f) * 2f / size - 1f;
            float radius = Mathf.Sqrt(x * x + z * z), angle = Mathf.Atan2(x, z);
            float strand = .5f + .27f * Mathf.Sin(17f * angle + 3f * radius) + .23f * Mathf.Cos(29f * angle);
            float edge = Mathf.Clamp01((.81f + strand * .21f - radius) * 9f);
            float foam = Mathf.Clamp01(1f - 21f * Mathf.Abs(radius - .586f + .065f * strand));
            Color c = Color.Lerp(new(.16f, .56f, .72f), new(.85f, .97f, 1f), strand * .52f + foam * .61f);
            c.a = edge * (.51f + .3f * strand + .14f * foam);
            pixels[i] = c;
        }
        return Surface(Water, pixels, size);
    }

    // Created only on a client's first spill. The sheet and spray ride the
    // installed housing, so despawning that structure also removes its runoff.
    private static void CreateRunoff(Transform parent)
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
        if (sheet == null)
        {
            var shader = FindShader("Sprites/Default");
            if (!shader) return;
            var water = new Material(shader) { name = Water, mainTexture = RunoffTexture() };
            var lip = new Profile(RunoffRadius);
            lip.Trace(Finish.Inlet, (.218f, .092f), (.236f, .095f), (.234f, .129f),
                (.228f, .16f), (.214f, RunoffRadius));
            sheet = new Model(lip.Build(Water, null).Mesh, new[] { water });
            const int size = 32;
            var pixels = new Color32[size * size];
            for (int i = 0; i < pixels.Length; i++)
            {
                float x = (i % size + .5f) / size - .5f, y = (i / size + .5f) / size - .5f;
                pixels[i] = new Color(.76f, .93f, 1f, Mathf.Clamp01(1f - 4f * (x * x + y * y)));
            }
            spray = new Material(shader) { name = "Overflow droplets", mainTexture = Surface("Runoff bead", pixels, size) };
        }

        var film = AddRenderer(parent, Water, sheet, castShadows: false);
        var drops = CreateParticles(film.transform, "Runoff droplets", spray);
        var main = drops.main;
        main.maxParticles = 96;
        main.startLifetime = new ParticleSystem.MinMaxCurve(.13f, .23f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(.85f, 1.28f);
        main.startSize = new ParticleSystem.MinMaxCurve(.011f, .024f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(.4f, .8f, .95f, .6f), Color.white);
        main.gravityModifier = 1f;
        var shape = drops.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = .127f;
        shape.radiusThickness = 0;
        var emission = drops.emission;
        emission.rateOverTime = 380;
        var renderer = drops.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.lengthScale = 3.5f;
        renderer.velocityScale = .012f;
        drops.gameObject.SetActive(true);
    }

    // Gas escapes under the same cap, but in short, rising, colourless puffs.
    // A sustained vent repeats the puff without needing a per-frame script.
    private static void CreateMist(Transform parent)
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
        if (!vapour)
        {
            var shader = FindShader("Sprites/Default");
            if (!shader) return;
            const int size = 48;
            var pixels = new Color32[size * size];
            for (int i = 0; i < pixels.Length; i++)
            {
                float x = (i % size + .5f) * 2f / size - 1f, y = (i / size + .5f) * 2f / size - 1f;
                float falloff = Mathf.Clamp01(1f - x * x - y * y);
                float wisp = .78f + .14f * Mathf.Sin(8f * x + 5f * y) + .08f * Mathf.Cos(17f * y - 6f * x);
                pixels[i] = new Color(1f, 1f, 1f, falloff * falloff * wisp);
            }
            vapour = new Material(shader) { name = Gas, mainTexture = Surface("Gas mist", pixels, size) };
        }

        var mist = CreateParticles(parent, Gas, vapour);
        var main = mist.main;
        main.duration = .85f;
        main.maxParticles = 20;
        main.startLifetime = new ParticleSystem.MinMaxCurve(.29f, .47f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(.52f, .88f);
        main.startSize = new ParticleSystem.MinMaxCurve(.17f, .24f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, 2f * Mathf.PI);
        main.gravityModifier = 0f;
        var shape = mist.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 53f;
        shape.radius = .10f;
        shape.radiusThickness = .07f;
        var emission = mist.emission;
        emission.rateOverTime = 0;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 18) });
        var growth = mist.sizeOverLifetime;
        growth.enabled = true;
        growth.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, .22f, 1f, 1f));
        var fade = mist.colorOverLifetime;
        fade.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(.55f, 0f), new GradientAlphaKey(.42f, .32f), new GradientAlphaKey(0f, 1f) });
        fade.color = new ParticleSystem.MinMaxGradient(gradient);
        mist.gameObject.SetActive(true);
    }

    private static ParticleSystem CreateParticles(Transform parent, string name, Material material)
    {
        var source = new GameObject(name) { layer = parent.gameObject.layer };
        source.SetActive(false);
        source.transform.SetParent(parent, false);
        source.transform.localPosition = LocalOutlet + Vector3.up * .012f;
        source.transform.localRotation = Quaternion.Euler(-90, 0, 0);
        var particles = source.AddComponent<ParticleSystem>();
        var main = particles.main;
        main.playOnAwake = true;
        main.loop = true;
        var renderer = source.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return particles;
    }
}
