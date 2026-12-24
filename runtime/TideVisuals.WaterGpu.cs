using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace MillersTide;

// Water.hlsl operates only on appearance. TideOceanNearMesh still owns the
// displaced surface, the dry/room cuts and the surf heights used by swimmers.
internal sealed partial class TideVisuals
{
    private const int OceanEffect = 1, WaveEffect = 2, ReflectionEffect = 3, BloomEffect = 4;
    private const float HighlightSize = 44f;
    private readonly Vector4[] _waterParams = new Vector4[11];
    private readonly Vector4[] _wakes = new Vector4[4];
    private int _nextWake;
    private Material _highlightMaterial;
    private bool _shoreVisible, _highlightsFailed;

    internal void SampleWake(Vector3 point, float strength)
    {
        if (TideGpu.Level(BloomEffect) == 0 || !WaterVisible) return;
        // The wake emitter has already checked the swimmer, room and wet cell.
        _wakes[_nextWake] = new Vector4(point.x, point.z, Time.time, strength);
        _nextWake = (_nextWake + 1) % _wakes.Length;
    }

    private void UpdateWaterTextures(Vector3 sun, bool ocean)
    {
        int sea = ocean ? TideGpu.Level(OceanEffect) : 0;
        bool king = WaveVisible && _waveCrest > TideSchedule.CrestHeight;
        int wave = WaveVisible && !king ? TideGpu.Level(WaveEffect) : 0;
        int size = sea >= 3 ? 512 : sea == 2 ? 256 : 128;
        _waterParams[0] = new Vector4(Time.time, _swellStrength, _waterTransmission, TideMoon.Visibility(sun));
        _waterParams[1] = new Vector4(sun.x, sun.y, sun.z, 0f);

        Texture2D water = sea == 0 ? null : TideGpu.Texture(OceanEffect, 10, size, size,
            sea >= 3 ? 16 : 12, false, true, true, _waterParams);
        _water.ReplaceTexture(water, _waterTexture);

        Texture2D crest = wave == 0 ? null : TideGpu.Texture(WaveEffect, 11,
            wave >= 3 ? 1024 : wave == 2 ? 512 : 256, wave >= 3 ? 256 : wave == 2 ? 192 : 128,
            wave >= 3 ? 16 : 12, false, true, false, _waterParams);
        _wave.ReplaceTexture(king ? _kingWaveTexture : crest, _waveTexture);

        if (_waterFoam == null) return;
        Texture2D lace = sea == 0 || !_waterDetailVisible || !_shoreVisible ? null :
            TideGpu.Texture(OceanEffect, 13, size, size / 2, 12, false, true, true, _waterParams);
        _waterFoam.ReplaceTexture(lace, _foamTexture);
    }

