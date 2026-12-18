using System;
using Assets.Scripts;
using UnityEngine;

namespace MillersTide;

internal sealed class TideCameraMotion : IDisposable
{
    private Camera activeCamera;
    private Camera shiftedCamera;
    private Vector3 originalPosition;
    private Quaternion originalRotation;
    private float intensity;
    private TideStructureImpactFeedback.Shake impact;

    internal TideCameraMotion()
    {
        Camera.onPreCull += ShakeView;
        Camera.onPostRender += RestoreView;
    }

    internal void Update(Camera camera, float intensity, TideStructureImpactFeedback.Shake impact = default)
    {
        activeCamera = camera;
        this.intensity = intensity;
        this.impact = impact;
    }

    internal void Stop()
    {
        RestorePose();
        activeCamera = null;
        intensity = 0f;
        impact = default;
    }

    private void ShakeView(Camera camera)
    {
        Camera native = CameraController.CurrentCamera;
        if (camera != activeCamera || (native && native.isActiveAndEnabled && camera != native) ||
            (intensity <= 0f && impact.Amplitude <= 0f))
            return;

        // Offset only the rendered view. The game's aim and movement keep their normal camera position.
        RestorePose();
        Transform view = camera.transform;
        originalPosition = view.position;
        originalRotation = view.rotation;
        shiftedCamera = camera;

        float time = Time.unscaledTime * 24f;
        var noise = new Vector3(
            Mathf.PerlinNoise(time, 4.6f) - 0.5f,
            Mathf.PerlinNoise(9.3f, time) - 0.5f,
            Mathf.PerlinNoise(time, 16.8f) - 0.5f);
        Vector3 offset = originalRotation * (Vector3.ClampMagnitude(noise * 2f, 1f) *
            (0.20f * intensity + 0.27f * impact.Amplitude)) + Vector3.right * (0.22f * impact.Kick);
        if (impact.Amplitude > 0f)
            offset = Vector3.ClampMagnitude(offset, 0.45f);
        float shoreClearance = Mathf.Abs(originalPosition.y - TideSchedule.SeaLevel) * 0.9f;
        offset.y = Mathf.Clamp(offset.y, -shoreClearance, shoreClearance);
        Quaternion rotation = originalRotation;
        if (impact.Amplitude > 0f)
        {
            var tilt = new Vector3(
                5.5f * Mathf.Abs(impact.Kick) + 6.0f * noise.x * impact.Amplitude,
                6.8f * impact.Kick + 5.8f * noise.y * impact.Amplitude,
                4.6f * impact.Kick + 7.2f * noise.z * impact.Amplitude);
            rotation *= Quaternion.Euler(tilt);
        }
        view.SetPositionAndRotation(originalPosition + offset, rotation);
    }

    private void RestoreView(Camera camera)
    {
        if (camera == shiftedCamera)
            RestorePose();
    }

    private void RestorePose()
    {
        if (shiftedCamera)
            shiftedCamera.transform.SetPositionAndRotation(originalPosition, originalRotation);
        shiftedCamera = null;
    }

    public void Dispose()
    {
        Stop();
        Camera.onPreCull -= ShakeView;
        Camera.onPostRender -= RestoreView;
    }
}
