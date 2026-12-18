using System;
using UnityEngine;

namespace MillersTide;

// A camera-local depth pass keeps the HUD, orbital cameras and global scene
// settings untouched. The underwater pass owns visibility below the surface.
internal sealed class TideOceanFog : MonoBehaviour
{
    private static readonly int Near = Shader.PropertyToID("_Near");
    private static readonly int Far = Shader.PropertyToID("_Far");
    private static readonly int Opacity = Shader.PropertyToID("_DepthLevel");
    private static readonly int ColorRgb = Shader.PropertyToID("_ColorRGB");
    private Material fog;
    private TideFogOpenings openings;
    private Camera view;
    private bool requestedDepth;
    private bool failed;
    private bool openingsFailed;

    internal static void UpdateView(ref TideOceanFog effect, Camera camera, bool surfaceAir,
        bool indoors, int layer, float sunElevation)
    {
        TideWeatherFront front = TideWeatherFront.Current;
        if (!front.FogActive || !camera || (effect && effect.view != camera))
            Release(ref effect);
        if (!front.FogActive || !camera) return;

        Vector3 eye = camera.transform.position;
        float density = surfaceAir && !camera.orthographic && TideDaylightLighting.WaterImmersion <= 0f
            ? front.FogDensity(eye.y - TideSchedule.SeaLevel) : 0f;
        if (!(density > 0.001f))
        {
            if (effect) effect.enabled = false;
            return;
        }

        if (!effect)
        {
            effect = camera.gameObject.AddComponent<TideOceanFog>();
            effect.view = camera;
        }
        // Keep the camera component to share the weather clock and release
        // its resources with the view. Only outdoor eyes get a full-screen pass.
        if (indoors) effect.enabled = false;
        if (indoors ? effect.openingsFailed : effect.failed) return;
        try
        {
            // Long billows drift over the water. Close tools and handrails stay
            // legible while the next stretch of coastline slips out of view.
            float drift = (float)(-front.Seconds + (front.Seed & 255));
            float billow = 0.5f + 0.3f * Mathf.Sin(eye.x * 0.037f - drift * 0.19f)
                + 0.2f * Mathf.Sin(eye.z * 0.072f + drift * 0.32f);
            float daylight = TideDayCycle.DaylightAt(sunElevation);
            Color tint = Color.Lerp(new Color(0.042f, 0.085f, 0.13f), new Color(0.66f, 0.76f, 0.79f), daylight);
            float distance = Mathf.Lerp(13f, 23f, billow);
            float start = Mathf.Max(2.2f, camera.nearClipPlane);
            float end = Mathf.Lerp(85f, distance, density);
            if (indoors)
            {
                (effect.openings ??= new TideFogOpenings()).Draw(camera, layer, tint, density, start, end);
                return;
            }
            if (!effect.fog)
            {
                Shader shader = Shader.Find("CameraFilterPack/Atmosphere_Fog");
                if (!shader || !shader.isSupported)
                    throw new InvalidOperationException("Missing atmosphere fog shader.");
                effect.fog = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            }
            float far = Mathf.Max(camera.farClipPlane, camera.nearClipPlane + 0.01f);
            effect.fog.SetFloat(Near, start / far);
            effect.fog.SetFloat(Far, end / far);
            effect.fog.SetFloat(Opacity, density);
            effect.fog.SetColor(ColorRgb, tint);
            effect.enabled = true;
            if ((camera.depthTextureMode & DepthTextureMode.Depth) == 0)
            {
                effect.requestedDepth = true;
                camera.depthTextureMode |= DepthTextureMode.Depth;
            }
        }
        catch (Exception error)
        {
            if (indoors) effect.openingsFailed = true;
            else effect.failed = true;
            effect.enabled = false;
            Debug.LogWarning($"Miller's Tide could not draw ocean fog. {error.Message}");
        }
    }

    private void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        try
        {
            if (fog) Graphics.Blit(source, destination, fog, 0);
            else Graphics.Blit(source, destination);
        }
        finally
        {
            // Release this frame's request before a dive can request depth on
            // the next frame. Preserve depth already requested by other effects.
            ReleaseDepth();
        }
    }

    private void ReleaseDepth()
    {
        if (requestedDepth && view) view.depthTextureMode &= ~DepthTextureMode.Depth;
        requestedDepth = false;
    }

    private void OnDisable() => ReleaseDepth();

    private void OnDestroy()
    {
        ReleaseDepth();
        openings?.Dispose();
        openings = null;
        if (fog) Destroy(fog);
    }

    internal static void Release(ref TideOceanFog effect)
    {
        if (effect)
        {
            effect.enabled = false;
            Destroy(effect);
        }
        effect = null;
    }
}
