using System;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

internal sealed class TideJetpackBubbles : IDisposable
{
    private const float MaximumRange = 45f;
    private const float EmitInterval = 0.04f;
    private const float MaximumLifetime = 0.64f;
    private const float BuoyancyGravity = -0.12f;
    private const int MaximumParticles = 192;
    private const int MaximumBubblesPerSample = 20;

    private readonly Func<Human, Vector3, bool> isSubmerged;
    private readonly System.Random random = new();
    private GameObject emitter;
    private ParticleSystem bubbles;
    private Material material;
    private Texture2D texture;
    private float nextSample;
    private float lastBubble;

    internal TideJetpackBubbles(Func<Human, Vector3, bool> isSubmerged) =>
        this.isSubmerged = isSubmerged ?? throw new ArgumentNullException(nameof(isSubmerged));

    internal void Update(Camera camera, int layer)
    {
        if (!camera || layer < 0 || GameManager.IsBatchMode || GameManager.GameState != GameState.Running ||
            WorldManager.IsGamePaused || WorldManager.CurrentWorldId != TidePlugin.WorldId)
        {
            Hide();
            return;
        }

        float now = Time.time;
        if (now < nextSample)
            return;
        nextSample = now + EmitInterval;
        Vector3 observer = camera.transform.position;
        int budget = Mathf.Min(MaximumBubblesPerSample, MaximumParticles - (bubbles ? bubbles.particleCount : 0));
        int initialBudget = budget;
        foreach (Human player in Human.AllHumans)
        {
            if (budget <= 0)
                break;
            if (!player || player.IsDead || player.IsBeingDestroyed || player.ParentSlot != null ||
                (!player.IsLocalPlayer && player.OrganBrain?.IsOnline == false) ||
                (player.CenterPosition - observer).sqrMagnitude > MaximumRange * MaximumRange ||
                !player.TryGetJetpack(out Jetpack jetpack) || !jetpack)
                continue;

            int active = jetpack.CurrentEmission;
            if (active <= 0 || (active & (int)Jetpack.Emission.ClearAll) != 0)
                continue;

            // The owner's controller can immediately rule out walking or an empty pack. Remote packs use their replicated mask.
            if (player.HasAuthority && (player.MovementController?.ControlMode is not
                (MovementController.Mode.Jetpack or MovementController.Mode.JetpackGravity) || !jetpack.HasPropellent))
                continue;

            EmitActiveJets(player, jetpack, active, layer, ref budget);
        }

        if (budget < initialBudget)
            lastBubble = now;
        else if (emitter && emitter.activeSelf && now - lastBubble > MaximumLifetime)
            StopEmitter();
    }

    private void EmitActiveJets(Human player, Jetpack pack, int active, int layer, ref int budget)
    {
        Quaternion rotation = player.EntityRotation;
        Vector3 forward = rotation * Vector3.forward;
        Vector3 up = rotation * Vector3.up;
        Vector3 right = rotation * Vector3.right;
        Vector3 fallback = pack.transform.position - forward * 0.18f;

        TryEmit(player, pack.JetDown, fallback - up * 0.20f, -up, active, Jetpack.Emission.Down, layer, ref budget);
        TryEmit(player, pack.JetUp, fallback + up * 0.16f, up, active, Jetpack.Emission.Up, layer, ref budget);
        TryEmit(player, pack.JetBack, fallback - forward * 0.10f, -forward, active, Jetpack.Emission.Backward, layer, ref budget);
        TryEmit(player, pack.JetForward, fallback + forward * 0.08f, forward, active, Jetpack.Emission.Forward, layer, ref budget);
        TryEmit(player, pack.JetLeft, fallback - right * 0.22f, -right, active, Jetpack.Emission.Left, layer, ref budget);
        TryEmit(player, pack.JetRight, fallback + right * 0.22f, right, active, Jetpack.Emission.Right, layer, ref budget);
        TryEmit(player, pack.JetDownStabilize, fallback - up * 0.20f, -up, active, Jetpack.Emission.DownStabilize, layer, ref budget);
        TryEmit(player, pack.JetStabilize, fallback - up * 0.12f, -up, active, Jetpack.Emission.Stabilize, layer, ref budget);
    }

