using System;
using Assets.Scripts;
using UnityEngine;
using UnityEngine.Rendering;
using Weather;
using Object = UnityEngine.Object;

namespace MillersTide;

internal sealed class TideRainVisuals : IDisposable
{
    // Optional fine droplets reuse this roof/water trace without making more raycasts.
    internal static event Action<Vector3, float> TestedColumn;

    private const float EmitterHeight = 16f;
    private const float EmitterHalfWidth = 17f;
    private const float EmitterHalfHeight = 2.5f;
    private const float WeatherCeiling = 500f;
    private const float DropsPerSecond = 300f;
    private const int DropsPerColumn = 3;
    private const int MaximumColumnsPerFrame = 6;
    private const int MaximumDrops = 500;
    private const float MinimumDropSpeed = 15f;
    private const float MaximumDropSpeed = 19f;
    private const float MinimumDropLifetime = 1.45f;
    private const float MaximumDropLifetime = 1.85f;
    private const float StreakClearance = 0.7f;
    private const float MinimumVisibleLifetime = 0.04f;
    // At most one pending impact per column, including a full frame of new drops.
    private const int MaximumImpacts = (int)(MaximumDropLifetime * DropsPerSecond / DropsPerColumn) + MaximumColumnsPerFrame + 1;
    private const float RippleLifetime = 0.46f;
    private readonly GameObject emitter;
    private readonly ParticleSystem rain;
    private readonly Material material;
    private readonly Texture2D texture;
    private readonly GameObject rippleEmitter;
    private readonly ParticleSystem ripples;
    private readonly Material rippleMaterial;
    private readonly Texture2D rippleTexture;
    private readonly (float X, float Z, float Delay)[] impacts = new (float, float, float)[MaximumImpacts];
    private int impactCount;
    private readonly System.Random random = new();
    private readonly TideRainShelter shelter = new();
    private int lastEmittedFrame = -1;
    private float pendingDrops;
    private bool snow;

    internal static bool IsRainingAt(float height) =>
        (TideWeatherFront.Current.Electrical || (WeatherManager.IsWeatherEventRunning &&
            WeatherManager.CurrentWeatherEvent?.IdHash == WeatherManager.RainWeatherEvent)) &&
        !WeatherManager.IsAboveStormHeight(height);

