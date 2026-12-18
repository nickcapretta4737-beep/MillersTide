using System;
using Assets.Scripts.Objects;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

internal sealed class TideLightningVisuals : IDisposable
{
    internal const float Duration = 0.36f;
    private const float ContactDuration = 0.28f;
    private const float StrikeClearance = 0.11f;
    private const float BackdropClearance = 0.70f;
    private const float ImpactLightRange = 19f;
    private const float ImpactLightGain = 8f;
    private const int BranchCount = 3;
    private const int SparkCount = 9;
    private readonly int tintId = Shader.PropertyToID("_Color");
    private readonly Vector3[] trunk = new Vector3[17];
    private readonly Vector3[][] branches = { new Vector3[9], new Vector3[9], new Vector3[9] };
    private readonly LineRenderer[] lines = new LineRenderer[BranchCount + 1];
    private readonly Vector3[] sparkVelocity = new Vector3[SparkCount];
    private readonly Vector3[] sparkVertices = new Vector3[SparkCount * 4];
    private readonly GameObject root;
    private readonly MeshRenderer cloud;
    private readonly MeshRenderer contact;
    private readonly MeshRenderer sparks;
    private readonly Light impactLight;
    private readonly Mesh flashMesh;
    private readonly Mesh sparkMesh;
    private readonly Texture2D channelTexture;
    private readonly Texture2D cloudTexture;
    private readonly Material channelMaterial;
    private readonly Material cloudMaterial;
    private readonly Material contactMaterial;
    private readonly Material sparkMaterial;
    private int activeSeed;
    private int activeLayer = -1;
    private bool activeGroundedImpact;
    private Vector3 activeNormal;
    private bool haveStrike;