    private void TryEmit(Human player, GameBase nozzle, Vector3 fallback, Vector3 exhaust,
        int active, Jetpack.Emission jet, int layer, ref int budget)
    {
        if (budget <= 0 || (active & (int)jet) == 0)
            return;

        Vector3 origin = (nozzle ? nozzle.transform.position : fallback) + exhaust * 0.075f;
        if (!isSubmerged(player, origin))
            return;

        float lifetime = Range(0.40f, MaximumLifetime);
        Vector3 velocity = exhaust * Range(0.85f, 1.40f) + Vector3.up * Range(0.48f, 0.86f);
        velocity += new Vector3(Range(-0.16f, 0.16f), 0f, Range(-0.16f, 0.16f));
        Vector3 buoyancy = Physics.gravity * BuoyancyGravity;
        // Limit shallow bubbles to the portion of their rise still inside water.
        for (int attempt = 0; attempt < 3; attempt++, lifetime *= 0.5f)
        {
            Vector3 end = origin + velocity * lifetime + buoyancy * (0.5f * lifetime * lifetime);
            if (!isSubmerged(player, end))
                continue;

            EnsureEmitter(layer);
            bubbles.Emit(new ParticleSystem.EmitParams
            {
                position = origin,
                velocity = velocity,
                startSize = Range(0.04f, 0.10f),
                startLifetime = lifetime
            }, 1);
            budget--;
            return;
        }
    }

    private void EnsureEmitter(int layer)
    {
        if (!emitter)
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (!shader || !shader.isSupported)
                throw new InvalidOperationException("Miller's Tide bubbles need the stock transparent sprite shader.");

            texture = CreateBubbleTexture();
            material = new Material(shader)
            {
                name = "Miller's Tide bubbles",
                hideFlags = HideFlags.HideAndDontSave,
                mainTexture = texture,
                renderQueue = (int)RenderQueue.Transparent + 13
            };
            emitter = new GameObject("Miller's Tide jetpack bubbles") { hideFlags = HideFlags.HideAndDontSave };
            emitter.SetActive(false);
            bubbles = emitter.AddComponent<ParticleSystem>();
            var main = bubbles.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = BuoyancyGravity;
            main.maxParticles = MaximumParticles;
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, 2f * Mathf.PI);
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

            var emission = bubbles.emission;
            emission.enabled = false;
            var shape = bubbles.shape;
            shape.enabled = false;

            var fade = bubbles.colorOverLifetime;
            fade.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0.65f, 0.55f), new GradientAlphaKey(0f, 1f) });
            fade.color = new ParticleSystem.MinMaxGradient(gradient);

            var renderer = emitter.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        if (emitter.layer != layer)
            emitter.layer = layer;
        if (!emitter.activeSelf)
        {
            emitter.SetActive(true);
            bubbles.Play();
        }
    }

    private static Texture2D CreateBubbleTexture()
    {
        const int size = 32;
        var sprite = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "Miller's Tide bubble ring",
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                var point = new Vector2((x + 0.5f) * (2f / size) - 1f, (y + 0.5f) * (2f / size) - 1f);
                float radius = point.magnitude;
                float rim = Mathf.Clamp01(1f - Mathf.Abs(radius - 0.73f) / 0.23f);
                float shine = Mathf.Clamp01(1f - (point - new Vector2(-0.34f, 0.35f)).magnitude / 0.27f);
                float alpha = Mathf.Clamp01(rim * 0.63f + shine * 0.60f);
                pixels[y * size + x] = new Color32(219, 247, 255, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }
        sprite.SetPixels32(pixels);
        sprite.Apply(false, true);
        return sprite;
    }

    private float Range(float min, float max) => min + (max - min) * (float)random.NextDouble();

    internal void Hide()
    {
        if (emitter && emitter.activeSelf)
            StopEmitter();
        nextSample = 0f;
    }

    private void StopEmitter()
    {
        bubbles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        emitter.SetActive(false);
    }

    public void Dispose()
    {
        Hide();
        Object.Destroy(emitter);
        Object.Destroy(material);
        Object.Destroy(texture);
    }
}