    internal TideRainVisuals()
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null || !shader.isSupported)
            throw new InvalidOperationException("Miller's Tide rain needs the stock transparent sprite shader.");

        texture = CreateDropTexture();
        material = new Material(shader)
        {
            name = "Miller's Tide rain streaks",
            hideFlags = HideFlags.HideAndDontSave,
            mainTexture = texture,
            renderQueue = (int)RenderQueue.Transparent - 3
        };
        emitter = new GameObject("Miller's Tide rainfall") { hideFlags = HideFlags.HideAndDontSave };
        emitter.SetActive(false);
        rain = CreateSystem(emitter, material, MaximumDrops, ParticleSystemRenderMode.Stretch);
        var drops = rain.main;
        drops.startSize = new ParticleSystem.MinMaxCurve(0.018f, 0.043f);
        drops.startColor = new ParticleSystem.MinMaxGradient(
            new Color(0.65f, 0.78f, 0.86f, 0.34f), new Color(0.86f, 0.92f, 0.96f, 0.61f));

        // Child systems follow Play/Clear/Stop together. World simulation keeps
        // each ring fixed to the water as the camera and emitter move.
        rippleTexture = CreateRippleTexture();
        rippleMaterial = new Material(shader)
        {
            name = "Miller's Tide rain ripples",
            hideFlags = HideFlags.HideAndDontSave,
            mainTexture = rippleTexture,
            renderQueue = (int)RenderQueue.Transparent - 6
        };
        rippleEmitter = new GameObject("Miller's Tide raindrop impacts") { hideFlags = HideFlags.HideAndDontSave };
        rippleEmitter.transform.SetParent(emitter.transform, false);
        ripples = CreateSystem(rippleEmitter, rippleMaterial, 96, ParticleSystemRenderMode.HorizontalBillboard);
        var rings = ripples.main;
        rings.startSize = new ParticleSystem.MinMaxCurve(0.32f, 0.50f);
        rings.startRotation = new ParticleSystem.MinMaxCurve(0f, 2f * Mathf.PI);
        var growth = ripples.sizeOverLifetime;
        growth.enabled = true;
        growth.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.14f, 1f, 1f));
        var fade = ripples.colorOverLifetime;
        fade.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.62f, 0.45f), new GradientAlphaKey(0f, 1f) });
        fade.color = new ParticleSystem.MinMaxGradient(gradient);
    }

    private static ParticleSystem CreateSystem(GameObject owner, Material sprite, int capacity, ParticleSystemRenderMode mode)
    {
        var system = owner.AddComponent<ParticleSystem>();
        var main = system.main;
        main.loop = true;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = capacity;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

        var emission = system.emission;
        emission.enabled = false;
        var shape = system.shape;
        shape.enabled = false;

        var renderer = owner.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = sprite;
        renderer.renderMode = mode;
        if (mode == ParticleSystemRenderMode.Stretch)
        {
            renderer.lengthScale = 14f;
            renderer.velocityScale = 0f;
            renderer.cameraVelocityScale = 0f;
        }
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return system;
    }

    internal void Update(Camera camera, int layer, TideVisuals water, float daylight)
    {
        Vector3 origin = camera.transform.position + Vector3.up * EmitterHeight;
        if (emitter.activeSelf && (origin - emitter.transform.position).sqrMagnitude > 36f * 36f)
            Hide();
        emitter.transform.position = origin;
        if (emitter.layer != layer)
            emitter.layer = rippleEmitter.layer = layer;
        if (!emitter.activeSelf)
        {
            emitter.SetActive(true);
            rain.Play();
        }
        if (lastEmittedFrame == Time.frameCount)
            return;

        lastEmittedFrame = Time.frameCount;
        bool frozen = TideClimate.IceActive;
        if (snow != frozen)
        {
            snow = frozen;
            // Reuse the existing emitter, particle budget and occlusion traces.
            // Short, soft flakes fall vertically so a single roof probe still suffices.
            var renderer = emitter.GetComponent<ParticleSystemRenderer>();
            renderer.lengthScale = frozen ? 1.45f : 14f;
            var main = rain.main;
            main.startSize = frozen ? new ParticleSystem.MinMaxCurve(0.065f, 0.14f) :
                new ParticleSystem.MinMaxCurve(0.018f, 0.043f);
            rain.Clear();
            pendingDrops = 0f;
            impactCount = 0;
        }
        if (shelter.Refresh(RoomController.World, origin, Time.unscaledTime))
        {
            rain.Clear();
            impactCount = 0;
        }

        float elapsed = Time.deltaTime;
        UpdateImpacts(water, daylight, elapsed);
        pendingDrops = Mathf.Min(MaximumColumnsPerFrame * DropsPerColumn, pendingDrops + elapsed * (snow ? 72f : DropsPerSecond));
        int columns = Mathf.FloorToInt(pendingDrops / DropsPerColumn);
        pendingDrops -= columns * DropsPerColumn;
        for (int i = 0; i < columns; i++)
            EmitColumn(origin, water);
    }

    private void EmitColumn(Vector3 origin, TideVisuals water)
    {
        float x = origin.x + Next(-EmitterHalfWidth, EmitterHalfWidth);
        float z = origin.z + Next(-EmitterHalfWidth, EmitterHalfWidth);
        float spawnTop = origin.y + EmitterHalfHeight;
        float spawnBottom = origin.y - EmitterHalfHeight;
        float cover = shelter.CeilingAt(new Vector3(x, spawnTop, z));
        if (GetVisibleLifetime(spawnTop, MinimumDropSpeed, MaximumDropLifetime, cover) <= 0f)
            return;

        // Every drop in a column falls along the same line, so one probe covers them all.
        // Trace their full possible fall from above the emitter to catch roofs over it as well.
        float skyHeight = Mathf.Max(WeatherCeiling, spawnTop + 4f);
        var sky = new Vector3(x, skyHeight, z);
        float distance = skyHeight - spawnBottom + MaximumDropLifetime * MaximumDropSpeed + StreakClearance;
        if (Physics.Raycast(sky, Vector3.down, out RaycastHit hit, distance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            cover = Mathf.Max(cover, hit.point.y);

        bool exposedWater = water.TryRainSurface(x, z, out float surface, out bool calm) && surface > cover;
        if (exposedWater)
            cover = surface;
        if (!snow) TestedColumn?.Invoke(new Vector3(x, origin.y, z), Mathf.Max(cover, origin.y - 40f));
        if (GetVisibleLifetime(spawnTop, MinimumDropSpeed, MaximumDropLifetime, cover) <= 0f)
            return;

        float firstImpact = float.PositiveInfinity;
        const float bandHeight = 2f * EmitterHalfHeight / DropsPerColumn;
        for (int i = 0; i < DropsPerColumn; i++)
        {
            float height = spawnBottom + (i + Next(0f, 1f)) * bandHeight;
            float speed = snow ? Next(3.2f, 4.2f) : Next(MinimumDropSpeed, MaximumDropSpeed);
            float naturalLifetime = snow ? 6.5f : Next(MinimumDropLifetime, MaximumDropLifetime);
            float lifetime = GetVisibleLifetime(height, speed, naturalLifetime, cover);
            if (lifetime <= 0f)
                continue;

            rain.Emit(new ParticleSystem.EmitParams
            {
                position = new Vector3(x, height, z),
                velocity = Vector3.down * speed,
                startLifetime = lifetime
            }, 1);

            // The streak stops short to keep its stretched tip dry. Time the
            // ripple to the actual crossing, skipping drops that expire aloft.
            if (!snow && exposedWater && calm)
            {
                float crossing = (height - surface) / speed;
                if (crossing <= naturalLifetime)
                    firstImpact = Mathf.Min(firstImpact, crossing);
            }
        }
        if (firstImpact <= MaximumDropLifetime && impactCount < impacts.Length)
            impacts[impactCount++] = (x, z, firstImpact);
    }

    private void UpdateImpacts(TideVisuals water, float daylight, float elapsed)
    {
        for (int i = impactCount - 1; i >= 0; i--)
        {
            if ((impacts[i].Delay -= elapsed) > 0f)
                continue;
            var impact = impacts[i];
            impacts[i] = impacts[--impactCount];
            // A crest or a change to the shoreline can overtake a falling drop.
            if (!water.TryRainSurface(impact.X, impact.Z, out float height, out bool calm) || !calm)
                continue;
            ripples.Emit(new ParticleSystem.EmitParams
            {
                position = new Vector3(impact.X, height + 0.012f, impact.Z),
                velocity = Vector3.zero,
                startLifetime = RippleLifetime,
                startColor = Color.Lerp(new Color(0.31f, 0.52f, 0.67f, 0.26f),
                    new Color(0.84f, 0.96f, 1f, 0.54f), daylight)
            }, 1);
        }
    }

    private float Next(float min, float max) => min + (max - min) * (float)random.NextDouble();

    internal static float GetVisibleLifetime(float spawnHeight, float speed, float normalLifetime, float cover)
    {
        float duration = Mathf.Min(normalLifetime, (spawnHeight - cover - StreakClearance) / speed);
        return duration >= MinimumVisibleLifetime ? duration : 0f;
    }

    internal void Hide()
    {
        if (emitter == null || !emitter.activeSelf)
            return;
        rain.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        emitter.SetActive(false);
        pendingDrops = 0f;
        impactCount = 0;
        lastEmittedFrame = -1;
        shelter.Reset();
    }

    private static Texture2D CreateRippleTexture()
    {
        const int size = 64;
        var ring = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            name = "Miller's Tide rain ring",
            hideFlags = HideFlags.HideAndDontSave,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 4,
            wrapMode = TextureWrapMode.Clamp
        };
        var pixels = new Color32[size * size];
        for (int i = 0; i < pixels.Length; i++)
        {
            float x = (i % size + 0.5f) * (2f / size) - 1f;
            float z = (i / size + 0.5f) * (2f / size) - 1f;
            float radius = Mathf.Sqrt(x * x + z * z);
            // Two brighter arcs on the leading rim and a softer trailing ring.
            float outer = Mathf.SmoothStep(1f, 0f, Mathf.Abs(radius - 0.80f) / 0.11f);
            float inner = Mathf.SmoothStep(1f, 0f, Mathf.Abs(radius - 0.45f) / 0.09f);
            float alpha = outer * (0.52f + 0.58f * x * x) + inner * 0.38f;
            pixels[i] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * alpha));
        }
        ring.SetPixels32(pixels);
        ring.Apply(true, true);
        return ring;
    }

    private static Texture2D CreateDropTexture()
    {
        const int width = 8;
        const int height = 32;
        var drop = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            name = "Miller's Tide rain streak",
            hideFlags = HideFlags.HideAndDontSave,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        var pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
        {
            float along = y / (height - 1f);
            float fade = Mathf.SmoothStep(0f, 1f, along * 1.8f) * Mathf.SmoothStep(1f, 0f, along * along);
            for (int x = 0; x < width; x++)
            {
                float across = 1f - Mathf.Abs(2f * x / (width - 1f) - 1f);
                float core = across * across;
                byte alpha = (byte)Mathf.RoundToInt(255f * Mathf.Max(0f, fade * core));
                pixels[y * width + x] = new Color32((byte)(216 + 39 * core), (byte)(238 + 17 * core), 255, alpha);
            }
        }
        drop.SetPixels32(pixels);
        drop.Apply(false, true);
        return drop;
    }

    public void Dispose()
    {
        Hide();
        Object.Destroy(emitter);
        Object.Destroy(material);
        Object.Destroy(texture);
        Object.Destroy(rippleMaterial);
        Object.Destroy(rippleTexture);
    }
}