    internal TideLightningVisuals()
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported)
            throw new InvalidOperationException("Miller's Tide lightning needs the stock transparent sprite shader.");

        try
        {
            channelTexture = CreateChannelTexture();
            cloudTexture = CreateCloudTexture();
            channelMaterial = CreateMaterial(shader, channelTexture, (int)RenderQueue.Transparent - 14);
            cloudMaterial = CreateMaterial(shader, cloudTexture, (int)RenderQueue.Transparent - 15);
            contactMaterial = CreateMaterial(shader, cloudTexture, (int)RenderQueue.Transparent - 13);
            sparkMaterial = CreateMaterial(shader, channelTexture, (int)RenderQueue.Transparent - 12);
            root = new GameObject("Miller's Tide lightning") { hideFlags = HideFlags.HideAndDontSave };
            root.SetActive(false);
            lines[0] = AddLine("Main channel", 3.7f, 0.40f, 1f, trunk.Length);
            for (int i = 0; i < BranchCount; i++)
                lines[i + 1] = AddLine("Lightning branch", 1.85f - 0.16f * i, 0.12f, 0.75f, branches[i].Length);

            flashMesh = new Mesh { name = "Lightning flash billboard", hideFlags = HideFlags.HideAndDontSave };
            flashMesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f)
            };
            flashMesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
            var white = new Color32(255, 255, 255, 255);
            flashMesh.colors32 = new[] { white, white, white, white };
            flashMesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            cloud = AddMesh("Cloud flash", flashMesh, cloudMaterial);
            contact = AddMesh("Lightning contact flash", flashMesh, contactMaterial);
            sparkMesh = CreateSparkMesh();
            sparks = AddMesh("Lightning contact sparks", sparkMesh, sparkMaterial);
            impactLight = AddChild("Lightning ground light").AddComponent<Light>();
            impactLight.type = LightType.Point;
            impactLight.range = ImpactLightRange;
            impactLight.color = new Color(0.79f, 0.87f, 1f);
            impactLight.shadows = LightShadows.None;
            impactLight.renderMode = LightRenderMode.ForcePixel;
            impactLight.enabled = false;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Update(Camera camera, int layer, Vector3 strikePosition, int seed, float secondsAfterStrike,
        bool groundedImpact, Vector3 impactNormal, float duration)
    {
        if (!camera || layer < 0 || !(secondsAfterStrike >= 0f && secondsAfterStrike < duration))
        {
            Hide();
            return;
        }

        Vector3 normal = ResolveImpactNormal(groundedImpact, impactNormal);
        if (!haveStrike || seed != activeSeed || root.transform.position != strikePosition ||
            groundedImpact != activeGroundedImpact || normal != activeNormal)
        {
            BuildStrike(seed, trunk, branches, groundedImpact, normal);
            lines[0].SetPositions(trunk);
            for (int i = 0; i < BranchCount; i++)
                lines[i + 1].SetPositions(branches[i]);
            root.transform.position = strikePosition;
            haveStrike = true;
            activeSeed = seed;
            activeGroundedImpact = groundedImpact;
            activeNormal = normal;
            float width = groundedImpact ? 176f : Mathf.Lerp(135f, 218f, BackdropStrength(duration));
            cloud.transform.localScale = new Vector3(width, width * 0.64f, 1f);
            if (groundedImpact)
            {
                impactLight.transform.localPosition = normal * 1.35f + Vector3.up * 0.32f;
                BuildSparkVelocities(seed, normal, sparkVelocity);
            }
        }

        if (activeLayer != layer)
        {
            activeLayer = layer;
            root.layer = layer;
            cloud.gameObject.layer = layer;
            contact.gameObject.layer = layer;
            sparks.gameObject.layer = layer;
            impactLight.gameObject.layer = layer;
            foreach (LineRenderer line in lines)
                line.gameObject.layer = layer;
        }

        float channel;
        float cloudAlpha;
        SampleFlash(secondsAfterStrike, duration, groundedImpact, out channel, out cloudAlpha);
        channelMaterial.SetColor(tintId, new Color(0.91f, 0.95f, 1f, channel));
        cloudMaterial.SetColor(tintId, new Color(0.68f, 0.80f, 1f,
            Mathf.Clamp01(cloudAlpha * (groundedImpact ? 2.35f : 1.9f))));

        Vector3 top = strikePosition + trunk[0];
        Vector3 away = (top - camera.transform.position).normalized;
        cloud.transform.SetPositionAndRotation(top + 12f * away, Quaternion.LookRotation(away, camera.transform.up));
        DrawImpact(camera, secondsAfterStrike);
        if (!root.activeSelf)
            root.SetActive(true);
    }

    internal void Hide()
    {
        haveStrike = false;
        if (impactLight && impactLight.enabled)
            impactLight.enabled = false;
        if (root && root.activeSelf)
            root.SetActive(false);
    }

    internal static float EvaluateSkyFlash(float age, float duration, bool groundedImpact)
    {
        if (!(age >= 0f && age < duration))
            return 0f;

        SampleFlash(age, duration, groundedImpact, out float channel, out float glow);
        float reach = groundedImpact ? 1f : Mathf.Lerp(0.44f, 0.86f, BackdropStrength(duration));
        return Mathf.Clamp01(reach * (0.26f * channel + 2.45f * glow));
    }

    private static void SampleFlash(float age, float duration, bool groundedImpact, out float channel, out float glow)
    {
        if (groundedImpact)
            EvaluateFlash(age, out channel, out glow);
        else
            TideBackdropLightning.Evaluate(age, duration, out channel, out glow);
    }

    private static float BackdropStrength(float duration) =>
        Mathf.InverseLerp(TideBackdropLightning.MinimumDuration, TideBackdropLightning.MaximumDuration, duration);

    internal static Vector3 ResolveImpactNormal(bool groundedImpact, Vector3 impactNormal)
    {
        // Invalid normals can come from a missing target. Fall back to the ocean plane normal.
        float lengthSquared = impactNormal.sqrMagnitude;
        return groundedImpact && lengthSquared > 0.01f && lengthSquared < 1000f ? impactNormal.normalized : Vector3.up;
    }

    internal static void BuildStrike(int seed, Vector3[] main, Vector3[][] branches, bool groundedImpact, Vector3 normal)
    {
        var random = new System.Random(seed);
        float angle = Between(random, 0f, 2f * Mathf.PI);
        float slant = Between(random, 15f, 42f);
        Vector3 head = new Vector3(slant * Mathf.Cos(angle), Between(random, 128f, 195f), slant * Mathf.Sin(angle));
        Vector3 endpoint = groundedImpact ? normal * StrikeClearance : Vector3.up * BackdropClearance;
        BendChannel(main, head, endpoint, 23f, random);

        for (int i = 0; i < branches.Length; i++)
        {
            int join = 4 + 3 * i + random.Next(0, 2);
            Vector3 start = main[join];
            float bearing = angle + 2.4f * (i + 1) + Between(random, -0.38f, 0.38f);
            float reach = Between(random, 24f, 57f);
            float fall = Mathf.Min(start.y - 12f, Between(random, 17f, 47f));
            Vector3 end = start + new Vector3(reach * Mathf.Cos(bearing), -fall, reach * Mathf.Sin(bearing));
            BendChannel(branches[i], start, end, 7f, random);
        }
    }

    private void DrawImpact(Camera camera, float age)
    {
        EvaluateImpactFlash(age, out float glow, out float sparkAlpha);
        UpdateImpactLight(camera, glow);
        contact.enabled = activeGroundedImpact && glow > 0f;
        sparks.enabled = activeGroundedImpact && sparkAlpha > 0f;
        if (contact.enabled)
        {
            Vector3 center = root.transform.position + activeNormal * 0.20f;
            Vector3 away = center - camera.transform.position;
            Quaternion rotation = away.sqrMagnitude > 0.001f
                ? Quaternion.LookRotation(away, camera.transform.up) : camera.transform.rotation;
            contact.transform.SetPositionAndRotation(center, rotation);
            float spread = Mathf.Lerp(1.18f, 3.40f, Mathf.InverseLerp(0f, 0.17f, age));
            contact.transform.localScale = new Vector3(spread, spread * 0.67f, 1f);
            contactMaterial.SetColor(tintId, new Color(1f, 0.94f, 0.82f, Mathf.Clamp01(1.30f * glow)));
        }

        if (!sparks.enabled)
            return;

        Vector3 observer = camera.transform.position - root.transform.position;
        float tailAge = Mathf.Max(0f, age - 0.063f);
        for (int i = 0; i < sparkVelocity.Length; i++)
        {
            Vector3 tip = SparkPosition(sparkVelocity[i], activeNormal, age);
            Vector3 tail = SparkPosition(sparkVelocity[i], activeNormal, tailAge);
            Vector3 across = Vector3.Cross(tip - tail, observer - tip).normalized;
            if (across.sqrMagnitude < 0.5f)
                across = camera.transform.right;
            across *= 0.12f - i * 0.007f;
            int first = i * 4;
            sparkVertices[first] = tip - across;
            sparkVertices[first + 1] = tip + across;
            sparkVertices[first + 2] = tail - 0.4f * across;
            sparkVertices[first + 3] = tail + 0.4f * across;
        }
        sparkMesh.SetVertices(sparkVertices, 0, sparkVertices.Length, MeshUpdateFlags.DontRecalculateBounds);
        sparkMaterial.SetColor(tintId, new Color(1f, 0.77f, 0.48f, sparkAlpha));
    }

    private void UpdateImpactLight(Camera camera, float glow)
    {
        // Light the world models and terrain while leaving the user interface and thumbnail layers alone.
        const float minimumVisibleGlow = 0.014f;
        int worldMask = (1 << (int)Layers.Default) | (1 << (int)Layers.Terrain) |
            (1 << (int)Layers.Player) | (1 << (int)Layers.PlayerRagdoll);
        int mask = worldMask & camera.cullingMask;
        bool visible = activeGroundedImpact && glow > minimumVisibleGlow && mask != 0;
        if (impactLight.enabled != visible)
            impactLight.enabled = visible;
        if (!visible)
            return;

        if (impactLight.cullingMask != mask)
            impactLight.cullingMask = mask;
        impactLight.intensity = ImpactLightGain * glow;
    }

    internal static void EvaluateImpactFlash(float age, out float glow, out float sparks)
    {
        glow = 0f;
        sparks = 0f;
        if (!(age >= 0f && age < ContactDuration))
            return;

        float fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.15f, ContactDuration, age));
        float echo = age >= 0.145f ? 0.24f * Mathf.Exp(-(age - 0.145f) / 0.046f) : 0f;
        glow = (0.88f * Mathf.Exp(-age / 0.041f) + echo) * fade;
        sparks = Mathf.InverseLerp(0f, 0.027f, age) * fade;
    }

    internal static void BuildSparkVelocities(int seed, Vector3 normal, Vector3[] velocities)
    {
        var random = new System.Random(seed ^ 0x4ca91e57);
        Vector3 tangent = Vector3.Cross(normal, Mathf.Abs(normal.y) > 0.95f ? Vector3.forward : Vector3.up).normalized;
        Vector3 bitangent = Vector3.Cross(normal, tangent);
        float rotation = Between(random, 0f, 2f * Mathf.PI);
        for (int i = 0; i < velocities.Length; i++)
        {
            float angle = rotation + i * 2f * Mathf.PI / velocities.Length + Between(random, -0.25f, 0.25f);
            Vector3 spread = Mathf.Cos(angle) * tangent + Mathf.Sin(angle) * bitangent;
            velocities[i] = spread * Between(random, 7f, 16f) + normal * Between(random, 3f, 9f);
        }
    }

    internal static Vector3 SparkPosition(Vector3 velocity, Vector3 normal, float age)
    {
        Vector3 point = StrikeClearance * normal + age * velocity - Vector3.up * (9f * age * age);
        float height = Vector3.Dot(point, normal);
        return point + normal * Mathf.Max(0f, StrikeClearance - height);
    }

    private static void BendChannel(Vector3[] points, Vector3 start, Vector3 end, float spread, System.Random random)
    {
        points[0] = start;
        int segments = points.Length - 1;
        points[segments] = end;
        for (int span = segments; span >= 2; span /= 2)
        {
            for (int i = 0; i < segments; i += span)
            {
                Vector3 bend = new Vector3(Between(random, -spread, spread), 0f, Between(random, -spread, spread));
                points[i + span / 2] = (points[i] + points[i + span]) * 0.5f + bend;
            }
            spread *= 0.57f;
        }
    }

    internal static void EvaluateFlash(float seconds, out float channel, out float cloudAlpha)
    {
        channel = 0f;
        cloudAlpha = 0f;
        if (!(seconds >= 0f && seconds < Duration))
            return;

        float first = Mathf.Exp(-seconds / 0.038f);
        float echo = seconds >= 0.145f ? 0.66f * Mathf.Exp(-(seconds - 0.145f) / 0.035f) : 0f;
        float fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.255f, Duration, seconds));
        channel = Mathf.Max(first, echo) * fade;
        cloudAlpha = (0.125f * first + 0.15f * echo + 0.050f * Mathf.Exp(-seconds / 0.11f)) * fade;
    }

    private LineRenderer AddLine(string name, float width, float tipWidth, float alpha, int pointCount)
    {
        var line = AddChild(name).AddComponent<LineRenderer>();
        ConfigureRenderer(line, channelMaterial);
        line.useWorldSpace = false;
        line.alignment = LineAlignment.View;
        line.positionCount = pointCount;
        line.numCornerVertices = 2;
        line.numCapVertices = 2;
        line.widthMultiplier = width;
        line.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.7f, 0.88f), new Keyframe(1f, tipWidth));
        line.startColor = new Color(1f, 1f, 1f, alpha);
        line.endColor = new Color(1f, 1f, 1f, alpha * 0.77f);
        return line;
    }

    private GameObject AddChild(string name)
    {
        var child = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
        child.transform.SetParent(root.transform, false);
        return child;
    }

    private MeshRenderer AddMesh(string name, Mesh mesh, Material material)
    {
        GameObject child = AddChild(name);
        child.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = child.AddComponent<MeshRenderer>();
        ConfigureRenderer(renderer, material);
        return renderer;
    }

    private Mesh CreateSparkMesh()
    {
        var mesh = new Mesh { name = "Lightning contact trails", hideFlags = HideFlags.HideAndDontSave };
        mesh.MarkDynamic();
        var uvs = new Vector2[sparkVertices.Length];
        var colors = new Color32[sparkVertices.Length];
        var indices = new int[SparkCount * 6];
        var bright = new Color32(255, 255, 255, 255);
        var falling = new Color32(255, 255, 255, 62);
        for (int i = 0; i < SparkCount; i++)
        {
            int first = i * 4;
            uvs[first] = Vector2.zero;
            uvs[first + 1] = Vector2.up;
            uvs[first + 2] = Vector2.right;
            uvs[first + 3] = Vector2.one;
            colors[first] = bright;
            colors[first + 1] = bright;
            colors[first + 2] = falling;
            colors[first + 3] = falling;
            int triangle = i * 6;
            indices[triangle] = first;
            indices[triangle + 1] = first + 2;
            indices[triangle + 2] = first + 1;
            indices[triangle + 3] = first + 1;
            indices[triangle + 4] = first + 2;
            indices[triangle + 5] = first + 3;
        }
        mesh.vertices = sparkVertices;
        mesh.uv = uvs;
        mesh.colors32 = colors;
        mesh.triangles = indices;
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 14f);
        return mesh;
    }

    private static void ConfigureRenderer(Renderer renderer, Material material)
    {
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    private static Material CreateMaterial(Shader shader, Texture2D texture, int queue) => new Material(shader)
    {
        name = texture.name,
        hideFlags = HideFlags.HideAndDontSave,
        mainTexture = texture,
        renderQueue = queue
    };

    private static Texture2D CreateChannelTexture()
    {
        const int profileSize = 64;
        var pixels = new Color32[2 * profileSize];
        for (int row = 0; row < profileSize; row++)
        {
            float middle = 1f - Mathf.Abs(2f * row / (profileSize - 1f) - 1f);
            float core = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.76f, 0.94f, middle));
            var color = Color.Lerp(new Color(0.33f, 0.61f, 1f), Color.white, core);
            color.a = Mathf.Max(core, middle * middle * 0.55f);
            pixels[2 * row] = color;
            pixels[2 * row + 1] = color;
        }
        return MakeTexture("Lightning channel", 2, profileSize, pixels);
    }

    private static Texture2D CreateCloudTexture()
    {
        const int size = 32;
        var pixels = new Color32[size * size];
        for (int row = 0; row < size; row++)
        {
            for (int column = 0; column < size; column++)
            {
                float x = 2f * column / (size - 1f) - 1f;
                float y = 2f * row / (size - 1f) - 1f;
                float amount = Mathf.Max(0f, 1f - x * x - y * y);
                pixels[row * size + column] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * amount * amount * amount));
            }
        }
        return MakeTexture("Lightning around clouds", size, size, pixels);
    }

    private static Texture2D MakeTexture(string name, int width, int height, Color32[] pixels)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            name = name,
            hideFlags = HideFlags.HideAndDontSave,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    private static float Between(System.Random random, float min, float max) => min + (max - min) * (float)random.NextDouble();

    public void Dispose()
    {
        Hide();
        Object.Destroy(root);
        Object.Destroy(flashMesh);
        Object.Destroy(sparkMesh);
        Object.Destroy(channelMaterial);
        Object.Destroy(cloudMaterial);
        Object.Destroy(contactMaterial);
        Object.Destroy(sparkMaterial);
        Object.Destroy(channelTexture);
        Object.Destroy(cloudTexture);
    }
}
