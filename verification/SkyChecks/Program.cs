using MillersTide;
using UnityEngine;

int passed = 0;
void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
    passed++;
}

foreach (int sign in new[] { -1, 1 })
{
    var sim = OrbitalSimulation.System = new OrbitalSimulation(sign);
    var clock = new SolarTides(new WorldSetting());
    for (int dayNumber = 0; dayNumber <= 20; dayNumber++)
    {
        foreach (double seconds in new[] { -120d, -0.1d, 0.1d, 120d, 599d })
        {
            double elapsed = dayNumber * sim.DayLengthSeconds + seconds;
            sim.SimulationTimeSeconds = (769d + elapsed) * sim.TimeScale;
            Check(clock.TryGetFrame(elapsed, out var frame) &&
                Math.Abs(frame.PassedSeconds - (50d + seconds - 600d)) < 0.001d,
                "The crest should reach the center exactly at sunset");
            Check(clock.TryGetDawn(out long date, out double until) && date == dayNumber &&
                Math.Abs(until + seconds) < 0.001d, "Wrong local dawn or dawn date");
        }
    }
}

var before = TideDayCycle.Sample(new Vector3(0, -1, 0));
for (int i = -899; i <= 900; i++)
{
    float angle = i * MathF.PI / 1800f;
    var rise = TideDayCycle.Sample(new Vector3(-MathF.Cos(angle), MathF.Sin(angle), 0));
    var set = TideDayCycle.Sample(new Vector3(MathF.Cos(angle), MathF.Sin(angle), 0));
    Check(rise.Daylight == set.Daylight && rise.Direct == set.Direct && rise.Twilight == set.Twilight,
        "The two horizons should have equal brightness");
    Check(rise.Daylight >= before.Daylight && rise.Direct >= before.Direct &&
        rise.Direct - before.Direct < 0.006f && rise.Daylight - before.Daylight < 0.003f,
        "Daylight should increase gradually across the horizon");
    if (i == 0)
        Check(rise.Daylight > 0.2f && rise.Direct == 0 && rise.Twilight == 1f, "Missing twilight at sunrise");
    before = rise;
}
Check(before.Direct == 1f && before.Daylight == 1f && before.Twilight == 0f, "Wrong noon light");

var view = new Camera { farClipPlane = 2400f };
view.transform.position = new Vector3(130f, 20f, 80f);
var nativeStars = new MeshRenderer();
var alreadyHidden = new MeshRenderer { forceRenderingOff = true };
SkyBoxController.Instance.Starfields.Add(new StarfieldSkybox { Renderer = nativeStars });
SkyBoxController.Instance.Starfields.Add(new StarfieldSkybox { Renderer = alreadyHidden });
SkyBoxController.Instance.Starfields.Add(new StarfieldSkybox());
var clouds = new TideSkyClouds();
Draw[] Frame(Vector3 sun, float flash = 0f, int layer = 7, float immersion = 0f)
{
    view.Finish();
    Graphics.Calls.Clear();
    Time.time += 0.25f;
    clouds.Draw(view, layer, sun, view.transform.position, flash, immersion);
    return Graphics.Calls.ToArray();
}

var day = Frame(Vector3.up);
Check(clouds.ReflectedSky == null && clouds.SurfaceStarlight == 0f, "Daytime water kept the night sky");
Check(!nativeStars.forceRenderingOff && alreadyHidden.forceRenderingOff, "Daytime changed native star visibility");
Check(day.Length == 2 && day.All(d => d.Camera == view && d.Layer == 7 && !d.Shadows),
    "Only the two cloud decks should render at midday on the world camera");
Check(day[0].Queue < day[1].Queue && day[0].Transform.Position.y > day[1].Transform.Position.y,
    "Upper deck must render behind low banks");
Check(day.All(d => d.Indices.All(i => i >= 0 && i < d.Points.Length)), "Invalid cloud triangle");
Check(day.All(d => d.Colors[0].a > 0 && d.Colors[^1].a == 0), "Missing fade at cloud deck edges");
var moving = Frame(Vector3.up);
Check(day.Zip(moving).All(p => p.First.Colors == p.Second.Colors), "Steady daylight re-uploaded cloud colors");
Check(moving[1].Uvs[0].x < day[1].Uvs[0].x && moving[0].Uvs[0].y > day[0].Uvs[0].y,
    "Low cloud and cirrus wind offsets should drift separately");

