using Assets.Scripts;
using Assets.Scripts.GridSystem;
using HarmonyLib;
using MillersTide;
using UnityEngine;

int passed = 0;
void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
    passed++;
}
static bool Near(float a, float b) => MathF.Abs(a - b) < 0.00001f;

var hooks = new Harmony();
TideDaylightLighting.Register(hooks);
var sun = OrbitalSimulation.WorldSun;
sun.cullingMask = 0x33;
var camera = CameraController.CurrentCamera;
var midnight = new Vector3(0f, -0.97f, -0.23f).normalized;
var nativeColor = new Color(1f, 0.9f, 0.8f);
const float ambient = 0.1f;
void Fill() => hooks.After(nameof(AtmosphericScattering.ManagerUpdate));
void Frame(Vector3 direction, float irradiance = 0f)
{
    // Stationeers assigns the native values before calling each postfix.
    OrbitalSimulation.WorldSunVector = direction;
    sun.intensity = OrbitalSimulation.SolarIntensity = irradiance;
    sun.color = nativeColor;
    hooks.After("SetSolarIntensity");
    RenderSettings.ambientIntensity = ambient;
    Fill();
}

GameManager.IsBatchMode = true;
Frame(midnight);
GameManager.IsBatchMode = false;
Frame(Vector3.up, 0.68f);
Check(GameObject.Created.Count == 0, "Created a moonlight in batch mode or daylight");
Check(Near(sun.intensity, 0.68f * 2.35f) && Near(RenderSettings.ambientIntensity, 0.36f), "Noon lighting");
TideDaylightLighting.SetWaveShadow(1f);
Check(Near(sun.intensity, 0.68f * 2.35f * 0.28f) && Near(RenderSettings.ambientIntensity, 0.256f), "Crest shadow");
TideDaylightLighting.SetWaveShadow(0f);
Frame(Vector3.up, 0.34f);
Check(Near(RenderSettings.ambientIntensity, 0.23f), "Daytime weather transmission");
OrbitalSimulation.EclipseRatio = 1f;
Frame(new Vector3(1f, 0f, 0f));
Check(Near(RenderSettings.ambientIntensity, ambient), "An eclipse at the horizon should suppress twilight fill");
OrbitalSimulation.EclipseRatio = 0f;
Frame(new Vector3(1f, 0.1f, 0f), 0.68f);
Check(sun.color != nativeColor && sun.intensity < 0.68f, "Low sun should be tinted and dimmed");
TideDaylightLighting.Clear();
Check(sun.color == nativeColor && Near(sun.intensity, 0.68f) && Near(RenderSettings.ambientIntensity, ambient),
    "Cleanup should restore the native sun and ambient level");

TideMoon.SetNight(1);
Frame(midnight);
var source = GameObject.Created.Single();
var moon = source.Light;
Check(moon.enabled && moon.type == LightType.Directional && moon.cullingMask == sun.cullingMask &&
    source.hideFlags == HideFlags.HideAndDontSave && moon.color.b > moon.color.r, "Expected a cool world light");
Check(moon.transform.rotation == Quaternion.LookRotation(TideMoon.Direction(midnight) * -1f, Vector3.up),
    "Light must come from the visible moon");
Check(Near(moon.intensity, 0.38f) && Near(RenderSettings.ambientIntensity, 0.35f), "Full moon lighting");
Check(sun.color == nativeColor && sun.intensity == 0f && OrbitalSimulation.SolarIntensity == 0f,
    "Moonlight changed the sun or solar power");
Fill();
Check(Near(RenderSettings.ambientIntensity, 0.35f), "Repeated updates accumulated ambient light");
TideMoon.SetNight(3);
WorldManager.IsGamePaused = true;
Fill();
Check(Near(moon.intensity, 0.38f) && Near(RenderSettings.ambientIntensity, 0.35f), "Light changed while paused");
WorldManager.IsGamePaused = false;
Frame(midnight);
Check(Near(moon.intensity, 0.19f) && Near(RenderSettings.ambientIntensity, 0.30f), "Quarter moon lighting");
TideMoon.SetNight(5);
Frame(midnight);
Check(!moon.enabled && Near(RenderSettings.ambientIntensity, 0.25f), "New moon should retain diffuse night light");
TideMoon.SetNight(9);
Frame(midnight);
Check(moon.enabled && Near(moon.intensity, 0.38f), "Moonlight did not return after one cycle");

void Suppressed(string context, Action enter, Action leave)
{
    enter();
    // No native reset here. The mod must undo its own contribution.
    Fill();
    Check(!moon.enabled && Near(RenderSettings.ambientIntensity, ambient), $"Moonlight leaked into {context}");
    leave();
    Frame(midnight);
    Check(moon.enabled && Near(RenderSettings.ambientIntensity, 0.35f), $"No recovery from {context}");
}
var rooms = GridController.World.RoomController;
Suppressed("sealed room", () => rooms.Indoors = true, () => rooms.Indoors = false);
Suppressed("closed cabin", () => Cell.Current = new Cabin(false), () => Cell.Current = new Cabin(true));
Cell.Current = null;
CameraController.IsUnderWater = true;
TideDaylightLighting.WaterImmersion = 0.5f;
Fill();
Check(Near(moon.intensity, 0.19f) && Near(RenderSettings.ambientIntensity, 0.225f),
    "Moonlight and ambient light must follow the visible swell instead of the flat water flag");
