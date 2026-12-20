using System;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

internal sealed partial class TideSkyClouds
{
    private const int BanksEffect = 5, AirEffect = 6, ShadowsEffect = 7, WaterEffect = 8;
    private Vector4[] skyInputs;
    private Mesh raySphere;
    private Material airPass, volumePass, rayPass;
    private Light cookieLight;
    private Texture2D activeCookie;
    private Camera cookieCamera;
    private float cookieSpan, previousCookieSpan;
    private bool cookieHook, skyFailed;

    partial void DrawComputeSky(Camera camera, int layer, Vector3 sun, Vector3 strikePoint, float flash,
        float immersion, float space, float flightFade, float night,
        ref bool atmosphere, ref bool banks, ref bool cookie)
    {
        if (skyFailed || !(sun.sqrMagnitude > 0.5f)) return;
        int volume = TideGpu.Level(BanksEffect), air = TideGpu.Level(AirEffect);
        int shadowsLevel = TideGpu.Level(ShadowsEffect), water = TideGpu.Level(WaterEffect);
        if ((volume | air | shadowsLevel | water) == 0) return;

        try
        {
            Vector3 eye = camera.transform.position;
            sun = sun.normalized;
            TideDayCycle cycle = TideDayCycle.Sample(sun);
            float deck = TideSchedule.SeaLevel + Mathf.Lerp(250f, 181f, stormCover) - 45f * galeBlend;
            float reach = Mathf.Min(MaximumReach, camera.farClipPlane * 0.88f);
            float twilight = cycle.Twilight * (1f - 0.7f * stormCover) * (1f - galeBlend);
            Color sunset = cycle.Horizon;
            skyInputs ??= new Vector4[10];
            skyInputs[0] = Pack(sun, Time.time);
            skyInputs[1] = Pack(eye, flightFade);
            skyInputs[2] = new Vector4(lowerTravel.x, lowerTravel.y, stormCover, galeBlend);
            skyInputs[3] = new Vector4(deck, reach, night * TideMoon.Fraction, 1f - space);
            skyInputs[4] = new Vector4(sunset.r, sunset.g, sunset.b, twilight);
            skyInputs[5] = Pack(strikePoint - eye, flash);
            skyInputs[8] = Pack(Vector3.zero, cycle.Daylight);
            skyInputs[9] = Vector4.zero;

            // The upper wisps and the original star field remain visible through breaks
            // in the banks. The whole sky is sampled independently of the camera angle.
            if (air > 0 && immersion < 0.99f)
                atmosphere = DrawRays(camera, layer, AirEffect, 21, air, 4f, camera.farClipPlane * 0.94f,
                    -49, 1f - immersion, ref airPass);
            if (flightFade <= 0f) return;
            if (volume > 0 && immersion < 0.99f && reach > 100f)
                banks = DrawRays(camera, layer, BanksEffect, 20, volume, 8f, reach, -18,
                    1f - immersion, ref volumePass);

            bool sunlight = sun.y > 0.04f;
            if (sunlight && water > 0 && immersion > 0.015f &&
                eye.y < TideSchedule.SeaLevelAt(eye.x) + TideSurfProfile.MaximumCrest)
            {
                // Reuse the rendered depth, including swell, cabin cutouts and wave turbidity.
                // Ordinary indoor floods should never acquire open-ocean sunbeams.
                var view = camera.GetComponent<TideUnderwaterView>();
                var rooms = RoomController.World;
                if (view && view.ViewCamera == camera && view.WaterDepth > 0f && rooms != null &&
                    TideUnderwaterSurface.ViewRoom(eye, rooms, out _) == null)
                {
                    float intensity = view.ClearWater * Smooth(0.06f, 0.42f, sun.y)
                        * (1f - stormCover * 0.65f - galeBlend * 0.34f) * (1f - Smooth(9f, 26f, view.WaterDepth));
                    if (intensity > 0.01f)
                    {
                        skyInputs[7] = Pack(Vector3.zero, view.WaterDepth);
                        skyInputs[9] = new Vector4(intensity, 0f, 0f, 0f);
                        DrawRays(camera, layer, WaterEffect, 24, water, 10f, 4.6f, 4, intensity, ref rayPass);
                        cookie = ApplyCookie(camera, WaterEffect, 23, water, 28f, 10f);
                    }
                }
            }
            if (!cookie && sunlight && shadowsLevel > 0 && eye.y < deck)
                cookie = ApplyCookie(camera, ShadowsEffect, 22, shadowsLevel, 800f, 6f);
        }
        catch (Exception error)
        {
            RestoreComputeLight();
            skyFailed = true;
            Debug.LogWarning("Optional sky rendering disabled for this session. " + error.Message);
        }
    }