// Sample opposite bearings on a middle cloud ring and the row nearest the horizon.
const int setting = 1 + 4 * 36, rising = setting + 18, skySet = 1 + 7 * 36, skyRise = skySet + 18;
var sunsetSun = new Vector3(1, 0, 0);
var sunset = Frame(sunsetSun);
WaveSkyChecks.Run(sunset, Check);
void CheckHorizon(Draw[] frame, int expected)
{
    Draw horizon = frame.Single(draw => draw.Queue == 2951);
    Draw deck = frame.Single(draw => draw.Queue == 2982);
    int skipped = deck.Indices.Length - horizon.Indices.Length;
    Check(horizon.Indices.Length == expected * 3 && horizon.Indices.SequenceEqual(deck.Indices.Skip(skipped)) &&
        deck.Indices.Take(skipped).All(i => horizon.Colors[i].a == 0), "Clipped visible haze or retained a clear cap");
}
CheckHorizon(sunset, 576);
Check(sunset.Select(d => d.Queue).SequenceEqual(new[] { 2951, 2981, 2982, 2983 }),
    "Twilight must render behind Gargantua with clouds and rims in front");
Check(sunset[0].Colors.Max(c => c.a) < 200 && sunset[0].Colors[skySet].a > 180 && sunset[0].Colors[skyRise].a < 40,
    "Sky glow should be translucent and strongest near the disk");
Check(sunset[0].Points.All(p => p.x < 1f && float.IsFinite(p.sqrMagnitude)) && sunset[0].Points[skySet].x > 0.99f,
    "Gradient should sit behind the compressed wave and inside the far clip plane");
Check(sunset[1].Colors[setting].r > sunset[1].Colors[rising].r + 140 &&
    sunset[2].Colors[setting].r > sunset[2].Colors[rising].r + 50 &&
    sunset[3].Colors[setting].a > sunset[3].Colors[rising].a + 100, "Warmth must follow the disk on both decks");
Check(sunset[3].Uvs.SequenceEqual(sunset[2].Uvs) && sunset[3].Transform == sunset[2].Transform, "Misaligned rims");

// The test texture has an opaque bank spanning columns 16 through 47.
static byte RimAt(int x) => Texture2D.Rim[32 * 64 + x].a;
Check(RimAt(47) > 240 && RimAt(16) == 0 && RimAt(48) == 0 && RimAt(32) == 0,
    "Rim light should stay on exposed edges and leave clear gaps and dense cores alone");
var next = Frame(sunsetSun);
Check(Texture2D.Uploads == 1 && next[3].Colors == sunset[3].Colors, "Unchanged sun rebuilt rim data");
Check(next[3].Uvs.SequenceEqual(next[2].Uvs) && next[3].Uvs[0] != sunset[3].Uvs[0], "Rims did not drift with banks");
var sunrise = Frame(new Vector3(-1, 0, 0));
Check(sunrise[0].Colors[skyRise].a > sunrise[0].Colors[skySet].a && RimAt(47) == 0 && RimAt(16) > 240,
    "Dawn should reverse both the sky and the illuminated cloud edge");
Check(sunrise[0].Colors[skyRise].g > sunset[0].Colors[skySet].g, "Dawn should have a softer peach tint than sunset");
var duskAll = Frame(new Vector3(1, -0.17f, 0));
Check(clouds.ReflectedSky?.Yaw == 20f && clouds.SurfaceStarlight == duskAll[0].Opacity,
    "Reflections lost the dome orientation or dusk fade");
var panorama = clouds.ReflectedSky.Panorama;
Check(duskAll[0].Queue == 2948 && duskAll[0].Opacity > 0.3f && duskAll[0].Opacity < 0.7f,
    "Stars should emerge gradually behind blue hour");
var dusk = duskAll.Where(d => d.Queue >= 2951).ToArray();
Check(dusk.Length == 3 && dusk[1].Colors[setting].r > dusk[1].Colors[rising].r + 30 &&
    dusk[2].Colors[setting].r == dusk[2].Colors[rising].r, "Cirrus should retain afterglow longer than low banks");