    private void DrawWaterHighlights(Camera camera, int layer, float stars, Vector3 strikePoint, float flash)
    {
        if (!WaterVisible || !_waterDetailVisible || !_waterUsesTextureOffset || _highlightsFailed ||
            camera.orthographic) return;
        int reflection = TideGpu.Level(ReflectionEffect);
        int bloom = TideGpu.Level(BloomEffect);
        if (reflection == 0 && bloom == 0) return;
        try
        {
            Vector3 eye = camera.transform.position;
            float height = eye.y - _waterPosition.y;
            if (!TideOceanNearMesh.CanReflect(height)) return;
            Vector3 sun = _waterParams[1];
            float bio = bloom > 0 ? TideBioluminescence.Night(sun, height) : 0f;
            bool bloomNight = bio > .01f && TideSchedule.OceanFrame is { } frame && TideLunar.BloomNight(frame);
            bool activeWake = false;
            for (int i = 0; i < _wakes.Length; ++i)
            {
                Vector4 wake = _wakes[i];
                float age = Time.time - wake.z;
                bool active = bio > .01f && wake.w > 0f && age >= 0f && age < 1.65f;
                _waterParams[7 + i] = active ? new Vector4(wake.x - eye.x, wake.y - eye.z, age,
                    wake.w * (1f - TideOceanPattern.Smooth(.1f, 1.65f, age))) : default;
                activeWake |= active;
            }
            if (!bloomNight && !activeWake) bloom = 0;
            if (bloom == 0 && reflection == 0) return;

            float daylight = BlackHoleVisible ? _waterTransmission * (1f - TideMoon.Eclipse) *
                TideOceanPattern.Smooth(-.2f, .02f, sun.y) : 0f;
            Vector3 moon = TideMoon.Direction(sun);
            float moonlight = TideMoon.Fraction * _waterTransmission * _waterParams[0].w *
                TideOceanPattern.Smooth(-.04f, .05f, moon.y);
            Vector3 strike = strikePoint - eye;
            if (flash > 0f)
            {
                // Sample the luminous column above the ground contact.
                strike.y = Mathf.Max(strike.y, 24f);
                strike.Normalize();
            }
            else strike = default;
            _waterParams[1].w = daylight;
            _waterParams[2] = new Vector4(moon.x, moon.y, moon.z, moonlight);
            _waterParams[3] = new Vector4(strike.x, strike.y, strike.z, flash);
            _waterParams[4] = new Vector4(Mathf.Repeat(eye.x / TideOceanMask.PatternSize - _rippleTravel.x, 1f),
                Mathf.Repeat(eye.z / TideOceanMask.PatternSize - _rippleTravel.y, 1f), height, HighlightSize);
            _waterParams[5] = new Vector4(reflection > 0 ? 1f : 0f, bloom > 0 ? bio : 0f,
                stars * _waterTransmission, bloomNight ? 1f : 0f);
            _waterParams[6] = BlackHoleVisible ? _blackHole.Transform.up : Vector3.up;

            // Both effects live on one bounded patch. No texture readback into
            // physics, second mesh, duplicated shore probes or reflected rooms.
            int effect = reflection >= bloom ? ReflectionEffect : BloomEffect;
            int level = Mathf.Max(reflection, bloom);
            int resolution = level >= 3 ? 512 : level == 2 ? 256 : 160;
            Texture2D map = TideGpu.Texture(effect, 12, resolution, resolution,
                level >= 3 ? 20 : 14, false, false, false, _waterParams);
            if (!map) return;
            if (!_highlightMaterial)
            {
                Shader shader = FindShader("Particles/Standard Unlit");
                if (shader == null || shader.FindPropertyIndex("_ZWrite") < 0)
                {
                    _highlightsFailed = true;
                    return;
                }
                _highlightMaterial = Layer.CreateMaterial("Miller's Tide reflected light", shader, map,
                    (int)RenderQueue.Transparent - 11, .5f, true);
                _highlightMaterial.SetFloat("_ZWrite", 0f);
                _highlightMaterial.SetTextureScale(MainTextureId, Vector2.one * (TideOceanMask.PatternSize / HighlightSize));
            }
            if (_highlightMaterial.mainTexture != map) _highlightMaterial.mainTexture = map;
            // The near mesh's UV origin is shared with the far water mask.
            // Recover metres relative to the eye before applying the patch.
            _highlightMaterial.SetTextureOffset(MainTextureId, new Vector2(
                .5f + (_waterPosition.x - eye.x) / HighlightSize,
                .5f + (_waterPosition.z - eye.z) / HighlightSize));
            Graphics.DrawMesh(_waterDetail.Mesh, _waterDetail.Transform.localToWorldMatrix, _highlightMaterial,
                layer, camera, 0, null, ShadowCastingMode.Off, receiveShadows: false, probeAnchor: null,
                lightProbeUsage: LightProbeUsage.Off);
        }
        catch (Exception error)
        {
            _highlightsFailed = true;
            Debug.LogWarning("Miller's Tide disabled the extra water highlights. " + error.Message);
        }
    }
}