    private static Vector4 Pack(Vector3 v, float w) => new(v.x, v.y, v.z, w);

    private bool DrawRays(Camera camera, int layer, int effect, int mode, int level, float hz,
        float radius, int queueOffset, float alpha, ref Material pass)
    {
        int width = level >= 3 ? 1024 : level == 2 ? 512 : 256;
        if (effect != BanksEffect) width >>= 1;
        var texture = TideGpu.Texture(effect, mode, width, width / 2, hz, false, true, false, skyInputs);
        if (!texture) return false;
        if (!raySphere) raySphere = MakeRaySphere();
        if (!pass)
            pass = MakeMaterial(lowerMaterial.shader, texture, (int)RenderQueue.Transparent + queueOffset);
        if (pass.mainTexture != texture) pass.mainTexture = texture;
        pass.color = new Color(1f, 1f, 1f, alpha);
        var world = Matrix4x4.TRS(camera.transform.position, Quaternion.identity, Vector3.one * radius);
        Graphics.DrawMesh(raySphere, world, pass, layer, camera, 0, null, ShadowCastingMode.Off,
            receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
        return true;
    }

    private static Mesh MakeRaySphere()
    {
        const int columns = 80, rows = 40, stride = columns + 1;
        var vertices = new Vector3[stride * (rows + 1)];
        var uvs = new Vector2[vertices.Length];
        var triangles = new int[columns * rows * 6];
        int k = 0;
        for (int y = 0; y <= rows; ++y)
        {
            float v = y / (float)rows;
            float elevation = Mathf.PI * (v - 0.5f);
            float radius = Mathf.Cos(elevation);
            for (int x = 0; x <= columns; ++x)
            {
                int i = y * stride + x;
                float u = x / (float)columns;
                float azimuth = x == columns ? 0f : 2f * Mathf.PI * u;
                vertices[i] = new Vector3(radius * Mathf.Cos(azimuth), Mathf.Sin(elevation), radius * Mathf.Sin(azimuth));
                uvs[i] = new Vector2(u, v);
                if (y == rows || x == columns) continue;
                triangles[k++] = i;
                triangles[k++] = i + 1;
                triangles[k++] = i + stride;
                triangles[k++] = i + stride;
                triangles[k++] = i + 1;
                triangles[k++] = i + stride + 1;
            }
        }
        var mesh = new Mesh
        {
            name = "Compute Shaders sky rays",
            hideFlags = HideFlags.HideAndDontSave,
            vertices = vertices,
            uv = uvs,
            triangles = triangles
        };
        mesh.UploadMeshData(markNoLongerReadable: true);
        return mesh;
    }

    private bool ApplyCookie(Camera camera, int effect, int mode, int level, float span, float hz)
    {
        Light light = OrbitalSimulation.WorldSun;
        if (!light || !light.isActiveAndEnabled || light.type != LightType.Directional ||
            !(light.intensity > 0f) || light.cookie) return false;

        var plane = light.transform;
        skyInputs[6] = Pack(plane.position, span);
        skyInputs[7] = Pack(plane.right, skyInputs[7].w);
        skyInputs[8] = Pack(plane.up, skyInputs[8].w);
        int side = level >= 3 ? 384 : level == 2 ? 192 : 128;
        var mask = TideGpu.Texture(effect, mode, side, side, hz, true, false, false, skyInputs);
        if (!mask) return false;
        if (!cookieHook)
        {
            Camera.onPostRender += EndComputeCamera;
            cookieHook = true;
        }
        cookieLight = light;
        cookieCamera = camera;
        activeCookie = mask;
        cookieSpan = span;
        previousCookieSpan = light.cookieSize;
        light.cookie = mask;
        light.cookieSize = span;
        return true;
    }

    private void EndComputeCamera(Camera camera)
    {
        if (camera == cookieCamera) RestoreComputeLight();
    }

    partial void RestoreComputeLight()
    {
        if (cookieLight && cookieLight.cookie == activeCookie)
        {
            cookieLight.cookie = null;
            if (cookieLight.cookieSize == cookieSpan) cookieLight.cookieSize = previousCookieSpan;
        }
        cookieLight = null;
        activeCookie = null;
        cookieCamera = null;
    }

    partial void DisposeComputeSky()
    {
        if (cookieHook) Camera.onPostRender -= EndComputeCamera;
        cookieHook = false;
        RestoreComputeLight();
        Object.Destroy(raySphere);
        Object.Destroy(volumePass);
        Object.Destroy(airPass);
        Object.Destroy(rayPass);
    }
}