var midnight = new Vector3(0, -0.97f, -0.23f);
var full = Frame(midnight);
CheckHorizon(full, 360);
CheckHorizon(Frame(sunsetSun), 576);
full = Frame(midnight);
Check(clouds.ReflectedSky?.Yaw == 0f && clouds.SurfaceStarlight == 1f && clouds.ReflectedSky.Panorama == panorama,
    "The water should share the rendered sky texture on a clear night");
Check(full.Select(d => d.Queue).SequenceEqual(new[] {2948, 2949, 2951, 2981, 2982}) && full[0].Opacity == 1f,
    "Stars and moon must render behind horizon haze and moving clouds at midnight");
Check(nativeStars.forceRenderingOff, "Native star mesh duplicated the panorama");
new Camera().Finish();
Check(nativeStars.forceRenderingOff, "A different camera restored the star meshes");
view.Finish();
Check(!nativeStars.forceRenderingOff && alreadyHidden.forceRenderingOff, "Failed to restore native star visibility");
Check(full.Take(2).All(d => d.Indices.All(i => i >= 0 && i < d.Points.Length) &&
    d.Points.Length == d.Uvs.Length && d.Points.Length == d.Colors.Length && d.Camera == view && !d.Shadows),
    "Malformed sky mesh");
Check(full[0].Colors[0].a == 0 && full[0].Colors[^1].a == 255 && full[0].Transform.Position == view.transform.position,
    "Dome must follow the eye and fade at the horizon");
Check(full[0].Indices.Length == 8192 * 3 && full[0].Indices.Min() == 32 * 129,
    "Surface should draw only the upper star hemisphere, including the equator");
Check(full[0].Points.Zip(full[0].Colors).All(p => p.First.y > 0f || p.Second.a == 0),
    "Lower hemisphere leaked through the surface");
Check(Frame(default).Length == 2 && TideMoon.Visibility(default) == 0f, "Invalid orbit drew a night sky");
Check(Frame(midnight)[1].Colors == full[1].Colors, "Moon colors uploaded every frame");
int previousWrites = Material.ColorWrites;
Frame(midnight);
Check(Material.ColorWrites == previousWrites, "Steady moon and stars rewrote their materials");
Assets.Scripts.CameraController.IsUnderWater = true;
var crossing = Frame(midnight, immersion: 0.5f);
Check(Material.ColorWrites == previousWrites + 2, "Waterline changed without updating both sky materials");
Check(crossing[0].Opacity == 0.5f && crossing[1].Opacity == 0.5f &&
    crossing[2].Colors.Max(c => c.a) > 0 && crossing[2].Colors.Max(c => c.a) < full[2].Colors.Max(c => c.a),
    "Stars, moon and night haze must fade through the moving waterline");
Assets.Scripts.CameraController.IsUnderWater = false;
Check(Frame(midnight, immersion: 1f).Length == 2, "Stars visible underwater");
Check(clouds.ReflectedSky == null, "Reflections should disappear underwater");
for (int date = -7; date <= 17; date++)
{
    TideMoon.SetNight(date);
    int phase = (date + 7) % 8;
    float fraction = 0.5f + 0.5f * MathF.Cos(phase * MathF.PI / 4);
    var draw = Frame(midnight);
    Check(TideMoon.Phase == phase && MathF.Abs(TideMoon.Fraction - fraction) < 0.00001f,
        "Incorrect phase after a time jump");
    Check(draw[1].Colors[^1].a == (byte)MathF.Round(255 * fraction), "Halo independent of phase");
    var reflection = new TideOceanReflection(midnight, 1);
    Check(MathF.Abs(reflection.Strength - 0.6f * fraction) < 0.0001f && reflection.Bearing.y > 0.99f &&
        new TideOceanReflection(midnight, 0).Strength == 0, "Moon reflection mismatch");
    int lit = 0, pixels = 0, balance = 0;
    for (int y = -99; y <= 99; y++)
    for (int x = -99; x <= 99; x++)
    {
        float r2 = (x*x + y*y) / 10000f;
        if (r2 >= 1f) continue;
        pixels++;
        if (TideMoon.Shade(x / 100f, MathF.Sqrt(1f - r2)).r < 0.37f) continue;
        lit++;
        balance += Math.Sign(x);
    }
    Check(MathF.Abs((float)lit / pixels - fraction) < 0.006f, "Wrong illuminated disc area");
    Check(Math.Sign(balance) == (phase == 0 || phase == 4 ? 0 : phase < 4 ? -1 : 1),
        "Waxing and waning should illuminate opposite sides");
    if (phase == 4)
        Check(draw[^2].Colors[0].b < full[^2].Colors[0].b && draw[^1].Colors[0].b < full[^1].Colors[0].b,
            "Cloud decks need to catch the moonlight");
}
QualitySettings.activeColorSpace = ColorSpace.Gamma;
Check(Frame(midnight)[1].Colors[0].r >= full[1].Colors[0].r, "Wrong moon gamma conversion");
var gamma = Frame(sunsetSun);
Check(gamma[0].Colors[skySet].g > sunset[0].Colors[skySet].g &&
    gamma[0].Colors[skySet].a == sunset[0].Colors[skySet].a, "Gamma conversion should preserve opacity");
