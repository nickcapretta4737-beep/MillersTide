using System;
using System.Collections.Generic;
using System.IO;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide
{
    internal sealed partial class TideVisuals : IDisposable
    {
        private const int WaveColumns = 257;
        private const int IndicesPerWaveQuad = 12;
        private const float WaterAnchorSize = 32f;
        private const float MaskedWaterAnchorSize = 256f;
        private const float RippleWindFraction = 0.28f;
        private const int SkyTextureWidth = 3072;
        private const int SkyTextureHeight = 2304;
        private const float SkyAspect = (float)SkyTextureWidth / SkyTextureHeight;
        private const string BlackHoleTexturePath = "GameData/Worlds/MillerTide/Textures/Gargantua.png";

        private static readonly int WaveRows = TideWaveLook.RenderRows;
        private static readonly int[] WaveIndices = CreateWaveIndices();
        private readonly Color[] _diskColors = { Color.white, Color.white, Color.white, Color.white };
        private static readonly int MainTextureId = Shader.PropertyToID("_MainTex");

        private Layer _water;
        private Layer _waterHorizon;
        private Layer _waterDetail;
        private TideOceanNearMesh.Starlight _starlight;
        private Mesh _starMesh;
        private Material _starMaterial;
        private bool _starlightUnavailable;
        private Layer _waterFoam;
        private Layer _surfBreakers;
        private Layer _planktonLayer;
        private TideBioluminescence _plankton;
        private Texture2D _planktonTexture;
        private bool _planktonUnavailable;
        private Layer _wave;
        private Layer _waveRoom;
        private Layer _blackHole;
        private TideRainVisuals _rain;
        private TideWindowWater _windowWater;
        private TideWaveMist _waveMist;
        private Texture2D _waterTexture;
        private Texture2D _stillWaterTexture;
        private Texture2D _foamTexture;
        private Texture2D _breakerFoamTexture;
        private Texture2D _waveTexture, _kingWaveTexture;
        private Texture2D _blackHoleTexture;
        private readonly TideOceanMask _oceanMask = new TideOceanMask();
        private readonly TideOceanRoomCells _oceanRooms = new TideOceanRoomCells();
        private readonly TideOceanCoast _oceanCoast = new TideOceanCoast();
        private readonly TideOceanDryGround _oceanDryGround = new();
        private Shader _horizonShader;
        private TideOceanHorizon _oceanHorizon;
        private TideOceanNearMesh _waterDetailMesh;
        private TideOceanPattern _waterPattern;
        private readonly Vector3[] _waveVertices = new Vector3[WaveColumns * WaveRows];
        private readonly Vector2[] _waveUv = new Vector2[WaveColumns * WaveRows];
        private Vector3[] _distantWaveVertices;
        private Vector3 _distantWaveEye;
        private Vector3 _distantWaveView;
        private float _distantWaveFarClip;
        private bool _waveDepthCompressed;
        private readonly TideRoomClip _roomClip = new TideRoomClip();
        private readonly List<Bounds> _localRooms = new();
        private Vector3[] _clipVertices;
        private Vector2[] _clipUv;
        private int[] _clipIndices;
        private int[] _waveBodyIndices;
        private int _waveBodyIndexCount;
        private int _clipFirstColumn = -1;
        private int _clipEndColumn = -1;
        private Bounds? _lastClippedRoom;
        private Bounds _waveBounds;
        private float _waveMinX, _waveMaxX, _waveMaxY;
        private Color32[] _waveFallbackColors;
        private float _waterExtent;
        private int _waterRoomRevision;
        private int _waterDryGroundRevision;
        private int _horizonRoomRevision = -1;
        private Vector2 _horizonRoomAnchor;
        private float _horizonRoomRadius;
        private float _waterAnimationTime = -1f;
        private float _waterTransmission = 1f;
        private Vector3 _waterPosition;
        private Vector2 _lastWaterUvOffset;
        private bool _waterUsesTextureOffset;
        private bool _waterUvDirty;
        private Vector2 _rippleTravel;
        private Vector2 _rippleVelocity;
        private Vector2Int _waterDetailAnchor;
        private bool _waterDetailVisible;
        private float _swellStrength = 0.74f;
        private float _waveExtent;
        private float _waveAnchor;
        private float _waveCrest;
        private bool _fallbackWaveClipped;
        private bool _loggedClipFailure;
        private bool _rainUnavailable;
        private bool _windowWaterUnavailable;
        private bool _waveMistUnavailable;
        private bool _initialized;
        private bool _disposed;

        internal bool ShowCalmWater { get; set; } = true;
        internal bool IsAvailable => _wave != null;
        internal bool WaterVisible { get; private set; }
        internal bool WaveVisible { get; private set; }
        internal bool BlackHoleVisible { get; private set; }

        internal void Hide()
        {
            WaterVisible = false;
            WaveVisible = false;
            BlackHoleVisible = false;
            _water?.SetVisible(false);
            _waterHorizon?.SetVisible(false);
            _wave?.SetVisible(false);
            _blackHole?.SetVisible(false);
            _rain?.Hide();
            _waveMist?.Hide();
            HidePlankton();
            TideDaylightLighting.SetWaveShadow(0f);
        }

        // Check before surveying room volumes. Shore foam has already cleared,
        // and callers keep the regular path while a structure is throwing spray.
        internal bool RecedingWaveHidden(Camera camera, Vector3 forward, float front, float seaLevel, float crestHeight)
        {
            if (camera.orthographic || camera.stereoEnabled) return false;
            Vector3 eye = camera.transform.position;
            float distance = front - Vector3.Dot(eye, forward);
            return TideMistCulling.ClearOfWake(distance, crestHeight) && TideMistCulling.OutsideWave(forward, distance,
                seaLevel - eye.y, crestHeight, camera.ViewportPointToRay(Vector3.zero).direction,
                camera.ViewportPointToRay(Vector3.right).direction, camera.ViewportPointToRay(Vector3.up).direction,
                camera.ViewportPointToRay(new Vector3(1f, 1f, 0f)).direction);
        }

        internal void Update(Camera camera, bool nearSurface, Vector3 solarDirection, bool waveActive, Vector3 normal,
            float front, float seaLevel, float crestHeight, Bounds? roomClip, Bounds? mistShelter = null, float waveTime = 0f,
            TideStructureImpactFeedback.SprayContact? structureContact = null, IReadOnlyList<Bounds> interiors = null,
            bool recedingHidden = false)
        {
            if (_disposed)
                return;

            if (camera == null || !camera.isActiveAndEnabled)
            {
                Hide();
                return;
            }

            if (!_initialized)
                Initialize();

            if (!IsAvailable)
                return;

            int worldLayer = WorldLayer(camera.cullingMask);
            if (worldLayer < 0)
            {
                Hide();
                return;
            }

            _water.SetLayer(worldLayer);
            _waterDetail?.SetLayer(worldLayer);
            _waterFoam?.SetLayer(worldLayer);
            _surfBreakers?.SetLayer(worldLayer);
            _wave.SetLayer(worldLayer);
            _waveRoom?.SetLayer(worldLayer);
            _blackHole?.SetLayer(worldLayer);

            Vector3 light = solarDirection.normalized;
            bool renderHorizon = !TideDestinationView.Distant && ShowCalmWater && _horizonShader != null &&
                TideOceanHorizon.IsInFlightRange(camera.transform.position.y, seaLevel, PlanetaryAtmosphereSimulation.SpaceHeight) &&
                !TideOrbitalPlanet.IsReplacingSurface(camera);
            WaterVisible = nearSurface && ShowCalmWater;
            bool renderWater = WaterVisible || renderHorizon;
            _water.SetVisible(renderWater);
            if (!renderHorizon)
                _waterHorizon?.SetVisible(false);
            float localSea = TideSchedule.SeaLevelAt(camera.transform.position.x);
            float night = WaterVisible && !camera.orthographic && _horizonShader != null && !_planktonUnavailable
                ? TideBioluminescence.Night(light, camera.transform.position.y - localSea) : 0f;
            if (renderWater)
                UpdateWater(camera, localSea, light, worldLayer, renderHorizon, night);
            UpdatePlankton(camera, worldLayer, localSea, night);

            bool hasLightDirection = light.sqrMagnitude > 0.5f;
            BlackHoleVisible = hasLightDirection && _blackHole != null;
            _blackHole?.SetVisible(BlackHoleVisible);
            if (BlackHoleVisible)
                UpdateBlackHole(camera, light, nearSurface);

            Vector3 forward = new Vector3(normal.x, 0f, normal.z).normalized;
            bool active = waveActive && forward.sqrMagnitude > 0.5f && crestHeight > 0f;
            Vector3 eye = camera.transform.position;
            // Keep the unprojected surface moving for device and portal cameras.
            // Only the local view needs depth compression, window tests and mist.
            bool waveReady = active && UpdateWave(camera, forward, front, seaLevel, crestHeight,
                roomClip, interiors, recedingHidden);
            _wave.SetVisible(waveReady);
            WaveVisible = waveReady && !recedingHidden;
            UpdateWaterTextures(light, renderWater && WaterVisible && !camera.orthographic);
            // A low sun can cast a shadow even with the crest behind the camera.
            TideDaylightLighting.SetWaveShadow(waveReady
                ? CrestShadow(eye, light, forward, front, seaLevel, crestHeight)
                : 0f);
            UpdateWaveMist(camera, worldLayer, forward, front, seaLevel, light.y, mistShelter, waveTime, structureContact, interiors);
        }

        internal static int WorldLayer(int cameraMask)
        {
            if ((cameraMask & 1) != 0)
                return 0;
            int terrain = LayerMask.NameToLayer("Terrain");
            return terrain >= 0 && (cameraMask & (1 << terrain)) != 0 ? terrain : -1;
        }

        private void Initialize()
        {
            _initialized = true;
            _horizonShader = FindShader("Sprites/Default");
            Shader transparent = _horizonShader ?? FindShader("Legacy Shaders/Particles/Alpha Blended");
            Shader opaque = FindShader("Unlit/Texture");
            Shader vertexTintedWater = FindShader("Particles/Standard Unlit");
            bool useWaterTint = vertexTintedWater != null && vertexTintedWater.FindPropertyIndex("_ZWrite") >= 0 &&
                vertexTintedWater.FindPropertyIndex("_SrcBlend") >= 0 && vertexTintedWater.FindPropertyIndex("_DstBlend") >= 0;
            // Prefer a tintable fallback to avoid a permanently daylit ocean.
            Shader waterShader = useWaterTint ? vertexTintedWater : transparent ?? opaque;
            if (waterShader == null || (opaque == null && transparent == null))
                return;

            _waterPattern = new TideOceanPattern(out Color32[] waterPixels);
            _waterTexture = CreateTexture("Miller's Tide offshore swells", TideOceanPattern.Resolution,
                TideOceanPattern.Resolution, waterPixels, TextureWrapMode.Repeat);
            _waterTexture.anisoLevel = 8;
            _stillWaterTexture = CreateTexture("Miller's Tide still water", 1, 1,
                new[] { TideOceanPattern.StillWaterColor }, TextureWrapMode.Clamp);
            _waveTexture = CreateWaveTexture();
            bool useOpaque = opaque != null;
            // The sprite fallback needs baked offsets instead of _MainTex_ST.
            _waterUsesTextureOffset = useWaterTint || transparent == null;
            _water = new Layer("Miller's Tide water", waterShader, _waterTexture,
                waterShader == opaque ? (int)RenderQueue.Geometry + 5 : TideWaveDepth.SeaQueue,
                stillTexture: _stillWaterTexture, blendWater: useWaterTint);
            if (!_waterUsesTextureOffset)
                _water.Mesh.MarkDynamic();
            // Keep exterior effects between the surface (2986) and window water
            // (2999), or foam and reflected stars can shine through a flooded pane.
            _wave = new Layer("Miller's Tide wave", opaque ?? transparent, _waveTexture,
                useOpaque ? TideWaveDepth.SolidWaveQueue : TideWaveDepth.FallbackWaveQueue, tintAlpha: 1f);
            _wave.Mesh.MarkDynamic();
            if (!useOpaque)
            {
                _waveFallbackColors = new Color32[_waveVertices.Length];
                for (int i = 0; i < _waveFallbackColors.Length; i++)
                    _waveFallbackColors[i] = new Color32(255, 255, 255, 255);
            }
            if (transparent == null)
                return;

            _blackHoleTexture = LoadBlackHoleTexture();
            _blackHole = new Layer("Miller's Tide black hole", transparent, _blackHoleTexture, TideWaveDepth.DiskQueue);

            _blackHole.Mesh.vertices = new[]
            {
                new Vector3(-SkyAspect, -1f, 0f), new Vector3(SkyAspect, -1f, 0f),
                new Vector3(-SkyAspect, 1f, 0f), new Vector3(SkyAspect, 1f, 0f)
            };
            _blackHole.Mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
            _blackHole.Mesh.colors = _diskColors;
            _blackHole.Mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
        }

        internal void DrawWindowWater(Camera camera, int layer, float sunElevation)
        {
            if (_windowWaterUnavailable)
                return;

            try
            {
                _windowWater ??= new TideWindowWater();
                _windowWater.Draw(camera, layer, this, sunElevation);
            }
            catch (Exception error)
            {
                _windowWaterUnavailable = true;
                _windowWater?.Dispose();
                _windowWater = null;
                Debug.LogWarning($"Miller's Tide could not draw water behind glass. {error}");
            }
        }

        internal void UpdateRain(Camera camera, int layer, bool inAir, float sunElevation)
        {
            if (_rainUnavailable || !inAir || !TideRainVisuals.IsRainingAt(camera.transform.position.y))
            {
                _rain?.Hide();
                return;
            }

            try
            {
                _rain ??= new TideRainVisuals();
                _rain.Update(camera, layer, this, TideDayCycle.DaylightAt(sunElevation));
            }
            catch (Exception error)
            {
                _rainUnavailable = true;
                _rain?.Dispose();
                _rain = null;
                Debug.LogWarning($"Miller's Tide rainfall could not be drawn. {error.Message}");
            }
        }

        private static Shader FindShader(string name)
        {
            Shader shader = Shader.Find(name);
            return shader != null && shader.isSupported ? shader : null;
        }

        private void UpdateWaveMist(Camera camera, int layer, Vector3 forward, float front, float seaLevel,
            float sunElevation, Bounds? shelter, float waveTime,
            TideStructureImpactFeedback.SprayContact? structureContact, IReadOnlyList<Bounds> interiors)
        {
            if (!WaveVisible || _waveMistUnavailable)
            {
                _waveMist?.Hide();
                return;
            }

            try
            {
                if (_waveMist == null)
                {
                    Shader shader = FindShader("Sprites/Default");
                    if (shader == null)
                    {
                        _waveMistUnavailable = true;
                        return;
                    }
                    int queue = (int)RenderQueue.Transparent - (_waveFallbackColors == null ? 11 : 4);
                    _waveMist = new TideWaveMist(shader, queue);
                }

                float farClip = camera.farClipPlane;
                float start = _waveDepthCompressed ? Mathf.Max(camera.nearClipPlane, farClip * TideWaveDepth.CompressionStart) : 0f;
                float end = _waveDepthCompressed ? farClip * TideWaveDepth.CompressionLimit : 0f;
                Vector3 across = Vector3.Cross(Vector3.up, forward);
                float crosswind = TideWind.TryGetDownwind(out Vector3 wind) ? Vector3.Dot(wind, across) : 0f;
                _waveMist.Update(camera, layer, forward, front, seaLevel, _waveAnchor, waveTime,
                    _waveVertices, WaveColumns,
                    TideDayCycle.DaylightAt(sunElevation), crosswind, shelter, start, end, _oceanCoast, structureContact, interiors, _waveCrest > TideSchedule.CrestHeight);
            }
            catch (Exception error)
            {
                _waveMistUnavailable = true;
                _waveMist?.Dispose();
                _waveMist = null;
                Debug.LogWarning($"Miller's Tide crest mist could not be drawn. {error.Message}");
            }
        }

        private static float WaveAnchor(Vector3 observer, Vector3 across) =>
            RoundTo(Vector3.Dot(observer, across), 2f * TideWaveLook.HalfWidth / (WaveColumns - 1));

        private static float CrestShadow(Vector3 eye, Vector3 light, Vector3 forward, float front, float seaLevel, float crestHeight)
        {
            float forwardLight = Vector3.Dot(light, forward);
            if (!(light.y > 0f) || Mathf.Abs(forwardLight) < 0.02f)
                return 0f;

            float rayDistance = (front - Vector3.Dot(eye, forward)) / forwardLight;
            if (!(rayDistance > 0f))
                return 0f;

            Vector3 across = Vector3.Cross(Vector3.up, forward);
            Vector3 rayAtCrest = eye + light * rayDistance;
            float lateral = Vector3.Dot(rayAtCrest, across);
            float anchor = WaveAnchor(eye, across);
            var side = new TideWaveLook.Shoulder((lateral - anchor) / TideWaveLook.HalfWidth);
            if (side.Scale < 1f)
            {
                // Intersect the light ray with the retreating crest. The
                // shoulder only bends back, so the unbent plane and outer
                // tip bound the crossing for an approaching wave.
                float lo = rayDistance;
                float hi = rayDistance + new TideWaveLook.Shoulder(1f).Forward(0f) / forwardLight;
                for (int i = 0; i < 8; i++)
                {
                    float sample = (lo + hi) * 0.5f;
                    float x = Vector3.Dot(eye + light * sample, across);
                    float offset = new TideWaveLook.Shoulder((x - anchor) / TideWaveLook.HalfWidth).Forward(0f);
                    if ((sample - rayDistance) * forwardLight > offset) lo = sample;
                    else hi = sample;
                }
                rayDistance = (lo + hi) * 0.5f;
                rayAtCrest = eye + light * rayDistance;
                lateral = Vector3.Dot(rayAtCrest, across);
                side = new TideWaveLook.Shoulder((lateral - anchor) / TideWaveLook.HalfWidth);
            }
            TideWaveLook.GetColumn(lateral).GetPoint(TideWaveLook.HighestRow, out float height, out _);
            float top = seaLevel + side.Elevation(crestHeight * height);
            float softness = Mathf.Clamp(0.038f * rayDistance, 5f, 46f);
            float behindCrest = 1f - SmoothRange(top - softness, top + softness, rayAtCrest.y);
            return behindCrest * side.Scale * SmoothRange(0f, 12f, rayDistance) * SmoothRange(seaLevel - 2f, seaLevel + 2f, rayAtCrest.y);
        }

        private void UpdateBlackHole(Camera camera, Vector3 direction, bool nearSurface)
        {
            bool close = !nearSurface && TideDestinationView.Kind == "Gargantua";
            if (close) direction = TideDestinationView.Flying ? TideDestinationView.Passage.Axis :
                TideDestinationSky.Bearing(TideDestinationView.ActiveId, camera.transform.position);
            float distance = Mathf.Lerp(camera.nearClipPlane, camera.farClipPlane, TideWaveDepth.DiskDistance);
            // WorldSunVector is already in the scene frame. Rotate only the
            // orbital normal into it so the disk follows the same sky motion.
            var system = OrbitalSimulation.System;
            var orbit = system?.PlayerBody?.Orbit;
            Vector3 pole = orbit == null ? Vector3.up :
                system.GetSceneRotation() * TideCelestialView.OrbitPole(orbit.Inclination, (float)orbit.LongitudeOfAscendingNode);
            TideCelestialView.DiskAxes(direction, pole, out var right, out var up);
            _blackHole.Transform.SetPositionAndRotation(camera.transform.position + direction * distance,
                Quaternion.LookRotation(direction, up));
            float diskAngle = close ? 22f * (TideDestinationView.Flying ? TideDestinationView.Passage.Rim : 1f) : 12f;
            if (!close && TideDestinationView.Flying) diskAngle *= TideDestinationView.Passage.BackgroundDisk;
            _blackHole.Transform.localScale = Vector3.one * (distance * Mathf.Tan(diskAngle * Mathf.Deg2Rad));

            // Sunset always warms the edge closest to the horizon, even when
            // the side of the disk is lower than the bottom of the texture.
            TideDayCycle cycle = TideDayCycle.Sample(direction);
            float warmth = nearSurface ? cycle.Twilight : 0f;
            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            bool changed = false;
            for (int i = 0; i < _diskColors.Length; ++i)
            {
                float weight = TideCelestialView.CornerWarmth(i, SkyAspect, right.y, up.y);
                Color tint = Color.Lerp(Color.white, cycle.Horizon, weight * warmth);
                float disk = TideClimate.Current.Solar;
                if (disk < 1f)
                {
                    tint.r *= 0.25f + 0.75f * disk;
                    tint.g *= disk;
                    tint.b *= disk;
                }
                if (linear) tint = tint.linear;
                if (_diskColors[i] == tint) continue;
                _diskColors[i] = tint;
                changed = true;
            }
            if (changed) _blackHole.Mesh.colors = _diskColors;
        }

        private void HidePlankton()
        {
            _planktonLayer?.SetVisible(false);
            _plankton?.Clear();
        }

        private void UpdatePlankton(Camera camera, int layer, float seaLevel, float night)
        {
            if (!(night > 0f) || !_waterDetailVisible || WorldManager.IsGamePaused || GameManager.GameState != GameState.Running)
            {
                HidePlankton();
                return;
            }
            try
            {
                if (_plankton == null)
                {
                    _plankton = new TideBioluminescence();
                    _planktonTexture = CreateTexture("Miller's Tide plankton bloom", TideBioluminescence.Resolution,
                        TideBioluminescence.Resolution, TideBioluminescence.CreatePixels(), TextureWrapMode.Clamp);
                    _planktonLayer = new Layer("Miller's Tide plankton", _horizonShader, _planktonTexture,
                        (int)RenderQueue.Transparent - 7, localOnly: true);
                    _planktonLayer.Mesh.MarkDynamic();
                }
                _planktonLayer.SetLayer(layer);
                if (_plankton.Draw(_planktonLayer.Mesh, camera.transform, _waterDetailMesh, seaLevel, night, Time.time))
                    _planktonLayer.DrawLocal(camera);
            }
            catch (Exception error)
            {
                HidePlankton();
                _planktonUnavailable = true;
                Debug.LogWarning($"Miller's Tide plankton could not be drawn. {error.Message}");
            }
        }

        private void UpdateWater(Camera camera, float seaLevel, Vector3 light, int worldLayer, bool renderHorizon, float night)
        {
            Vector3 observer = camera.transform.position;
            bool detail = Mathf.Abs(observer.y - seaLevel) < TideOceanNearMesh.MaximumViewerElevation;
            var detailAnchor = new Vector2Int(
                Mathf.RoundToInt(observer.x / TideOceanNearMesh.AnchorStep) * TideOceanNearMesh.AnchorStep,
                Mathf.RoundToInt(observer.z / TideOceanNearMesh.AnchorStep) * TideOceanNearMesh.AnchorStep);
            bool detailChanged = detail != _waterDetailVisible || (detail && !detailAnchor.Equals(_waterDetailAnchor));
            int roomRevision = _oceanRooms.Refresh(RoomController.World, seaLevel, Time.unscaledTime,
                detail ? TideSurfProfile.MaximumCrest : 0f);
            // Move the surface continuously, but refresh terrain probes in half-meter steps.
            float probeLevel = Mathf.Round(seaLevel * 2f) * 0.5f;
            int dryGroundRevision = _oceanDryGround.Refresh(detailAnchor, probeLevel, Time.unscaledTime, renderHorizon);
            bool masked = _oceanRooms.Cells.Count > 0;
            bool useWideAnchor = masked || !detail;
            float anchorSize = useWideAnchor ? MaskedWaterAnchorSize : WaterAnchorSize;
            float x = RoundTo(observer.x, anchorSize);
            float z = RoundTo(observer.z, anchorSize);
            float extent = OceanExtent(camera);
            float roomRadius = renderHorizon ? HorizonRoomRadius(x, z, roomRevision) : 0f;
            float waterHeight = observer.y - seaLevel;
            if (renderHorizon)
                extent = Mathf.Min(extent, Mathf.Max(TideOceanHorizon.SurfaceExtent, roomRadius + 380f));
            if (useWideAnchor)
                extent += (MaskedWaterAnchorSize - WaterAnchorSize) * 0.5f;
            var detailOffset = new Vector2(detailAnchor.x - x, detailAnchor.y - z);
            if (extent != _waterExtent || roomRevision != _waterRoomRevision || dryGroundRevision != _waterDryGroundRevision || detailChanged ||
                x != _waterPosition.x || z != _waterPosition.z)
            {
                TideOceanMask.Cutout? window = detail
                    ? new TideOceanMask.Cutout(detailOffset.x, detailOffset.y, TideOceanNearMesh.HalfWidth) : null;
                _oceanMask.Build(_water.Mesh, extent, x, z, _oceanDryGround.CombineWithRooms(_oceanRooms.Cells), window, TideSchedule.SeaLevel);
                _waterExtent = extent;
                _waterRoomRevision = roomRevision;
                _waterDryGroundRevision = dryGroundRevision;
                _waterUvDirty = !_waterUsesTextureOffset;
            }

            var position = new Vector3(x, seaLevel, z);
            if (!_waterPosition.Equals(position))
            {
                _waterPosition = position;
                _water.Transform.position = position;
            }

            float now = Time.time;
            AdvanceWater(now);
            var offset = new Vector2(Mathf.Repeat(x / TideOceanMask.PatternSize - _rippleTravel.x, 1f),
                Mathf.Repeat(z / TideOceanMask.PatternSize - _rippleTravel.y, 1f));
            if (_waterUvDirty || !_lastWaterUvOffset.Equals(offset))
            {
                if (_waterUsesTextureOffset)
                    _water.SetTextureOffset(offset);
                else
                    _oceanMask.ApplyUvs(_water.Mesh, offset);
                _lastWaterUvOffset = offset;
                _waterUvDirty = false;
            }

            float mipBias = renderHorizon ? 3.5f * TideOceanPattern.Smooth(TideOceanHorizon.StartHeight, 270f, waterHeight) : 0f;
            if (_waterTexture.mipMapBias != mipBias)
                _waterTexture.mipMapBias = mipBias;
            var reflection = new TideOceanReflection(light, _waterTransmission);
            _water.SetWaterTint(reflection.SurfaceTint());
            if (renderHorizon)
                UpdateWaterHorizon(camera, seaLevel, reflection, worldLayer, roomRadius);

            _waterDetailVisible = detail;
            _waterDetailAnchor = detailAnchor;
            if (!detail)
            {
                _waterDetail?.SetVisible(false);
                return;
            }

            if (_waterDetail == null)
            {
                _waterDetail = _water.CreateChild("Miller's Tide near ocean surface");
                _waterDetail.Mesh.MarkDynamic();
                _waterDetailMesh = new TideOceanNearMesh();
                Shader foamShader = FindShader("Sprites/Default");
                if (foamShader != null)
                {
                    const int foamWidth = 128;
                    const int foamHeight = 64;
                    _foamTexture = CreateTexture("Miller's Tide shore break", foamWidth, foamHeight,
                        TideSurfProfile.CreateFoamPixels(foamWidth, foamHeight), TextureWrapMode.Repeat);
                    _foamTexture.anisoLevel = 8;
                    _waterFoam = new Layer("Miller's Tide surf foam", foamShader, _foamTexture,
                        (int)RenderQueue.Transparent - 9, localOnly: true);
                    _waterFoam.Transform.SetParent(_waterDetail.Transform, false);
                    _waterFoam.SetLayer(_waterDetail.Transform.gameObject.layer);
                    _waterFoam.Mesh.MarkDynamic();
                    _breakerFoamTexture = CreateTexture("Miller's Tide foam lace", TideOceanBreakers.FoamResolution,
                        TideOceanBreakers.FoamResolution, TideOceanBreakers.CreateFoamPixels(), TextureWrapMode.Repeat);
                    _surfBreakers = new Layer("Miller's Tide surf breakers", foamShader, _breakerFoamTexture,
                        (int)RenderQueue.Transparent - 8, localOnly: true);
                    _surfBreakers.Transform.SetParent(_waterDetail.Transform, false);
                    _surfBreakers.SetLayer(_waterDetail.Transform.gameObject.layer);
                    _surfBreakers.Mesh.MarkDynamic();
                }
            }
            _waterDetail.Transform.localPosition = new Vector3(detailOffset.x, 0f, detailOffset.y);
            Mesh foamMesh = _waterFoam?.Mesh;
            bool rebuilt = _waterDetailMesh.BuildIfNeeded(_waterDetail.Mesh, foamMesh, detailAnchor, roomRevision,
                _oceanRooms.Cells, _oceanRooms.CellsAbove, _oceanDryGround, _oceanRooms.CellsBelow);
            _oceanCoast.Prepare(detailAnchor, probeLevel, Time.unscaledTime);
            var translation = detailOffset / TideOceanMask.PatternSize;
            _waterDetailMesh.ApplyUvs(_waterDetail.Mesh, _waterUsesTextureOffset ? translation : translation + offset, rebuilt);
            var phase = new Vector2(Mathf.Repeat(detailAnchor.x / TideOceanMask.PatternSize - _rippleTravel.x, 1f),
                Mathf.Repeat(detailAnchor.y / TideOceanMask.PatternSize - _rippleTravel.y, 1f));
            bool showFoam = _waterDetailMesh.Animate(_waterDetail.Mesh, foamMesh, _waterPattern, _oceanCoast,
                observer - new Vector3(detailAnchor.x, seaLevel, detailAnchor.y), phase, _swellStrength, reflection, now,
                detailChanged || rebuilt, _surfBreakers?.Mesh, night);
            _shoreVisible = showFoam;
            if (showFoam) _waterFoam?.DrawLocal(camera);
            if (_waterDetailMesh.BreakersVisible) _surfBreakers?.DrawLocal(camera);
            _waterDetail.SetVisible(true);
        }

        internal void DrawReflectedStars(Camera camera, int layer, TideSkyClouds clouds, Vector3 strikePoint = default, float flash = 0f)
        {
            DrawWaterHighlights(camera, layer, clouds.SurfaceStarlight, strikePoint, flash);
            TideNightSky sky = clouds.ReflectedSky;
            if (!WaterVisible || !_waterDetailVisible || _starlightUnavailable || sky == null || _horizonShader == null)
                return;

            try
            {
                Transform water = _waterDetail.Transform;
                Vector3 eye = water.InverseTransformPoint(camera.transform.position);
                if (!TideOceanNearMesh.CanReflect(eye.y))
                    return;

                if (_starlight == null)
                {
                    const string name = "Miller's Tide reflected starlight";
                    _starlight = new TideOceanNearMesh.Starlight();
                    _starMesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
                    _starMesh.MarkDynamic();
                    _starMaterial = TideSkyClouds.MakeMaterial(_horizonShader, sky.Panorama, (int)RenderQueue.Transparent - 10);
                    _starMaterial.name = name;
                }

                if (!_starlight.Build(_starMesh, _waterDetailMesh, eye, sky.Yaw))
                    return;
                _starMesh.bounds = _waterDetail.Mesh.bounds;
                float intensity = QualitySettings.activeColorSpace == ColorSpace.Linear ? 0.20f : 0.38f;
                _starMaterial.color = new Color(1f, 1f, 1f, intensity * clouds.SurfaceStarlight);
                Graphics.DrawMesh(_starMesh, water.localToWorldMatrix, _starMaterial, layer, camera, 0, null,
                    ShadowCastingMode.Off, receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
            }
            catch (Exception error)
            {
                _starlightUnavailable = true;
                Debug.LogWarning($"Miller's Tide could not reflect the night sky. {error.Message}");
            }
        }

        private float HorizonRoomRadius(float x, float z, int revision)
        {
            var anchor = new Vector2(x, z);
            if (revision == _horizonRoomRevision && anchor.Equals(_horizonRoomAnchor))
                return _horizonRoomRadius;

            float maximum = 0f;
            foreach (Vector2Int cell in _oceanRooms.Cells)
            {
                float dx = cell.x - x;
                float dz = cell.y - z;
                maximum = Mathf.Max(maximum, dx * dx + dz * dz);
            }
            _horizonRoomAnchor = anchor;
            _horizonRoomRevision = revision;
            // Allow for camera movement across its snapped water-mesh anchor and the full outer cell.
            _horizonRoomRadius = _oceanRooms.Cells.Count == 0 ? 0f : Mathf.Sqrt(maximum) + 184f;
            return _horizonRoomRadius;
        }

        private void UpdateWaterHorizon(Camera camera, float seaLevel, in TideOceanReflection reflection, int worldLayer, float roomRadius)
        {
            if (_waterHorizon == null)
            {
                _waterHorizon = new Layer("Miller's Tide ocean horizon", _horizonShader, Texture2D.whiteTexture,
                    (int)RenderQueue.Transparent - 48);
                _waterHorizon.Mesh.MarkDynamic();
                _oceanHorizon = new TideOceanHorizon();
            }

            Vector3 observer = camera.transform.position;
            _waterHorizon.Transform.position = new Vector3(observer.x, seaLevel, observer.z);
            _waterHorizon.SetLayer(worldLayer);
            _waterHorizon.SetVisible(_oceanHorizon.Update(_waterHorizon.Mesh, camera, seaLevel, reflection, roomRadius));
        }

        private void AdvanceWater(float now)
        {
            if (now == _waterAnimationTime)
                return;

            // Integrate the wind so changing direction does not move the surface phase abruptly.
            float elapsed = _waterAnimationTime < 0f ? 0f : Mathf.Clamp(now - _waterAnimationTime, 0f, 0.25f);
            bool coastalAir = TideWind.TryGetCoastalAir(out Vector3 wind, out float speed);
            Vector3 velocity = coastalAir ? wind * (speed * RippleWindFraction) : new Vector3(-0.66f, 0f, -0.23f);
            _rippleVelocity = new Vector2(velocity.x, velocity.z);
            float step = elapsed / TideOceanMask.PatternSize;
            _rippleTravel = new Vector2(Mathf.Repeat(_rippleTravel.x + velocity.x * step, 1f),
                Mathf.Repeat(_rippleTravel.y + velocity.z * step, 1f));
            float target = coastalAir ? Mathf.Lerp(0.72f, 1f, Mathf.InverseLerp(6f, 14f, speed)) : 0.79f;
            _swellStrength = Mathf.MoveTowards(_swellStrength, target, 0.32f * elapsed);
            bool gale = TideDawnStorm.IsActive;
            float transmission = gale ? 0f : TideRainVisuals.IsRainingAt(TideSchedule.SeaLevel) ? 0.30f : 1f;
            _waterTransmission = _waterAnimationTime < 0f ? transmission :
                Mathf.MoveTowards(_waterTransmission, transmission, elapsed * (gale ? 0.18f : 0.055f));
            _waterAnimationTime = now;
        }

        internal void SampleSurfAmbience(Vector3 observer, out Vector3 source, out float gain)
        {
            const float reach = 34f;
            source = observer;
            gain = 0f;
            if (Mathf.Abs(observer.y - TideSchedule.SeaLevel) >= 26f ||
                !_oceanCoast.TryGetNearestShore(observer, reach, out source))
                return;

            float elevation = Mathf.Abs(observer.y - source.y);
            float distance = Vector2.Distance(new Vector2(observer.x, observer.z), new Vector2(source.x, source.z));
            gain = (1f - SmoothRange(4f, reach, distance)) * (1f - SmoothRange(5f, 26f, elevation)) *
                Mathf.Lerp(0.76f, 1f, _swellStrength);
        }

        internal float SurfaceHeightAt(Vector3 point) =>
            WaterVisible && _waterDetailVisible ? _waterDetailMesh?.SurfaceHeightAt(point) ?? 0f : 0f;

        internal bool TryRainSurface(float worldX, float worldZ, out float height, out bool calm)
        {
            height = _waterPosition.y;
            calm = false;
            if (!WaterVisible || !_waterDetailVisible || _waterDetailMesh == null)
                return false;

            height += _waterDetailMesh.SampleSurface(worldX, worldZ, out float depth, out calm);
            return depth > 0f;
        }

        // Include a whole pane plus the sample just beyond the glass. The
        // crest travels along world X in either direction. Only the portion
        // currently over the building needs per-vertex immersion tests.
        internal bool WaveAtPane(float x, float bottom) =>
            WaveVisible && x >= _waveMinX && x <= _waveMaxX && bottom <= _waveMaxY;

        internal float WaveDepthAt(Vector3 point)
        {
            if (!WaveVisible)
                return 0f;
            Vector3 eye = _wave.Transform.InverseTransformPoint(point);
            if (eye.y >= _waveBounds.max.y || eye.z < _waveBounds.min.z || eye.z > _waveBounds.max.z)
                return 0f;
            return TideWaveImmersion.DepthAt(eye, _waveVertices, WaveColumns);
        }

        internal TideSwimSurf.Sample SampleSwimSurface(Vector3 point)
        {
            if (!WaterVisible || !_waterDetailVisible || _waterPattern == null)
                return default;

            float now = Time.time;
            // Physics can sample before the world camera advances the visual ripple state for this frame.
            float advance = Mathf.Clamp(now - _waterAnimationTime, 0f, 0.25f) / TideOceanMask.PatternSize;
            Vector2 travel = _rippleTravel + _rippleVelocity * advance;
            return TideSwimSurf.Read(_oceanCoast, _waterPattern, point, travel, _rippleVelocity, _swellStrength, now);
        }

        private Bounds WaveSpace(Bounds room)
        {
            // The crest travels along world X, so its local X and Z dimensions swap.
            Vector3 size = new Vector3(room.size.z, room.size.y, room.size.x);
            return new Bounds(_wave.Transform.InverseTransformPoint(room.center), size);
        }

        private void UpdateRoomCuts(IReadOnlyList<Bounds> rooms)
        {
            // A door can change which cells are indoors without changing the
            // outer bounds of the base or the position of a paused crest.
            int count = rooms?.Count ?? 0;
            if (_localRooms.Count != count)
            {
                _lastClippedRoom = null;
                _localRooms.Clear();
                for (int i = 0; i < count; i++) _localRooms.Add(WaveSpace(rooms[i]));
                return;
            }
            for (int i = 0; i < count; i++)
            {
                Bounds local = WaveSpace(rooms[i]);
                if (!_localRooms[i].Equals(local)) _lastClippedRoom = null;
                _localRooms[i] = local;
            }
        }

        private bool UpdateWave(Camera camera, Vector3 forward, float front, float seaLevel, float crestHeight,
            Bounds? roomClip, IReadOnlyList<Bounds> interiors, bool recedingHidden)
        {
            Vector3 across = Vector3.Cross(Vector3.up, forward);
            Vector3 observer = camera.transform.position;
            // Keep the fold at the same distance at all draw settings.
            // UpdateDistantWave fits the horizon inside the camera clip plane.
            const float extent = TideWaveLook.HalfWidth;
            // Snap to whole columns so a moving camera keeps the same world samples along the crest.
            float anchor = WaveAnchor(observer, across);
            bool shapeChanged = extent != _waveExtent || anchor != _waveAnchor || crestHeight != _waveCrest;
            if (shapeChanged)
                BuildWaveShape(extent, anchor, crestHeight);

            float edgeA = forward.x * (front + _waveBounds.min.z);
            float edgeB = forward.x * (front + _waveBounds.max.z);
            _waveMinX = Mathf.Min(edgeA, edgeB) - 1.1f;
            _waveMaxX = Mathf.Max(edgeA, edgeB) + 1.1f;
            _waveMaxY = seaLevel + _waveBounds.max.y + .1f; // Include the 25 mm outward sample on skylights.
            _wave.Transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
            _wave.Transform.position = across * anchor + forward * front + Vector3.up * seaLevel;
            if (_waveFallbackColors == null)
                _wave.SetTextureOffset(new Vector2(Mathf.Repeat(Time.time * 0.008f, 1f), 0f));

            if (roomClip is Bounds room)
            {
                Bounds localRoom = WaveSpace(room);
                if (_waveBounds.Intersects(localRoom))
                {
                    try
                    {
                        RestoreWaveDepth();
                        UpdateRoomCuts(interiors);
                        if (_waveFallbackColors == null)
                            UpdateRoomBand(localRoom, shapeChanged);
                        else
                            ClipTransparentWave(localRoom, shapeChanged);
                    }
                    catch (Exception error)
                    {
                        if (!_loggedClipFailure)
                        {
                            _loggedClipFailure = true;
                            Debug.LogWarning($"Miller's Tide could not clip the crest around a sealed room: {error}");
                        }
                        return false;
                    }
                    return true;
                }
            }

            ApplyWaveBody(shapeChanged || _fallbackWaveClipped, -1, -1);
            _fallbackWaveClipped = false;
            _waveRoom?.SetVisible(false);
            if (recedingHidden) RestoreWaveDepth();
            else UpdateDistantWave(camera, observer, across, forward, shapeChanged);
            return true;
        }

        private void UpdateDistantWave(Camera camera, Vector3 observer, Vector3 across, Vector3 forward, bool shapeChanged)
        {
            float farClip = camera.farClipPlane;
            if (camera.orthographic || camera.stereoEnabled || !(farClip > camera.nearClipPlane))
            {
                RestoreWaveDepth();
                return;
            }

            Vector3 eye = _wave.Transform.InverseTransformPoint(observer);
            Vector3 cameraForward = camera.transform.forward;
            var view = new Vector3(Vector3.Dot(cameraForward, across), cameraForward.y,
                Vector3.Dot(cameraForward, forward));
            float compressionStart = Mathf.Max(camera.nearClipPlane, farClip * TideWaveDepth.CompressionStart);
            if (!TideWaveDepth.MayExceed(_waveBounds, eye, view, compressionStart))
            {
                RestoreWaveDepth();
                return;
            }
            if (_waveDepthCompressed && !shapeChanged && _distantWaveEye.Equals(eye) &&
                _distantWaveView.Equals(view) && _distantWaveFarClip == farClip)
                return;

            _distantWaveVertices ??= new Vector3[_waveVertices.Length];
            if (!TideWaveDepth.Project(_waveVertices, _distantWaveVertices, eye, view, compressionStart,
                    farClip * TideWaveDepth.CompressionLimit))
            {
                RestoreWaveDepth();
                return;
            }

            UploadWavePositions(_distantWaveVertices);
            // Projected positions are between the original vertices and the eye.
            var bounds = _waveBounds;
            bounds.Encapsulate(eye);
            _wave.Mesh.bounds = bounds;
            _waveDepthCompressed = true;
            _distantWaveEye = eye;
            _distantWaveView = view;
            _distantWaveFarClip = farClip;
        }

        private void RestoreWaveDepth()
        {
            if (!_waveDepthCompressed)
                return;
            UploadWavePositions(_waveVertices);
            _wave.Mesh.bounds = _waveBounds;
            _waveDepthCompressed = false;
        }

        private void UploadWavePositions(Vector3[] positions) =>
            _wave.Mesh.SetVertices(positions, 0, positions.Length,
                MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);

        private void ClipTransparentWave(Bounds room, bool shapeChanged)
        {
            // Keep the entire transparent fallback on a single renderer so its draw order stays intact.
            if (!shapeChanged && _fallbackWaveClipped && _lastClippedRoom is Bounds last && last.Equals(room))
                return;
            _fallbackWaveClipped = true;
            _lastClippedRoom = null;
            _roomClip.Build(_wave.Mesh, _waveVertices, _waveUv, WaveIndices, room, fallbackColors: true, volumes: _localRooms);
            _lastClippedRoom = room;
        }

        private void UpdateRoomBand(Bounds room, bool shapeChanged)
        {
            // Translation along the direction of travel keeps the room on the same lateral columns.
            int first = Math.Max(0, FindColumn(room.min.x, includeEqual: true) - 1);
            int end = Math.Min(WaveColumns - 1, FindColumn(room.max.x, includeEqual: false));
            if (shapeChanged || first != _clipFirstColumn || end != _clipEndColumn)
            {
                _lastClippedRoom = null;
                BuildRoomBand(first, end);
                ApplyWaveBody(shapeChanged, first, end);
            }

            if (_waveRoom == null)
            {
                _waveRoom = _wave.CreateChild("Miller's Tide wave room band");
                _waveRoom.Mesh.MarkDynamic();
            }

            if (_lastClippedRoom is not Bounds last || !last.Equals(room))
            {
                _roomClip.Build(_waveRoom.Mesh, _clipVertices, _clipUv, _clipIndices, room, fallbackColors: false, volumes: _localRooms);
                _lastClippedRoom = room;
            }

            _waveRoom.SetVisible(true);
        }

        private int FindColumn(float x, bool includeEqual)
        {
            int first = 0;
            int end = WaveColumns;
            while (first < end)
            {
                int middle = first + (end - first) / 2;
                float edge = _waveVertices[middle].x;
                if (edge < x || (!includeEqual && edge == x))
                    first = middle + 1;
                else
                    end = middle;
            }
            return first;
        }

        private void BuildRoomBand(int first, int end)
        {
            int columns = end - first + 1;
            int vertexCount = columns * WaveRows;
            int indexCount = (columns - 1) * (WaveRows - 1) * IndicesPerWaveQuad;
            if (_clipVertices?.Length != vertexCount)
            {
                _clipVertices = new Vector3[vertexCount];
                _clipUv = new Vector2[vertexCount];
            }

            if (_clipIndices?.Length != indexCount)
                _clipIndices = new int[indexCount];
            _waveBodyIndices ??= new int[WaveIndices.Length];
            _waveBodyIndexCount = WaveIndices.Length - indexCount;

            for (int row = 0; row < WaveRows; row++)
            {
                Array.Copy(_waveVertices, row * WaveColumns + first, _clipVertices, row * columns, columns);
                Array.Copy(_waveUv, row * WaveColumns + first, _clipUv, row * columns, columns);
            }

            // Both meshes share the original vertices at the edges of the band, including their UVs.
            int bandWrite = 0;
            int bodyWrite = 0;
            int beforeBand = first * IndicesPerWaveQuad;
            int afterBand = (WaveColumns - 1 - end) * IndicesPerWaveQuad;
            int bandRowCount = (end - first) * IndicesPerWaveQuad;
            for (int row = 0; row < WaveRows - 1; row++)
            {
                int rowStart = row * (WaveColumns - 1) * IndicesPerWaveQuad;
                Array.Copy(WaveIndices, rowStart, _waveBodyIndices, bodyWrite, beforeBand);
                bodyWrite += beforeBand;
                for (int index = rowStart + beforeBand; index < rowStart + beforeBand + bandRowCount; index++)
                {
                    int source = WaveIndices[index];
                    _clipIndices[bandWrite++] = source / WaveColumns * columns + source % WaveColumns - first;
                }
                Array.Copy(WaveIndices, rowStart + beforeBand + bandRowCount, _waveBodyIndices, bodyWrite, afterBand);
                bodyWrite += afterBand;
            }
        }

        private void BuildWaveShape(float extent, float anchor, float crestHeight)
        {
            _waveBounds = new Bounds(Vector3.zero, Vector3.zero);
            for (int column = 0; column < WaveColumns; column++)
            {
                float localX = (column - (WaveColumns - 1) * 0.5f) * (2f * extent / (WaveColumns - 1));
                float lateral = localX / extent;
                float worldX = localX + anchor;
                var shape = TideWaveLook.GetColumn(worldX);
                var side = new TideWaveLook.Shoulder(lateral);

                for (int row = 0; row < WaveRows; row++)
                {
                    int index = row * WaveColumns + column;
                    shape.GetRenderPoint(row, crestHeight, side, out float y, out float z, out float v,
                        crestHeight > TideSchedule.CrestHeight ? 2f : 1f);
                    _waveVertices[index] = new Vector3(localX, y, z);
                    _waveBounds.Encapsulate(_waveVertices[index]);
                    _waveUv[index] = new Vector2(worldX / TideWaveLook.TextureRepeatMetres, v);
                }
            }

            _waveExtent = extent;
            _waveAnchor = anchor;
            _waveCrest = crestHeight;
        }

        private void ApplyWaveBody(bool shapeChanged, int first, int end)
        {
            if (!shapeChanged && first == _clipFirstColumn && end == _clipEndColumn)
                return;
            if (shapeChanged)
            {
                _wave.Mesh.Clear();
                _wave.Mesh.vertices = _waveVertices;
                _wave.Mesh.uv = _waveUv;
                if (_waveFallbackColors != null)
                    _wave.Mesh.colors32 = _waveFallbackColors;
                _wave.Mesh.subMeshCount = 1;
            }
            int[] indices = first < 0 ? WaveIndices : _waveBodyIndices;
            int count = first < 0 ? WaveIndices.Length : _waveBodyIndexCount;
            _wave.Mesh.SetTriangles(indices, 0, count, 0, calculateBounds: false);
            _wave.Mesh.bounds = _waveBounds;
            _clipFirstColumn = first;
            _clipEndColumn = end;
        }

        private static int[] CreateWaveIndices()
        {
            int[] triangles = new int[(WaveColumns - 1) * (WaveRows - 1) * IndicesPerWaveQuad];
            int write = 0;
            for (int row = 0; row < WaveRows - 1; row++)
            {
                for (int x = 0; x < WaveColumns - 1; x++)
                {
                    int first = row * WaveColumns + x;
                    int next = first + WaveColumns;
                    triangles[write++] = first;
                    triangles[write++] = next;
                    triangles[write++] = first + 1;
                    triangles[write++] = first + 1;
                    triangles[write++] = next;
                    triangles[write++] = next + 1;

                    // The opaque shader culls back faces. Supply the opposite winding on each quad.
                    triangles[write++] = first;
                    triangles[write++] = first + 1;
                    triangles[write++] = next;
                    triangles[write++] = first + 1;
                    triangles[write++] = next + 1;
                    triangles[write++] = next;
                }
            }

            return triangles;
        }

        private Texture2D CreateWaveTexture()
        {
            const int width = TideWaveLook.TextureWidth;
            const int height = TideWaveLook.TextureHeight;
            Color32[] pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    TideWaveLook.GetTexel(x, y, out byte red, out byte green, out byte blue);
                    pixels[y * width + x] = new Color32(red, green, blue, 255);
                }
            }

            Texture2D texture = CreateTexture("Miller's Tide breaking wave", width, height, pixels, TextureWrapMode.Repeat);
            texture.wrapModeV = TextureWrapMode.Clamp;
            // Reuse the original noise and foam. Keep white water bright against
            // the dark blue-green face without regenerating noise on the first King Tide.
            for (int i = 0; i < pixels.Length; i++)
            {
                Color32 p = pixels[i];
                float foam = Mathf.Clamp01((p.r - 40f) / 100f);
                pixels[i] = new Color32((byte)Mathf.Min(255f, p.r * (.55f + .56f * foam)),
                    (byte)Mathf.Min(255f, p.g * (.69f + .42f * foam)),
                    (byte)Mathf.Min(255f, p.b * (.78f + .32f * foam)), 255);
            }
            _kingWaveTexture = CreateTexture("Miller's Tide King Tide", width, height, pixels, TextureWrapMode.Repeat);
            _kingWaveTexture.wrapModeV = TextureWrapMode.Clamp;
            return texture;
        }

        private static Texture2D LoadBlackHoleTexture()
        {
            if (SystemInfo.maxTextureSize < SkyTextureWidth)
                return CreateFallbackBlackHoleTexture();

            Texture2D texture = null;
            try
            {
                string root = Path.GetDirectoryName(typeof(TideVisuals).Assembly.Location);
                byte[] png = File.ReadAllBytes(Path.Combine(root, BlackHoleTexturePath));
                texture = new Texture2D(SkyTextureWidth, SkyTextureHeight, TextureFormat.RGBA32,
                    Texture.GenerateAllMips, linear: false, createUninitialized: true,
                    ignoreMipmapLimit: true, mipmapLimitGroupName: null)
                {
                    name = "Miller's Tide accretion disk",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Trilinear,
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (!ImageConversion.LoadImage(texture, png, markNonReadable: true) ||
                    texture.width != SkyTextureWidth || texture.height != SkyTextureHeight)
                    throw new InvalidDataException("Gargantua.png must be a 3072 × 2304 PNG.");
                return texture;
            }
            catch (Exception error)
            {
                if (texture != null)
                    Object.Destroy(texture);
                Debug.LogWarning($"Miller's Tide is using its fallback Gargantua texture. {error.Message}");
                return CreateFallbackBlackHoleTexture();
            }
        }

        private static Texture2D CreateFallbackBlackHoleTexture()
        {
            const int width = 512;
            const int height = 384;
            Color32[] pixels = new Color32[width * height];
            const float tilt = -9f * Mathf.Deg2Rad;
            float cosTilt = Mathf.Cos(tilt);
            float sinTilt = Mathf.Sin(tilt);
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    float u = (2f * x / (width - 1) - 1f) * 2.6f;
                    float v = (2f * y / (height - 1) - 1f) * 2.6f / SkyAspect;
                    float diskX = u * cosTilt + v * sinTilt;
                    float diskY = -u * sinTilt + v * cosTilt;
                    pixels[y * width + x] = DrawBlackHole(diskX, diskY);
                }
            }

            return CreateTexture("Miller's Tide accretion disk fallback", width, height, pixels, TextureWrapMode.Clamp);
        }

        private static Color DrawBlackHole(float x, float y)
        {
            float radius = Mathf.Sqrt(x * x + y * y);
            float azimuth = Mathf.Atan2(y, x);
            float doppler = Mathf.Lerp(1f, 0.50f, SmoothRange(-1.6f, 1.6f, x));
            Color color = new Color(0f, 0f, 0f, 0f);

            // A broader lensed image wraps the accretion disk over and under the shadow.
            float lensRadius = EllipseRadius(x, y - 0.035f, 1.30f, 1.07f);
            float northArc = Mathf.Lerp(0.32f, 1f, SmoothRange(-0.35f, 0.46f, y));
            float strands = Mathf.Sin(azimuth * 20f) * 0.015f;
            float glow = Gaussian(lensRadius - 1.08f, 0.155f) * northArc * doppler;
            Over(ref color, new Color(0.72f, 0.31f, 0.15f), glow * 0.24f);
            float arcs = Gaussian(lensRadius - 1.015f + strands, 0.031f)
                + Gaussian(lensRadius - 1.095f, 0.023f) * 0.40f
                + Gaussian(lensRadius - 1.17f - strands, 0.038f) * 0.27f;
            Over(ref color, new Color(1f, 0.65f, 0.36f), Mathf.Clamp01(arcs * northArc * doppler * 0.86f));

            // The narrow hot ring follows the silhouette even where the lensed arc curves away.
            float photonRing = Gaussian(radius - 0.803f, 0.018f) * doppler;
            Over(ref color, new Color(1f, 0.74f, 0.47f), photonRing * 0.87f);
            float shadow = 1f - SmoothRange(0.769f, 0.796f, radius);
            Over(ref color, new Color(0.006f, 0.009f, 0.016f), shadow);

            // The visible near side crosses the lower third of the black-hole shadow.
            float diskOffset = 0.23f * Gaussian(x, 1.13f);
            float diskRadius = EllipseRadius(x, y + diskOffset, 1f, 0.225f);
            float innerEdge = SmoothRange(0.73f, 0.95f, diskRadius);
            float outerEdge = 1f - SmoothRange(1.28f, 2.42f, diskRadius);
            float nearSide = Mathf.Max(1f - SmoothRange(-0.06f, 0.04f, y), SmoothRange(0.75f, 0.90f, radius));
            float grain = Mathf.PerlinNoise(x * 7.1f + 20f, y * 31f + 11f);
            float bands = 0.76f + 0.08f * Mathf.Sin(diskRadius * 43f + grain * 3f) + grain * 0.18f;
            float disk = innerEdge * outerEdge * nearSide * bands * doppler;
            Color plasma = Color.Lerp(new Color(0.89f, 0.34f, 0.16f), new Color(1f, 0.88f, 0.67f), 1f - SmoothRange(0.96f, 2.05f, diskRadius));
            Over(ref color, plasma, Mathf.Clamp01(disk));

            float thinBand = GoldenBand(x, y, diskOffset) * nearSide * doppler;
            Over(ref color, new Color(1f, 0.85f, 0.64f), thinBand);
            return color;
        }

        private static float GoldenBand(float x, float y, float diskOffset)
        {
            float core = Gaussian(y + diskOffset + 0.01f * Mathf.Sin(x * 6f), 0.040f);
            return core * (1f - SmoothRange(0.76f, 2.42f, Mathf.Abs(x))) * 0.83f;
        }

        private static void Over(ref Color background, Color source, float alpha)
        {
            if (alpha <= 0.0001f)
                return;

            float remain = background.a * (1f - alpha);
            float combined = alpha + remain;
            background = new Color(
                (source.r * alpha + background.r * remain) / combined,
                (source.g * alpha + background.g * remain) / combined,
                (source.b * alpha + background.b * remain) / combined,
                combined);
        }

        private static Texture2D CreateTexture(string name, int width, int height, Color32[] pixels, TextureWrapMode wrap)
        {
            Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, true)
            {
                name = name,
                wrapMode = wrap,
                filterMode = FilterMode.Trilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        private static float OceanExtent(Camera camera)
        {
            return Mathf.Clamp(Mathf.Ceil(camera.farClipPlane / 128f) * 160f, 3200f, 7000f);
        }

        private static float RoundTo(float value, float step)
        {
            return Mathf.Round(value / step) * step;
        }

        private static float SmoothRange(float from, float to, float value)
        {
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, value));
        }

        private static float Gaussian(float distance, float width)
        {
            float normalized = distance / width;
            return Mathf.Exp(-normalized * normalized);
        }

        private static float EllipseRadius(float x, float y, float width, float height)
        {
            x /= width;
            y /= height;
            return Mathf.Sqrt(x * x + y * y);
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            Hide();
            _disposed = true;
            _planktonLayer?.Dispose();
            Object.Destroy(_planktonTexture);
            Object.Destroy(_starMaterial);
            Object.Destroy(_highlightMaterial);
            Object.Destroy(_starMesh);
            _surfBreakers?.Dispose();
            _waterFoam?.Dispose();
            _waterDetail?.Dispose();
            _waterHorizon?.Dispose();
            _water?.Dispose();
            _waveRoom?.Dispose();
            _wave?.Dispose();
            _blackHole?.Dispose();
            _rain?.Dispose();
            _waveMist?.Dispose();
            _windowWater?.Dispose();
            Object.Destroy(_waterTexture);
            Object.Destroy(_stillWaterTexture);
            Object.Destroy(_foamTexture);
            Object.Destroy(_breakerFoamTexture);
            Object.Destroy(_waveTexture);
            Object.Destroy(_kingWaveTexture);
            Object.Destroy(_blackHoleTexture);
        }

        private sealed class Layer : IDisposable
        {
            private readonly GameObject _object;
            private readonly Material _material;
            private readonly Material _stillMaterial;
            private readonly bool _ownsMaterial;
            private Color _waterTint = Color.white;

            internal Transform Transform => _object.transform;
            internal Mesh Mesh { get; }

            internal Layer(string name, Shader shader, Texture2D texture, int queue, float tintAlpha = 0.5f,
                Texture2D stillTexture = null, bool blendWater = false, bool localOnly = false)
                : this(name, CreateMaterial(name, shader, texture, queue, tintAlpha, blendWater),
                    stillTexture == null ? null : CreateMaterial(name + " still water", shader, stillTexture, queue,
                        tintAlpha, blendWater), null, localOnly)
            {
            }

            internal static Material CreateMaterial(string name, Shader shader, Texture2D texture, int queue, float tintAlpha,
                bool blendWater)
            {
                var material = new Material(shader)
                {
                    name = name,
                    hideFlags = HideFlags.HideAndDontSave,
                    mainTexture = texture,
                    renderQueue = queue
                };

                if (material.HasProperty("_Color"))
                    material.SetColor("_Color", Color.white);
                if (material.HasProperty("_TintColor"))
                    material.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, tintAlpha));
                if (blendWater)
                {
                    // Draw after the seabed and sky but before foam and glass. Every
                    // quad has both windings, so cull the reverse face to blend once.
                    material.SetFloat("_Mode", 2f);
                    material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                    material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                    material.SetFloat("_ZWrite", 1f);
                    material.SetFloat("_Cull", (float)CullMode.Back);
                    material.EnableKeyword("_ALPHABLEND_ON");
                    material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                    material.DisableKeyword("_ALPHATEST_ON");
                    material.SetOverrideTag("RenderType", "Transparent");
                }
                return material;
            }

            private Layer(string name, Material material, Material stillMaterial, Transform parent, bool localOnly = false)
            {
                _object = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave, layer = 0 };
                if (parent != null)
                    Transform.SetParent(parent, false);
                Mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
                _material = material;
                _stillMaterial = stillMaterial;
                _ownsMaterial = parent == null;
                if (localOnly) return;
                _object.AddComponent<MeshFilter>().sharedMesh = Mesh;
                MeshRenderer renderer = _object.AddComponent<MeshRenderer>();
                if (_stillMaterial == null)
                    renderer.sharedMaterial = _material;
                else
                    renderer.sharedMaterials = new[] { _material, _stillMaterial };
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.allowOcclusionWhenDynamic = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }

            // These transparent details are built around the main camera and
            // its view direction. Don't repeat them in portal and device feeds.
            // The physical ocean surface and the wave remain visible there.
            internal void DrawLocal(Camera camera) =>
                Graphics.DrawMesh(Mesh, Transform.localToWorldMatrix, _material, _object.layer, camera, 0, null,
                    ShadowCastingMode.Off, receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);

            internal Layer CreateChild(string name)
            {
                var child = new Layer(name, _material, _stillMaterial, Transform);
                child.SetLayer(_object.layer);
                return child;
            }

            internal void SetVisible(bool visible)
            {
                if (_object != null && _object.activeSelf != visible)
                    _object.SetActive(visible);
            }

            internal void SetLayer(int layer)
            {
                if (_object.layer != layer)
                    _object.layer = layer;
            }

            internal void SetTextureOffset(Vector2 offset) => _material.SetTextureOffset(MainTextureId, offset);

            // The GPU provider owns the replacement and can revoke it at any time.
            // Sharing the material keeps both sides of every clipped seam in sync.
            private Texture2D _replacement;
            internal void ReplaceTexture(Texture2D replacement, Texture2D fallback)
            {
                if (ReferenceEquals(_replacement, replacement)) return;
                _material.SetTexture(MainTextureId, replacement ? replacement : fallback);
                _replacement = replacement;
            }

            // Near detail shares these two materials with the offshore mask.
            internal void SetWaterTint(Color tint)
            {
                if (_waterTint == tint) return;
                _waterTint = tint;
                // SetVector avoids a second color-space conversion. Legacy particles
                // double their tint in the shader and use 0.5 for neutral alpha.
                if (_material.HasProperty("_Color"))
                {
                    _material.SetVector("_Color", tint);
                    _stillMaterial.SetVector("_Color", tint);
                }
                else if (_material.HasProperty("_TintColor"))
                {
                    _material.SetVector("_TintColor", tint * 0.5f);
                    _stillMaterial.SetVector("_TintColor", tint * 0.5f);
                }
            }

            public void Dispose()
            {
                Object.Destroy(_object);
                Object.Destroy(Mesh);
                if (_ownsMaterial)
                {
                    Object.Destroy(_material);
                    Object.Destroy(_stillMaterial);
                }
            }
        }
    }
}
