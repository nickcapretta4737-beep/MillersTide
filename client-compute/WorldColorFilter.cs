using System;
using Assets.Scripts;
using UnityEngine;

namespace ComputeShaders;

// Match the game's CameraFilterPack_Lut_Simple sampling and color space.
// This component is attached to the world camera only, before separate UI.
internal sealed class WorldColorFilter : MonoBehaviour
{
    private Camera owner;
    private Material material;
    private Texture3D lut;
    private int pass, lastDraw = -10;
    internal string Failure { get; private set; }
    internal bool Visible => Failure == null && Time.frameCount - lastDraw <= 2;

    internal void Setup(Camera camera, byte[] data)
    {
        owner = camera;
        Shader shader = Shader.Find("CameraFilterPack/Lut_Simple");
        if (!shader || !shader.isSupported) throw new InvalidOperationException("Missing world color shader.");
        material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        pass = QualitySettings.activeColorSpace == ColorSpace.Linear ? 1 : 0;
        if (pass >= material.passCount) throw new InvalidOperationException("Missing color space pass.");
        lut = new Texture3D(16, 16, 16, TextureFormat.RGBA32, false)
        {
            name = "Compute Shaders world colors", wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave
        };
        lut.SetPixelData(data, 0);
        lut.Apply(false, true);
        material.SetTexture("_LutTex", lut);
    }

    private void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        try
        {
            if (Failure == null && material && lut && owner && !owner.targetTexture &&
                owner == CameraController.CurrentCamera && !owner.orthographic)
            {
                Graphics.Blit(source, destination, material, pass);
                lastDraw = Time.frameCount;
                return;
            }
        }
        catch (Exception error) { Failure = error.Message; }
        Graphics.Blit(source, destination);
    }

    private void OnDestroy()
    {
        if (material) Destroy(material);
        if (lut) Destroy(lut);
    }
}