QualitySettings.activeColorSpace = ColorSpace.Linear;

TideRainVisuals.IsWet = true;
var firstRain = Frame(sunsetSun);
for (int i = 0; i < 55; i++) Frame(sunsetSun);
var rain = Frame(sunsetSun);
Check(Frame(midnight)[0].Opacity < 0.30f && Frame(midnight)[1].Opacity < 0.30f,
    "The star field and moon should dim during rain");
Check(clouds.SurfaceStarlight is > 0f and < 0.30f, "Rain did not dim the reflected sky");
Check(rain[2].Transform.Position.y < firstRain[2].Transform.Position.y &&
    firstRain[2].Transform.Position.y < sunset[2].Transform.Position.y, "Rain must lower the banks gradually");
Check(rain[0].Colors[skySet].a < sunset[0].Colors[skySet].a * 0.33f &&
    rain[3].Colors[setting].a < sunset[3].Colors[setting].a * 0.40f, "Rain should attenuate both glow and rims");
var flash = Frame(sunsetSun, flash: 0.85f);
Check(flash[2].Colors[0].r > rain[2].Colors[0].r + 50 && flash[1].Colors[0].r > rain[1].Colors[0].r + 20,
    "Lightning must still illuminate both decks");
Check(Frame(sunsetSun)[2].Colors[0] == rain[2].Colors[0], "Flash left the wrong cloud tint");
view.transform.position = new Vector3(130f, 830f, 80f);
var climb = Frame(sunsetSun).Where(d => d.Queue >= 2951).ToArray();
Check(climb[0].Colors[skySet].a < rain[0].Colors[skySet].a && climb[2].Colors[0].a < rain[2].Colors[0].a,
    "Sunset glow and clouds should fade on ascent");
foreach (Vector3 sun in new[] { Vector3.up, sunsetSun, midnight })
{
    var ascent = new Dictionary<int, (float stars, float moon, byte below)>();
    float previous = 0f;
    foreach (int altitude in Enumerable.Range(0, 151).Select(i => 720 + 2 * i))
    {
        view.transform.position = new Vector3(130f, altitude, 80f);
        var draws = Frame(sun);
        var stars = draws.SingleOrDefault(d => d.Queue == 2948);
        var moon = draws.SingleOrDefault(d => d.Queue == 2949);
        if (stars != null) Check(stars.Indices.Min() == (stars.Colors[0].a == 0 ? 32 * 129 : 0),
            "Lower hemisphere missing or drawn while transparent on ascent");
        float opacity = stars?.Opacity ?? 0f;
        float lower = opacity * (stars?.Colors[0].a ?? 0) / 255f;
        Check(lower >= previous - 0.004f && lower - previous < 0.018f, "Abrupt change during ascent");
        previous = lower;
        if (altitude >= 960)
            Check(draws.Length == 2 && opacity == 1f && moon?.Opacity == 1f && stars.Colors.All(c => c.a == 255),
                "Surface weather or native stars visible at the skybox swap");
        ascent.Add(altitude, (opacity, moon?.Opacity ?? 0f, stars?.Colors[0].a ?? 0));
    }
    foreach (int altitude in ascent.Keys.Reverse())
    {
        view.transform.position = new Vector3(130f, altitude, 80f);
        var draws = Frame(sun);
        var stars = draws.SingleOrDefault(d => d.Queue == 2948);
        var moon = draws.SingleOrDefault(d => d.Queue == 2949);
        if (stars != null) Check(stars.Indices.Min() == (stars.Colors[0].a == 0 ? 32 * 129 : 0),
            "Lower hemisphere missing or drawn while transparent on reentry");
        Check(ascent[altitude] == (stars?.Opacity ?? 0f, moon?.Opacity ?? 0f, stars?.Colors[0].a ?? 0),
            "Ascent and reentry disagree at the same altitude");
    }
}
view.transform.position = new Vector3(130f, 20f, 80f);
view.orthographic = true;
Check(Frame(sunsetSun).Length == 0, "Surface sky visible to orthographic cameras");
view.orthographic = false;
Check(Frame(sunsetSun, layer: -1).Length == 0, "Surface sky visible without a world layer");
TideDawnStorm.IsActive = true;
for (int i = 0; i < 25; i++) Frame(sunsetSun);
Check(Frame(sunsetSun).Length == 2, "Full gale should suppress glow and rims");
Check(Frame(midnight).Length == 2, "Gale should hide stars and moon");
Check(clouds.ReflectedSky == null, "Gales should hide reflected stars");