CameraController.IsUnderWater = false;
Suppressed("water", () => TideDaylightLighting.WaterImmersion = 1f, () => TideDaylightLighting.WaterImmersion = 0f);
Suppressed("orbit", () => camera.transform.position = new(0, 1000, 0), () => camera.transform.position = new(0, 24, 0));
Suppressed("map", () => camera.orthographic = true, () => camera.orthographic = false);
Suppressed("inactive camera", () => camera.isActiveAndEnabled = false, () => camera.isActiveAndEnabled = true);
Suppressed("invalid orbit", () => OrbitalSimulation.IsValid = false, () => OrbitalSimulation.IsValid = true);
Suppressed("missing sun direction", () => OrbitalSimulation.WorldSunVector = default, () => { });
Suppressed("other world", () => WorldManager.CurrentWorldId = "Europa", () => WorldManager.CurrentWorldId = TidePlugin.WorldId);
Suppressed("loading", () => GameManager.GameState = GameState.Loading, () => GameManager.GameState = GameState.Running);
Suppressed("batch mode", () => GameManager.IsBatchMode = true, () => GameManager.IsBatchMode = false);

TideRainVisuals.Wet = true;
Frame(midnight);
Check(moon.intensity > 0.35f && moon.intensity < 0.38f, "Clouds should dim the moon gradually");
for (int i = 0; i < 240; i++) Frame(midnight);
Check(Near(moon.intensity, 0.38f * 0.35f) && Near(RenderSettings.ambientIntensity, 0.285f), "Rain attenuation");
TideDawnStorm.IsActive = true;
for (int i = 0; i < 240; i++) Frame(midnight);
Check(!moon.enabled && Near(RenderSettings.ambientIntensity, 0.25f), "Gale should hide the moon");
TideDawnStorm.IsActive = TideRainVisuals.Wet = false;
for (int i = 0; i < 240; i++) Frame(midnight);
Check(moon.enabled && Near(moon.intensity, 0.38f) && GameObject.Created.Count == 1, "Reuse the light after storms");
Frame(Vector3.up, 0.68f);
Check(!moon.enabled, "Moonlight persisted after sunrise");

var sky = RenderSettings.skybox;
TideDaylightLighting.UpdateSky(true, midnight);
Check(Near(sky.GetFloat("_Exposure"), 0.68f) && WorldSetting.Current.SkyBox.GetFloat("_Exposure") == 1f,
    "Night exposure must affect only the active sky instance");
Frame(midnight);
TideDaylightLighting.Clear();
Check(!source && !moon && !moon.enabled && Near(RenderSettings.ambientIntensity, ambient) &&
    sky.GetFloat("_Exposure") == 1f, "Cleanup should destroy the light and restore the native sky and ambient level");

Frame(Vector3.up, 0.68f);
TideDaylightLighting.UpdateSky(true, midnight);
RenderSettings.ambientIntensity = 0.57f;
sun.intensity = 0.22f;
sky.SetFloat("_Exposure", 0.81f);
TideDaylightLighting.Clear();
Check(RenderSettings.ambientIntensity == 0.57f && sun.intensity == 0.22f && sky.GetFloat("_Exposure") == 0.81f,
    "Cleanup clobbered newer external lighting values");

foreach (var space in new[] { ColorSpace.Gamma, ColorSpace.Linear })
{
    QualitySettings.activeColorSpace = space;
    Color Render(Color value) => space == ColorSpace.Linear ? value.linear : value;
    TideMoon.SetNight(1);
    var noon = new TideOceanReflection(Vector3.up, 1f);
    var sunset = new TideOceanReflection(new Vector3(1f, 0f, 0f), 1f);
    var night = new TideOceanReflection(midnight, 1f);
    Check(noon.SurfaceTint() == Color.white && sunset.SurfaceTint() == Color.white && sunset.Strength > 0.99f,
        "Tint modified daylight or sunset");
    var tint = night.SurfaceTint();
    var water = Render(TideOceanPattern.StillWaterColor) * tint;
    var expected = Render(TideOceanReflection.NightWater);
    Check(water.r < water.g && water.g < water.b && tint.b < 0.35f && tint.a == 1f &&
        Near(water.r, expected.r) && Near(water.g, expected.g) && Near(water.b, expected.b),
        $"Night sea should be dark navy, match the horizon and retain opacity in {space}");
    var gain = night.SurfaceGain();
    var path = Render(Color.Lerp(TideOceanReflection.NightWater, night.Horizon, 0.28f * night.Strength));
    Check(path.b > 2f * water.b && Near(water.b * (1f + gain.b), path.b) && gain.a == 0f,
        "The shared night tint should not suppress moonlight on the near mesh");
    TideMoon.SetNight(5);
    var dark = new TideOceanReflection(midnight, 1f);
    Check(dark.SurfaceTint() == tint && dark.SurfaceGain().b == 0 && night.MatchesHorizon(dark),
        "A new moon should remove only the reflected path");
    float previous = 1f;
    for (int i = 0; i <= 40; i++)
    {
        float elevation = -i / 100f;
        var dusk = new TideOceanReflection(new Vector3(MathF.Sqrt(1f - elevation * elevation), elevation, 0f), 0f);
        float blue = dusk.SurfaceTint().b;
        Check(blue <= previous && previous - blue < 0.09f, "Abrupt or reversed dusk transition");
        previous = blue;
    }
    Check(Near(previous, tint.b), "Overcast dusk did not reach the night tint");
}
Console.WriteLine($"PASS {passed} surface lighting checks.");
