using Assets.Scripts;
using UnityEngine;

namespace MillersTide;

internal sealed class TideUnderwaterView : MonoBehaviour
{
    private const float SurfaceFadeDepth = 0.45f;
    private const float AbsorptionDistance = 6.5f;
    private static readonly Color SunlitWater = new(0.11f, 0.34f, 0.36f, 1f);
    private static readonly Color DeepWater = new(0.024f, 0.11f, 0.165f, 1f);
    private static readonly Color DarkWater = new(0.012f, 0.040f, 0.072f, 1f);
    private static readonly Color WaveDay = new(0.014f, 0.052f, 0.065f, 1f);
    private static readonly Color WaveNight = new(0.006f, 0.018f, 0.027f, 1f);
    private static readonly int FogStart = Shader.PropertyToID("_Near");
    private static readonly int FogEnd = Shader.PropertyToID("_Far");
    private static readonly int FogOpacity = Shader.PropertyToID("_DepthLevel");
    private static readonly int FogColor = Shader.PropertyToID("_ColorRGB");

    private Material fog;
    private CameraFilterPack_Light_Water stock;
    private float lastSample = -1f;
    private float turbidity;
    private bool prepared;
    private bool requestedDepth;

    internal Camera ViewCamera { get; private set; }
    internal float Immersion { get; private set; }
    internal float WaterDepth { get; private set; }
    internal float ClearWater => Immersion * (1f - turbidity);

    internal static Color WaterColor(float daylight, float sunlight, float churn)
    {
        Color calm = Color.Lerp(DarkWater, Color.Lerp(DeepWater, SunlitWater, sunlight), daylight);
        return Color.Lerp(calm, Color.Lerp(WaveNight, WaveDay, daylight), churn);
    }

    internal void UpdateView(Camera camera, float depth, float sunElevation, float waveDepth = 0f)
    {
        ViewCamera = camera;
        WaterDepth = depth;
        // Ignore centimeter-scale ripples and ease even a fast jetpack exit.
        // Multiple renders at the same timestamp must not advance the blend.
        float now = Time.unscaledTime;
        float target = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.02f, SurfaceFadeDepth, depth));
        float elapsed = now - lastSample;
        float response = target < Immersion ? 0.055f : 0.035f;
        float blend = lastSample < 0f || elapsed < 0f ? 1f : 1f - Mathf.Exp(-elapsed / response);
        lastSample = now;
        Immersion = Mathf.Lerp(Immersion, target, blend);
        if (Mathf.Abs(Immersion - target) < 0.002f)
            Immersion = target;

        // A diver may stay submerged through the entire surge. Let the suspended
        // sediment wash in and clear independently of crossing the waterline.
        float churn = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.02f, 1.25f, waveDepth));
        turbidity = Immersion > 0f ? Mathf.Lerp(turbidity, churn, blend) : 0f;
        if (Mathf.Abs(turbidity - churn) < 0.002f)
            turbidity = churn;

        // The native fixed tick can re-enable this pass at the flat waterline.
        // Only take over the current camera's effect, never its gameplay state.
        if (!stock)
        {
            var controller = CameraController.Instance;
            var effect = controller ? controller.WaterVisionFX : null;
            if (effect && effect.gameObject == camera.gameObject)
                stock = effect;
        }
        if (stock && stock.enabled)
            stock.enabled = false;
        if (Immersion > 0f && !prepared)
        {
            prepared = true;
            fog = LoadEffect("CameraFilterPack/Atmosphere_Fog");
        }
        enabled = Immersion > 0f && fog;
        if (!enabled)
        {
            ReleaseDepth();
            return;
        }

        float sunlight = Mathf.Exp(-depth / AbsorptionDistance);
        float daylight = TideDayCycle.DaylightAt(sunElevation);
        Color color = WaterColor(daylight, sunlight, turbidity);
        float distance = Mathf.Lerp(7f, 17.5f, Mathf.Lerp(0.24f, 1f, daylight) * sunlight);
        float start = Mathf.Lerp(0.65f, 0.15f, turbidity);
        distance = Mathf.Lerp(distance, Mathf.Lerp(1.9f, 2.9f, daylight * sunlight), turbidity);
        float farClip = Mathf.Max(camera.farClipPlane, camera.nearClipPlane + 0.01f);
        // The stock fog pass reads linear depth normalized to the camera's far plane.
        fog.SetFloat(FogStart, Mathf.Max(camera.nearClipPlane, start) / farClip);
        fog.SetFloat(FogEnd, distance / farClip);
        fog.SetFloat(FogOpacity, Immersion);
        fog.SetColor(FogColor, color);

        if ((camera.depthTextureMode & DepthTextureMode.Depth) == 0)
        {
            requestedDepth = true;
            camera.depthTextureMode |= DepthTextureMode.Depth;
        }
    }

    private static Material LoadEffect(string name)
    {
        Shader shader = Shader.Find(name);
        if (shader && shader.isSupported)
            return new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        Debug.LogWarning($"Miller's Tide could not load {name} for the underwater view.");
        return null;
    }

    private void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        // Fog samples the original camera depth. Warping or blurring the color
        // image first pulls distant water across the edges of nearby structures.
        if (fog && Immersion > 0f)
            Graphics.Blit(source, destination, fog, 0);
        else
            Graphics.Blit(source, destination);
    }

    private void ReleaseDepth()
    {
        if (requestedDepth && ViewCamera)
            ViewCamera.depthTextureMode &= ~DepthTextureMode.Depth;
        requestedDepth = false;
    }

    internal void Stop()
    {
        enabled = false;
        ReleaseDepth();
        if (stock)
            stock.enabled = CameraController.IsUnderWater;
        stock = null;
        Immersion = 0f;
        WaterDepth = 0f;
        turbidity = 0f;
        lastSample = -1f;
    }

    private void OnDisable() => ReleaseDepth();

    private void OnDestroy()
    {
        Stop();
        if (fog)
            Destroy(fog);
    }
}