clouds.Dispose();
Check(UnityEngine.Object.Destroyed.Count == 17 && UnityEngine.Object.Destroyed.Distinct().Count() == 17,
    "Release all sky, moon and cloud resources");

// Direct load in orbit with no surface frames. A gale below the camera must
// have no effect on visibility or the saved moon phase in either hemisphere.
view.transform.position = new Vector3(-500f, 1800f, 750f);
view.farClipPlane = 25000f;
// The game sets a 1 cm near plane. Rounding the perspective coefficients
// to float before converting depth to [0,1] shortens the actual view range.
// The centre ray is the first one to lose the dome during the orbital climb.
float safeFraction = 1f;
for (float far = 2500; far <= 25000; far += 25)
{
    const float near = .01f;
    float coefficient = MathF.Max((far + near) / (far - near), (far + near) * (1f / (far - near)));
    safeFraction = MathF.Min(safeFraction, 2f * near / (far - near) / (coefficient - 1f));
}
clouds = new TideSkyClouds();
int moonLoads = ImageConversion.MoonLoads;
TideAsteroidView.IsReady = true;
Check(Frame(midnight).Length == 1 && ImageConversion.MoonLoads == moonLoads,
    "Loading directly beside the lunar globe decoded the surface Moon");
TideAsteroidView.IsReady = false;
for (int date = 1; date <= 9; date++)
{
    TideMoon.SetNight(date);
    var orbit = Frame(Vector3.up, flash: 1f);
    Check(orbit.Select(d => d.Queue).SequenceEqual(new[] {2948, 2949}) &&
        orbit.All(d => d.Opacity == 1f && d.Camera == view && !d.Shadows && d.Layer == 7),
        "Expected one star field and one moon behind Gargantua in local daylight");
    var stars = orbit[0];
    var moon = orbit[1];
    float skyRatio = stars.Transform.Scale.x / view.farClipPlane;
    var moonOffset = moon.Transform.Position + view.transform.position * -1f;
    float moonDistance = MathF.Sqrt(moonOffset.sqrMagnitude);
    float moonExtent = MathF.Sqrt(moonDistance * moonDistance +
        moon.Points.Max(p => p.sqrMagnitude) * moon.Transform.Scale.x * moon.Transform.Scale.x);
    Check(skyRatio < safeFraction && moonExtent < stars.Transform.Scale.x,
        "The orbital star field and lunar halo must stay within the rounded far plane");
    Check(stars.Transform.Position == view.transform.position && skyRatio > 0.85f && stars.Colors.All(c => c.a == 255) &&
        stars.Points.Min(v => v.y) == -1f && stars.Points.Max(v => v.y) == 1f &&
        stars.Points.Zip(stars.Uvs).All(p => MathF.Abs(p.First.y - MathF.Sin((p.Second.y - 0.5f) * MathF.PI)) < 1e-6f),
        "The custom sky must cover the orbital skybox at all latitudes inside the far plane");
    Check(MathF.Abs(moon.Transform.Scale.x / moonDistance - 0.145f) < 0.00001f &&
        Vector3.Dot(moonOffset.normalized, TideMoon.Direction(Vector3.up)) > 0.99999f &&
        moon.Transform.Position.y < view.transform.position.y && moon.Colors[^1].a == (byte)MathF.Round(255f * TideMoon.Fraction),
        "Local noon should put the phased moon below the surface horizon where the planet can occlude it");
    var night = Frame(midnight);
    Check(night.Length == 2 && night[0].Points == stars.Points && night[0].Colors == stars.Colors &&
        night[1].Colors == moon.Colors && night[1].Transform.Position.y > view.transform.position.y,
        "Orbital night changed the sky geometry or re-uploaded lunar shading");
}
Check(Frame(default).Length == 1, "A missing solar direction should defer the moon without losing the stars");
Check(ImageConversion.MoonLoads == moonLoads + 1, "Missing or repeatedly decoded the surface Moon");
TideAsteroidView.IsReady = true;
Check(Frame(midnight).Length == 1, "Second sky Moon on direct load in orbit before the clock syncs");
view.transform.position = new Vector3(1f, 1720f, 1f);
var halfMoon = Frame(midnight).Single(d => d.Queue == 2949);
var bearing = TideLunarProjection.OrbitalCenter - view.transform.position;
var aligned = halfMoon.Transform.Position - view.transform.position;
Check(halfMoon.Opacity == 1f && halfMoon.Colors[^1].a == 128 &&
    Vector3.Dot(bearing.normalized, aligned.normalized) > 0.99999f &&
    MathF.Abs(halfMoon.Transform.Scale.x * 0.62f / MathF.Sqrt(aligned.sqrMagnitude) -
        320f / MathF.Sqrt(bearing.sqrMagnitude - 320f*320f)) < 0.00001f,
    "Sky disc must stay opaque and meet the globe at its actual angular size during ascent");
