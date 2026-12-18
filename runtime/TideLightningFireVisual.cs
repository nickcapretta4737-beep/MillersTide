using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

internal sealed class TideLightningFireVisual : IDisposable
{
    internal const float Duration = 4.8f;
    private readonly GameObject root;
    private readonly ParticleSystem flames;
    private readonly Material material;
    private readonly Texture2D flameTexture;

    internal TideLightningFireVisual()
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported)
            throw new InvalidOperationException("The lightning flame needs the stock sprite shader.");

        try
        {
            flameTexture = CreateFlameTexture();
            material = new Material(shader)
            {
                name = "Miller's Tide strike flame",
                hideFlags = HideFlags.HideAndDontSave,
                mainTexture = flameTexture,
                renderQueue = (int)RenderQueue.Transparent + 6
            };
            root = new GameObject("Miller's Tide strike flame") { hideFlags = HideFlags.HideAndDontSave };
            root.SetActive(false);
            flames = root.AddComponent<ParticleSystem>();
            root.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);

            var main = flames.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 4f;
            main.maxParticles = 18;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.40f, 0.73f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.38f, 0.76f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.22f, 0.54f);
            main.startColor = Color.white;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = flames.emission;
            emission.rateOverTime = new ParticleSystem.MinMaxCurve(23f, new AnimationCurve(
                new Keyframe(0f, 0.95f), new Keyframe(0.20f, 1f), new Keyframe(0.62f, 0.51f), new Keyframe(1f, 0f)));
            var shape = flames.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 17f;
            shape.radius = 0.11f;

            var life = new Gradient();
            life.SetKeys(new[]
            {
                new GradientColorKey(new Color(1f, 0.91f, 0.49f), 0f),
                new GradientColorKey(new Color(1f, 0.38f, 0.065f), 0.46f),
                new GradientColorKey(new Color(0.46f, 0.075f, 0.02f), 1f)
            }, new[]
            {
                new GradientAlphaKey(0.70f, 0f), new GradientAlphaKey(1f, 0.15f),
                new GradientAlphaKey(0.67f, 0.54f), new GradientAlphaKey(0f, 1f)
            });
            var color = flames.colorOverLifetime;
            color.enabled = true;
            color.color = new ParticleSystem.MinMaxGradient(life);

            var renderer = root.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Start(Vector3 point, Vector3 normal, int seed, int layer, float age)
    {
        Hide();
        root.layer = layer;
        root.transform.position = point + normal * 0.08f;
        flames.useAutoRandomSeed = false;
        flames.randomSeed = unchecked((uint)seed) | 1u;
        root.SetActive(true);
        if (age > 0f)
            flames.Simulate(age, withChildren: false, restart: true, fixedTimeStep: false);
        flames.Play(withChildren: false);
    }

    internal void Hide()
    {
        if (!root || !root.activeSelf)
            return;
        flames.Stop(withChildren: false, ParticleSystemStopBehavior.StopEmittingAndClear);
        root.SetActive(false);
    }

    private static Texture2D CreateFlameTexture()
    {
        const int size = 32;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            float height = (y + 0.5f) / size;
            float width = 0.85f * Mathf.Sin(Mathf.PI * height) * (1f - 0.46f * height);
            for (int x = 0; x < size; x++)
            {
                float lateral = 2f * (x + 0.5f) / size - 1f - 0.18f * height * height;
                float alpha = 1f - Mathf.SmoothStep(0.24f, 1f, Mathf.Clamp01(Mathf.Abs(lateral) / width));
                alpha *= 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.60f, 1f, height));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * alpha));
            }
        }

        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "Miller's Tide flame profile",
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    public void Dispose()
    {
        Hide();
        Object.Destroy(root);
        Object.Destroy(material);
        Object.Destroy(flameTexture);
    }
}