TideAsteroidView.IsReady = false;
Check(nativeStars.forceRenderingOff, "Native star mesh visible from orbit");
clouds.Dispose();
Check(!nativeStars.forceRenderingOff && alreadyHidden.forceRenderingOff,
    "Interrupted render failed to restore only the native stars it hid");
CloudShadowChecks.Run(Check);
TideMoon.Track(1, 300, 1200, Vector3.up);
Check(TideMoon.Eclipse == 0 && TideMoon.Direction(Vector3.up).y < -0.99f, "Full moon opposition");
TideMoon.Track(6, 900, 1200, Vector3.up);
Check(TideMoon.Eclipse > 0.98f && TideMoon.Direction(Vector3.up).y > 0.99f, "New moon eclipse");
float orbitAtEclipse = TideMoon.OrbitAngle;
TideMoon.Track(14, 900, 1200, Vector3.up);
Check(TideMoon.OrbitAngle == orbitAtEclipse && TideMoon.Approach(1400f) == 0 && TideMoon.Approach(1800f) == 1,
    "Eight-day orbit or distant disc handover");
TideMoon.ResetOrbit();
Check(TideMoon.Eclipse == 0, "Eclipse leaked past world exit");
foreach (int seed in new[] { -120, 0, 1, 4567, int.MaxValue })
for (int i = 1; i <= 50; ++i)
{
    double start = TideSpaceWeather.Start(i, seed);
    double gap = TideSpaceWeather.Start(i + 1, seed) - start;
    Check(gap >= 2.99999 && gap <= 5.00001, "Solar storm date");
    TideSpaceWeather.Update(start * 1200 - 20, 1200, seed);
    Check(TideSpaceWeather.Forecast == 20 && TideSpaceWeather.Remaining == 0 && TideSpaceWeather.LunarYield == 1, "Solar warning");
    TideSpaceWeather.Update(start * 1200 + 45, 1200, seed);
    Check(TideSpaceWeather.Remaining == 45 && Math.Abs(TideSpaceWeather.LunarYield - 0.2f) < 0.001f, "Mid-event solar yield");
    TideSpaceWeather.Update(start * 1200 + 91, 1200, seed);
    Check(TideSpaceWeather.Remaining == 0 && TideSpaceWeather.LunarYield == 1, "Solar recovery");
}
// Both decks cross texture seams while the camera walks and bobs. Track the
// texture coordinates at the eye even when UVs are reused between frames.
Assets.Scripts.WorldManager.Seed = 0;
TideDawnStorm.IsActive = TideRainVisuals.IsWet = false;
OrbitalSimulation.WorldSun = null;
view.farClipPlane = 2500f;
using (var drift = new TideSkyClouds())
{
    static bool Matches(float delta) => MathF.Abs(delta - MathF.Round(delta)) < 0.000003f;
    Mesh.UvUploads = 0;
    for (int i = 0; i < 120; ++i)
    {
        Time.time = i / 60f;
        Vector3 eye = view.transform.position = new(0.08f + i * 0.04f, 16f + MathF.Sin(i) * 0.04f, 1927.01f - i * 0.03f);
        Graphics.Calls.Clear();
        drift.Draw(view, 7, i == 0 ? Vector3.up : sunsetSun, default, 0, 0);
        view.Finish();
        var low = Graphics.Calls.Single(d => d.Queue == 2982);
        var high = Graphics.Calls.Single(d => d.Queue == 2981);
        const float speed = 12f * 1.34f;
        var l = low.Transform.Position;
        var h = high.Transform.Position;
        Check(Matches(low.Uvs[0].x - (l.x - speed * Time.time) / 2800f) &&
              Matches(low.Uvs[0].y - l.z / 2800f), "Lower deck motion stepped or slipped");
        Check(Matches(high.Uvs[0].x - (h.z - speed * 0.21f * 1.31f * Time.time) / 4100f + 0.47f) &&
              Matches(high.Uvs[0].y - (-h.x + speed * 1.31f * Time.time) / 4100f), "Cirrus motion stepped or slipped");
        Check(MathF.Abs(l.x - eye.x) < 0.85f && MathF.Abs(h.z - eye.z) < 1.24f, "Deck jumped across a UV seam");
        if (i == 0) Check(Mesh.UvUploads == 2, "Hidden rim uploaded UVs");
        else
        {
            var rim = Graphics.Calls.Single(d => d.Queue == 2983);
            Check(rim.Transform == low.Transform && rim.Uvs.SequenceEqual(low.Uvs), "Rim lagged behind its bank");
        }
    }
}
using (var globe = new TideLunarGlobe())
{
    var center = TideLunarProjection.OrbitalCenter;
    const float radius = TideLunarProjection.GlobeRadius;
    view.transform.position = new(1f, 1700f, 1f);
    void Show(float opacity, bool visible)
    {
        Graphics.Calls.Clear();
        GeometryUtility.InView = visible;
        globe.Draw(view, 7, center, radius, Vector3.up, true, opacity);
        Check(Graphics.Calls.Count == (visible ? opacity == 1f ? 2 : 1 : 0), "Wrong number of lunar passes");
    }
    Show(.5f, false);
    Check(GeometryUtility.LastBounds == new Bounds(center, Vector3.one * (2f * radius)), "Wrong globe culling bounds");
    Show(.5f, true);
    var facing = Graphics.Calls.Single();
    Show(.7f, true);
    Check(Graphics.Calls[0].Indices == facing.Indices && Graphics.Calls[0].Opacity == .7f,
        "A stationary view rebuilt the visible lunar hemisphere or froze the fade");
    view.transform.position = center + new Vector3(0, 0, 5 * radius);
    Show(.5f, false);
    Show(.5f, true);
    Check(!Graphics.Calls[0].Indices.SequenceEqual(facing.Indices) && Graphics.Calls[0].Colors != facing.Colors,
        "Stale visible faces or lighting when looking back at the Moon");
    Show(1f, true);
    int fullSphere = Graphics.Calls[0].Indices.Length;
    Check(fullSphere > facing.Indices.Length, "Missing depth surface after reaching orbit");
    Show(.5f, true);
    Check(Graphics.Calls[0].Indices.Length < fullSphere, "Reentry reused the opaque sphere");
}
ComputeSkyChecks.Run(Check);
Console.WriteLine($"PASS {passed} sky and cloud checks.");
