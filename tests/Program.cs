using System;
using MillersTide;

const double period = 1200d;
const double firstSunset = period - TideSchedule.NightStartSeconds;
const double secondSunset = firstSunset + period;
double halfPass = TideSchedule.PassageSeconds / 2d;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void SpendRemaining(TideRodStormBudget storm, long grid, int count)
{
    for (int i = 0; i < count; i++)
        Check(storm.TrySpend(grid), $"Grid {grid} lost power credit {i+1} of {count}.");
    Check(!storm.TrySpend(grid), $"Grid {grid} exceeded its power allowance.");
}

var rodStorm = new TideRodStormBudget();
Check(!rodStorm.TrySpend(100), "A rod cannot produce power before a storm starts.");
rodStorm.Observe(100f);
for (int rod = 1; rod <= 20; rod++)
    rodStorm.Register(100, rod);
rodStorm.Register(200, 21);
Check(!rodStorm.TrySpend(0) && rodStorm.Capture(100f) == null, "Unwired rods produce no power or save data.");
SpendRemaining(rodStorm, 100, 5);
for (int rod = 1; rod <= 20; rod++)
{
    rodStorm.Register(100, rod);
    Check(!rodStorm.TrySpend(100), "Twenty rods share exactly five powered hits.");
}
Check(rodStorm.TrySpend(200), "An independent grid may still harvest lightning.");
rodStorm.Register(0, 1);
rodStorm.Register(0, 21);
Check(!rodStorm.TrySpend(0) && rodStorm.CanSpend(200), "Unwired rods do not bridge independent grids.");

var resumedStorm = new TideRodStormBudget();
resumedStorm.Restore(rodStorm.Capture(100f));
Check(!resumedStorm.CanSpend(100), "A restored budget needs the new simulation clock.");
resumedStorm.Observe(20f);
Check(!resumedStorm.TrySpend(100), "The counts survive reloading during rain.");
resumedStorm.Register(101, 20);
Check(!resumedStorm.CanSpend(101), "Rewiring a previously unstruck rod cannot reopen a spent grid.");
resumedStorm.Register(200, 22);
resumedStorm.Register(201, 21);
Check(resumedStorm.TrySpend(201), "A split grid keeps its remaining allowance.");
SpendRemaining(resumedStorm, 200, 3);
Check(!resumedStorm.CanSpend(201), "Split networks cannot duplicate the allowance.");

resumedStorm.Register(300, 30);
resumedStorm.Register(400, 40);
Check(resumedStorm.TrySpend(300) && resumedStorm.TrySpend(400), "Independent grids each take one strike.");
resumedStorm.Register(300, 40);
resumedStorm.Register(300, 40);
SpendRemaining(resumedStorm, 300, 3);
Check(!resumedStorm.CanSpend(400), "Merged grids combine histories exactly once.");
resumedStorm.Observe(200f);
Check(resumedStorm.Capture(200f) == null && resumedStorm.Capture(20f) == null,
    "The next storm starts with a fresh strike budget.");
SpendRemaining(resumedStorm, 100, 5);

for (int oldCount = 1; oldCount <= 5; oldCount++)
{
    resumedStorm.Restore(oldCount.ToString());
    resumedStorm.Observe(30f);
    SpendRemaining(resumedStorm, 100, 5 - oldCount);
}
resumedStorm.Restore("1");
resumedStorm.Observe(30f);
resumedStorm.Register(100, 1);
resumedStorm.Register(200, 2);
Check(resumedStorm.TrySpend(100) && resumedStorm.TrySpend(200), "Partial legacy credit is shared once.");
resumedStorm.Restore(resumedStorm.Capture(30f));
resumedStorm.Observe(33f);
resumedStorm.Register(100, 2);
SpendRemaining(resumedStorm, 100, 2);
SpendRemaining(resumedStorm, 300, 4);

foreach (string invalid in new[] { null, "v2:bad?", "v2:AAAB", "v2:AAECAAE=", "v2:////",
    new string('a', TideRodStormBudget.MaximumSnapshotLength + 1) })
{
    resumedStorm.Restore(invalid);
    resumedStorm.Observe(34f);
    Check(resumedStorm.Capture(34f) == null, "Invalid storm records cannot partially populate a budget.");
}

for (long id = 1; id <= 4096; id++)
    Check(resumedStorm.TrySpend(id), "Record each independent storm allowance within the save limit.");
string fullStorm = resumedStorm.Capture(34f);
Check(fullStorm.Length <= TideRodStormBudget.MaximumSnapshotLength && !fullStorm.Contains("?>"),
    "Even the largest snapshot fits safely in its XML marker.");
resumedStorm.Restore(fullStorm);
resumedStorm.Observe(40f);
Check(!resumedStorm.CanSpend(4097), "A full snapshot refuses untracked IDs.");
SpendRemaining(resumedStorm, 4096, 4);

TideSchedule.Frame FrameAt(double elapsed)
{
    long nextPass = (long)Math.Floor((elapsed - firstSunset) / period) + 1L;
    double nextSunset = firstSunset + nextPass * period;
    return TideSchedule.AtSunsets(elapsed, elapsed - (nextSunset - period), nextSunset - elapsed, nextPass);
}

float TestElevation(double phase) => (float)Math.Sin(phase * 2d * Math.PI / period);
Check(TideSchedule.TryFindHorizon(TestElevation, 1d, 10d, rising: false, out double dusk) &&
    Math.Abs(dusk - 600d) < 0.001d, "Find the falling horizon, not solar noon or the rising horizon.");
Check(TideSchedule.TryFindHorizon(TestElevation, 601d, -10d, rising: true, out double previousDusk) &&
    Math.Abs(previousDusk - dusk) < 0.001d, "Reconstruct the same sunset after loading during the wave.");
Check(TideSchedule.TryFindHorizon(TestElevation, 1d, -10d, rising: false, out double retrogradeDusk) &&
    Math.Abs(retrogradeDusk) < 0.001d, "Find the setting sun for a signed orbital clock.");
Check(!TideSchedule.TryFindHorizon(_ => 1f, 0d, 10d, rising: false, out _), "A sun that never sets has no wave.");

var firstApproaching = FrameAt(firstSunset - halfPass - 0.1d);
var firstCrossing = FrameAt(firstSunset - halfPass + 0.1d);
Check(!firstApproaching.Active && firstCrossing.Active, "The crest starts from the map edge shortly before dusk.");
Check(firstApproaching.WaveVisible && firstApproaching.VisualFront < -TideSchedule.HalfReach,
    "Render the approaching crest off the map before land can be hit.");
Check(TideSchedule.TryGetContinuousSweepEnd(firstApproaching, firstCrossing, out double end) && end > 0d,
    "The continuous sweep crosses the map edge.");

var beforeDusk = FrameAt(firstSunset - 0.1d);
var center = FrameAt(firstSunset);
var afterDusk = FrameAt(firstSunset + 0.1d);
Check(center.Front == 0 && TideSchedule.SecondsSinceCrest(center, 0f) == 0d, "The crest reaches the landing shelf at dusk.");
Check(TideSchedule.TryGetContinuousSweepEnd(beforeDusk, afterDusk, out _), "The sweep remains continuous across sunset.");
Check(TideSchedule.SecondsToNextCrest(center, 200f) > 0d, "Points ahead still show the approaching crest.");
Check(TideSchedule.SecondsToNextCrest(center, -200f) > period - 10d, "Points behind show tomorrow's crest.");

TideWaveCountdown Timer(double secondsToDusk, float x = 0, bool ready = true) =>
    TideWaveCountdown.At(FrameAt(firstSunset - secondsToDusk), x, ready);
var syncing = Timer(5, ready: false);
Check(syncing.TimeText() == "--:--" && !syncing.Warning && syncing.RedIntensity(1.5) == 0f,
    "Joining players never see a guessed ETA or warning.");
Check(Timer(90).TimeText() == "01:30" && !Timer(90).Warning && Timer(90).RedIntensity(1.5) == 0f &&
    Timer(90.01).RedIntensity(1.5) == 0f && Timer(89.99).Warning && Timer(89.99).RedIntensity(1.5) is > 0f and < 0.02f,
    "The warning fades in strictly under 90 real seconds.");
var warning = Timer(89);
Check(warning.Caption == "WAVE IN" && warning.TimeText() == "01:29" && Timer(0.01).TimeText() == "00:01",
    "Show full minutes and seconds, with no zero before arrival.");
Check(warning.RedIntensity(0) == 0.6f && warning.RedIntensity(1.5) == 1f &&
    warning.RedIntensity(3) == 0.6f && Timer(1).RedIntensity(1.5) == warning.RedIntensity(1.5),
    "A three-second pulse stays red at its lowest point and keeps its pace as the ETA changes.");
for (int sample = 1; sample <= 180; sample++)
    Check(Math.Abs(warning.RedIntensity(sample / 60d) - warning.RedIntensity((sample - 1) / 60d)) < 0.008f,
        "The red box fades smoothly between frames.");
Check(Timer(90, -460).TimeText() == "01:20" && Timer(90, -460).Warning &&
    Timer(90, 460).TimeText() == "01:40" && !Timer(90, 460).Warning &&
    TideWaveCountdown.At(FrameAt(secondSunset - 90), 460, true).Warning &&
    !TideWaveCountdown.At(FrameAt(secondSunset - 90), -460, true).Warning,
    "The warning follows the local crest on both eastbound and westbound passes.");
Check(Timer(0).TimeText() == "00:00" && Timer(-0.5).Phase == TideWaveCountdown.Stage.Crest &&
    !Timer(0).Warning && Timer(0).RedIntensity(0) == Timer(0).RedIntensity(1.5),
    "Crest contact holds zero and stops pulsing.");
var clearing = Timer(-2);
Check(clearing.Phase == TideWaveCountdown.Stage.Wake && clearing.TimeText() == "00:10" &&
    !clearing.Warning && clearing.RedIntensity(0) == clearing.RedIntensity(1.5) &&
    Timer(-TideSchedule.TailSeconds + 0.01).TimeText() == "00:01" &&
    Timer(-TideSchedule.TailSeconds - 0.01).Phase == TideWaveCountdown.Stage.Incoming &&
    Timer(-TideSchedule.TailSeconds - 0.01).RedIntensity(1.5) == 0f,
    "Keep the current wake in view until the tail clears, then show the next wave.");
Console.WriteLine("PASS dedicated wave clock, 90-second warning, gentle pulse, sync, local arrival and wake");

Check(TideWaveCountdown.FormatSeconds(500) == "08:20" && TideWaveCountdown.FormatSeconds(1) == "00:01",
    "The immunity clock shows minutes and seconds like the forecast.");
for (int width = 280; width <= 3840; width++)
{
    var pair = new TideCountdownLayout(width, forecast: true, immune: true);
    var single = new TideCountdownLayout(width, forecast: true, immune: false);
    var orbital = new TideCountdownLayout(width, forecast: false, immune: true);
    Check(pair.ImmunityX >= 10 && pair.ImmunityX + pair.TimerWidth + 8 <= pair.WaveX &&
        pair.WaveX + pair.TimerWidth <= width - 10 &&
        (pair.StatusY >= TideCountdownLayout.Top + TideCountdownLayout.Height + 8 ||
            (pair.ImmunityX + pair.TimerWidth + 8 <= pair.StatusX &&
             pair.StatusX + pair.StatusWidth + 8 <= pair.WaveX)), "Both timers fit without overlapping the forecast.");
    Check(single.WaveX + single.TimerWidth <= width - 10 &&
        (single.StatusY > TideCountdownLayout.Height || single.WaveX >= single.StatusX + single.StatusWidth + 8),
        "Regular forecast remains visible when immunity expires.");
    Check(orbital.ImmunityX * 2 + orbital.TimerWidth == width, "Personal timer stays centered without a surface HUD.");
}
Console.WriteLine("PASS personal immunity countdown and forecast layouts from 280 to 3840 pixels");

var tail = FrameAt(firstSunset + halfPass + 6d);
Check(tail.Active && tail.Front > TideSchedule.HalfReach, "The crest advances off the map while the longer tail clears.");
Check(!TideSchedule.WaveOverlaps(FrameAt(firstSunset - 2d), -4f, 4f), "Shelter windows can show the approach while the wave is outside.");
Check(TideSchedule.WaveOverlaps(FrameAt(firstSunset - 0.5d), -4f, 4f) &&
    TideSchedule.WaveOverlaps(FrameAt(firstSunset + 11d), -4f, 4f), "Clip the room interior while the leading edge or wake overlaps it.");
Check(!TideSchedule.WaveOverlaps(FrameAt(firstSunset + 13d), -4f, 4f), "Shelter windows can show the wave again after the full wake clears.");
var calm = FrameAt(firstSunset + halfPass + TideSchedule.TailSeconds + 0.1d);
Check(!calm.Active && !calm.WaveVisible, "Calm frames hide the crest.");
Check(!FrameAt(firstSunset + period / 2d).Active, "There is no extra wave between adjacent sunsets.");

var secondApproaching = FrameAt(secondSunset - halfPass - 0.1d);
var secondCrossing = FrameAt(secondSunset - halfPass + 0.1d);
Check(secondCrossing.Direction == -firstCrossing.Direction, "Successive nights reverse the wave direction.");
var approachingEastRoom = FrameAt(secondSunset + secondCrossing.Direction * 200d / 46d - 2d);
var crossingEastRoom = FrameAt(secondSunset + secondCrossing.Direction * 200d / 46d);
Check(!TideSchedule.WaveOverlaps(approachingEastRoom, 195f, 205f) &&
    TideSchedule.WaveOverlaps(crossingEastRoom, 195f, 205f), "East and west passes both respect an off-center room.");
Check(TideSchedule.DirectionOfNextCrest(beforeDusk, 0f) == center.Direction &&
    TideSchedule.DirectionOfNextCrest(afterDusk, 0f) == -center.Direction, "The HUD names the direction of the upcoming local crest.");
Check(TideSchedule.SourceBearing(firstCrossing.Direction) == 90 &&
    TideSchedule.SourceBearing(secondCrossing.Direction) == 270, "Wave source bearings use the player compass.");
Check(TideSchedule.CrestDepthFraction(TideSchedule.SeaLevel - 2f, TideSchedule.SeaLevel, TideSchedule.CrestHeight) == 1f &&
    TideSchedule.CrestDepthFraction(TideSchedule.SeaLevel + TideSchedule.CrestHeight / 2f, TideSchedule.SeaLevel,
        TideSchedule.CrestHeight) == 0.5f &&
    TideSchedule.CrestDepthFraction(TideSchedule.SeaLevel + TideSchedule.CrestHeight, TideSchedule.SeaLevel,
        TideSchedule.CrestHeight) == 0f, "The exposed pressure forecast and structure loads use the same crest depth.");
Check(TideSchedule.TryGetContinuousSweepEnd(secondApproaching, secondCrossing, out end) && end > 0d,
    "Begin a fresh sweep at the opposite side on the next night.");
Check(!TideSchedule.TryGetContinuousSweepEnd(center, firstCrossing, out _), "A clock rewind does not reapply damage.");
var staleSweep = new TideSchedule.Frame(58400d, 34, -882.872d, period);
var liveCrestBeforeDoor = new TideSchedule.Frame(58400.3d, 33, 49.25d, period);
var liveCrestAfterDoor = new TideSchedule.Frame(58400.6d, 33, 49.55d, period);
Check(TideSchedule.SweepClockRewound(staleSweep, liveCrestBeforeDoor) &&
    !TideSchedule.TryGetContinuousSweepEnd(staleSweep, liveCrestBeforeDoor, out _),
    "An outdated future-pass save must rebase the sweep to the live solar clock without replaying the skipped interval.");
Check(TideSchedule.TryGetContinuousSweepEnd(liveCrestBeforeDoor, liveCrestAfterDoor, out end) &&
    Math.Abs(end - liveCrestAfterDoor.PassedSeconds) < 0.001d &&
    liveCrestBeforeDoor.Front < -28f && liveCrestAfterDoor.Front > -28f,
    "After rebasing, the next elapsed interval reaches the saved exterior airlock on the westbound pass.");
Check(TideSchedule.SweepClockRewound(center, new TideSchedule.Frame(center.WorldSeconds + .3d, center.Pass,
    center.PassedSeconds - .61d, center.SunsetInterval)) &&
    TideSchedule.SweepClockRewound(center, new TideSchedule.Frame(center.WorldSeconds - .61d, center.Pass,
    center.PassedSeconds, center.SunsetInterval)), "A genuine phase or elapsed-time rewind in the same pass also rebases.");
Check(!TideSchedule.SweepClockRewound(center, new TideSchedule.Frame(center.WorldSeconds + .3d, center.Pass,
    center.PassedSeconds - .1d, center.SunsetInterval)) && !TideSchedule.SweepClockRewound(tail, calm),
    "Small solar jitter and a normal sunset transition do not restart a committed sweep.");
var forcedOrbit = new TideSchedule.Frame(beforeDusk.WorldSeconds + 0.25d, center.Pass,
    center.PassedSeconds + 5d, center.SunsetInterval);
Check(!TideSchedule.TryGetContinuousSweepEnd(beforeDusk, forcedOrbit, out _), "An orbital jump skips unseen impact.");
Check(TideSchedule.TryGetContinuousSweepEnd(center, FrameAt(firstSunset + 5.1d), out end) && Math.Abs(end - 55.1d) < 0.001d,
    "A real time hitch keeps the intervening contact eligible for bounded catch-up.");
Check(TideSchedule.TryGetContinuousSweepEnd(tail, calm, out end) && Math.Abs(end - (TideSchedule.PassageSeconds + TideSchedule.TailSeconds)) < 0.001d,
    "Complete the previous wake if the clock crosses its exact end.");

Check(TideSchedule.TryGetElapsedTime(0.41894304193556309d, out double newSave)
    && !FrameAt(newSave).Active && !FrameAt(newSave).WaveVisible
    && firstSunset == 1130d && period - firstSunset > halfPass + TideSchedule.TailSeconds + 5d,
    "A new world begins after the entire wake clears, with 18m50s before the next center crest.");
Check(!TideSchedule.TryGetElapsedTime(double.NaN, out _), "Uninitialized elapsed time is ignored.");
Check(!TideSchedule.TryGetElapsedTime(-1d, out _), "A negative accumulator does not advance the tide.");

float ShakeAt(double elapsed, float east = 0f, float height = 21f, bool sheltered = false) =>
    TideSchedule.CameraShake(FrameAt(elapsed), east, height, sheltered);
Check(ShakeAt(firstSunset - 90d) == 0f, "Distant daylight has no shake.");
float faintApproach = ShakeAt(firstSunset - 20d);
float nearApproach = ShakeAt(firstSunset - 3d);
float crestShake = ShakeAt(firstSunset);
Check(faintApproach > 0f && nearApproach > faintApproach && crestShake > nearApproach,
    "Camera shake builds as the crest approaches.");
Check(ShakeAt(firstSunset + 0.8d) == crestShake, "Shake remains at peak within the leading surge.");
Check(ShakeAt(firstSunset + 7d) < crestShake && ShakeAt(firstSunset + 7d) > ShakeAt(firstSunset + 13d)
    && ShakeAt(firstSunset + 16d) == 0f, "Shake fades through the wave and disappears after the wake.");
Check(ShakeAt(firstSunset, height: TideSchedule.SeaLevel + TideSchedule.CrestHeight + 46f) == 0f,
    "Cameras clear above the crest do not shake.");
Check(ShakeAt(firstSunset, sheltered: true) < nearApproach, "Sealed shelter dampens the surge.");
Check(Math.Abs(ShakeAt(firstSunset, east: 300f) - ShakeAt(secondSunset, east: -300f)) < 0.0001f,
    "The same local approach has the same intensity in either wave direction.");
static TideAtmosphereUpgrade LegacyUpgrade(TideAtmosphereRevision source) =>
    new(source, TideAtmosphereRevision.ReducedAcid);
static TideAtmosphereUpgrade LowOxygenUpgrade(TideAtmosphereRevision source) =>
    new(source, TideAtmosphereRevision.LowOxygen);

const double savedGasMoles = 1_478_600_011.4306874d;
const double savedNitrogen = 1_174_000_015.258789d;
const double savedCarbonDioxide = 599_999.986588955d;
var originalGas = new TideAtmosphereQuantities(savedNitrogen, savedGasMoles - savedNitrogen - savedCarbonDioxide,
    0d, savedCarbonDioxide, 0d, 0d, 0d);
Check(TideAtmospherePreset.TryGetQuantities(savedGasMoles, originalGas,
    LegacyUpgrade(TideAtmosphereRevision.Original), out var migrated),
    "The original Miller's Tide outdoor mix is eligible for migration.");
Check(Math.Abs(migrated.Acid / savedGasMoles - 0.005d) < 1e-10d &&
    Math.Abs(migrated.Ozone / savedGasMoles - 0.0075d) < 1e-10d &&
    Math.Abs(migrated.CarbonDioxide / savedGasMoles - 0.03d) < 1e-10d &&
    Math.Abs(migrated.Pollutant / savedGasMoles - 0.01d) < 1e-10d &&
    Math.Abs(migrated.Oxygen / savedGasMoles - 0.10d) < 1e-10d &&
    Math.Abs(migrated.Steam / savedGasMoles - 0.02d) < 1e-10d,
    "The outdoor gases reach their requested percentages after loading the original mix.");
Check(Math.Abs(migrated.Total - savedGasMoles) < 1e-5d, "The nitrogen adjustment preserves global gas density.");

static TideAtmosphereQuantities Gas(double nitrogen, double carbonDioxide, double acid, double ozone, double pollutant) =>
    new(nitrogen, 10d, 2d, carbonDioxide, acid, ozone, pollutant);

Check(TideAtmospherePreset.TryGetQuantities(100d, Gas(72d, 0.4d, 0.5d, 0.7d, 0.2d),
    LegacyUpgrade(TideAtmosphereRevision.LegacyGases), out var revised) && Math.Abs(revised.Nitrogen - 71.4d) < 1e-10d &&
    revised.CarbonDioxide == 0.4d && revised.Acid == 0.25d && revised.Ozone == 0.75d && revised.Pollutant == 1d,
    "The first revision retains CO2 and applies the pollutant, ozone, and acid updates.");
Check(TideAtmospherePreset.TryGetQuantities(100d, Gas(72d, 4d, 1d, 1.5d, 2d),
    LegacyUpgrade(TideAtmosphereRevision.Original), out var enriched) && enriched.Nitrogen == 73.25d && enriched.CarbonDioxide == 4d &&
    enriched.Acid == 0.5d && enriched.Ozone == 0.75d && enriched.Pollutant == 2d,
    "The unversioned migration halves acid after applying the legacy floor and preserves excess CO2 and pollutant.");
Check(TideAtmospherePreset.TryGetQuantities(100d, Gas(72d, 4d, 2.6d, 0.75d, 1d),
    LegacyUpgrade(TideAtmosphereRevision.Original), out var acidRich) && Math.Abs(acidRich.Acid - 1.3d) < 1e-10d,
    "The unversioned migration halves a saved amount already above the original baseline.");
Check(TideAtmospherePreset.TryGetQuantities(100d, Gas(72d, 4d, 0.5d, 1.5d, 0.2d),
    LegacyUpgrade(TideAtmosphereRevision.Pollutant), out var ozoneAndAcid) && ozoneAndAcid.Nitrogen == 73d &&
    ozoneAndAcid.CarbonDioxide == 4d && ozoneAndAcid.Acid == 0.25d && ozoneAndAcid.Ozone == 0.75d && ozoneAndAcid.Pollutant == 0.2d,
    "The second revision balances removed ozone and acid with nitrogen.");
Check(TideAtmospherePreset.TryGetQuantities(100d, Gas(72d, 4d, 0.5d, 1.5d, 0.25d),
    LegacyUpgrade(TideAtmosphereRevision.LegacyGases), out var netZero) && netZero.Nitrogen == 72.25d && netZero.Acid == 0.25d &&
    netZero.Ozone == 0.75d && netZero.Pollutant == 1d,
    "Opposite ozone and pollutant changes cancel, leaving only the acid reduction to rebalance nitrogen.");
Check(TideAtmospherePreset.TryGetQuantities(100d, Gas(72d, 4d, 0.5d, 0.6d, 1d),
    LegacyUpgrade(TideAtmosphereRevision.Pollutant), out var lowOzoneCell, cachedCell: true) && lowOzoneCell.Nitrogen == 72.25d &&
    lowOzoneCell.Acid == 0.25d && lowOzoneCell.Ozone == 0.6d,
    "Cached exterior air can retain its depleted ozone while halving its actual acid.");
var previousOutdoor = new TideAtmosphereQuantities(217.7896d, 60.8d, 2.2d, 8.9376d, 2.9792d, 2.2344d, 2.9792d);
const double outdoorTotal = 297.92d;
Check(TideAtmospherePreset.TryGetQuantities(outdoorTotal, previousOutdoor, LegacyUpgrade(TideAtmosphereRevision.ReducedOzone),
    out var newOutdoor) && Math.Abs(newOutdoor.Nitrogen - 246.5288d) < 1e-10d &&
    Math.Abs(newOutdoor.Oxygen - 29.792d) < 1e-10d && Math.Abs(newOutdoor.Steam - 5.9584d) < 1e-10d &&
    Math.Abs(newOutdoor.Total - outdoorTotal) < 1e-10d && newOutdoor.CarbonDioxide == previousOutdoor.CarbonDioxide &&
    newOutdoor.Acid == previousOutdoor.Acid * 0.5d && newOutdoor.Ozone == previousOutdoor.Ozone && newOutdoor.Pollutant == previousOutdoor.Pollutant,
    "The older outdoor mix reaches 10% oxygen and 2% steam and balances the acid reduction.");
var changedOutdoor = new TideAtmosphereQuantities(72d, 18d, 1d, 4d, 0.5d, 1.5d, 0.2d);
Check(TideAtmospherePreset.TryGetQuantities(changedOutdoor.Total, changedOutdoor, LegacyUpgrade(TideAtmosphereRevision.OxygenAndSteam),
    out var newerOutdoor) && newerOutdoor.Acid == 0.25d && newerOutdoor.Nitrogen == 72.25d &&
    newerOutdoor.Total == changedOutdoor.Total && newerOutdoor.Oxygen == changedOutdoor.Oxygen &&
    newerOutdoor.Steam == changedOutdoor.Steam && newerOutdoor.CarbonDioxide == changedOutdoor.CarbonDioxide &&
    newerOutdoor.Ozone == changedOutdoor.Ozone && newerOutdoor.Pollutant == changedOutdoor.Pollutant,
    "The previous revision halves only actual acid and preserves total moles and all other gases except carrier nitrogen.");
Check(TideAtmospherePreset.TryGetQuantities(100d, changedOutdoor, LowOxygenUpgrade(TideAtmosphereRevision.Current), out var alreadyMigrated) &&
    alreadyMigrated.Nitrogen == 72d && alreadyMigrated.Oxygen == 18d && alreadyMigrated.Steam == 1d &&
    alreadyMigrated.Acid == 0.5d && alreadyMigrated.Ozone == 1.5d && alreadyMigrated.Pollutant == 0.2d,
    "The latest revision leaves later changes to the mix alone.");
Check(!TideAtmospherePreset.TryGetQuantities(100d, Gas(0.3d, 0d, 0d, 0d, 0d), LegacyUpgrade(TideAtmosphereRevision.LegacyGases), out _),
    "An unusual atmosphere with insufficient nitrogen cannot acquire negative quantities.");
var condensedAir = new TideAtmosphereQuantities(217.7896d, 60.8d, 0d, 8.9376d, 0d, 2.2344d, 2.9792d);
var mixedSteam = new TideAtmosphereQuantities(217.7896d, 60.8d, 4d, 8.9376d, 2.9792d, 2.2344d, 2.9792d);
Check(TideAtmospherePreset.IsAmbientCell(previousOutdoor.Total, previousOutdoor, outdoorTotal, previousOutdoor) &&
    TideAtmospherePreset.IsAmbientCell(condensedAir.Total, condensedAir, outdoorTotal, previousOutdoor),
    "Outdoor cells match the old ambient mix after native steam or acid condensation.");
Check(TideAtmospherePreset.TryGetQuantities(condensedAir.Total, condensedAir, LegacyUpgrade(TideAtmosphereRevision.OxygenAndSteam),
    out var noAcid, cachedCell: true) && noAcid.Acid == 0d && noAcid.Total == condensedAir.Total,
    "A depleted outdoor cell keeps its zero acid concentration rather than receiving more acid.");
Check(!TideAtmospherePreset.IsAmbientCell(mixedSteam.Total, mixedSteam, outdoorTotal, previousOutdoor) &&
    !TideAtmospherePreset.IsAmbientCell(previousOutdoor.Total + 1.2d, previousOutdoor, outdoorTotal, previousOutdoor) &&
    !TideAtmospherePreset.IsAmbientCell(changedOutdoor.Total, changedOutdoor, outdoorTotal, previousOutdoor),
    "Steam plumes, foreign gases and edited gas mixtures keep their saved composition.");

var optIn = LowOxygenUpgrade(TideAtmosphereRevision.ReducedAcid);
Check(optIn.Needed && !optIn.ReduceAcid && optIn.LowerOxygen &&
    TideAtmospherePreset.TryGetQuantities(outdoorTotal, newOutdoor, optIn, out var converted) &&
    Math.Abs(converted.Nitrogen - 275.72496d) < 1e-10d && Math.Abs(converted.Oxygen - 5.9584d) < 1e-10d &&
    Math.Abs(converted.Steam - 0.59584d) < 1e-10d && Math.Abs(converted.Total - outdoorTotal) < 1e-10d &&
    converted.Acid == newOutdoor.Acid && converted.CarbonDioxide == newOutdoor.CarbonDioxide &&
    converted.Ozone == newOutdoor.Ozone && converted.Pollutant == newOutdoor.Pollutant,
    "Opting in exchanges only oxygen and steam for nitrogen at the original outdoor pressure.");
Check(TideAtmospherePreset.TryGetQuantities(savedGasMoles, originalGas, LowOxygenUpgrade(TideAtmosphereRevision.Original),
    out var direct) && Math.Abs(direct.Oxygen / savedGasMoles - 0.02d) < 1e-10d &&
    Math.Abs(direct.Steam / savedGasMoles - 0.002d) < 1e-10d && direct.Acid == migrated.Acid &&
    Math.Abs(direct.Total - savedGasMoles) < 1e-5d,
    "Even unmarked saves can opt in without a second pass over their gas reservoirs.");
Check(TideAtmospherePreset.TryGetQuantities(condensedAir.Total, condensedAir, optIn, out var dry, cachedCell: true) &&
    dry.Steam == 0d && dry.Acid == 0d && Math.Abs(dry.Total - condensedAir.Total) < 1e-10d,
    "Cached outdoor cells retain locally depleted steam and acid after conversion.");
Check(!TideAtmospherePreset.IsAmbientCell(changedOutdoor.Total, changedOutdoor, outdoorTotal, newOutdoor) &&
    !TideAtmospherePreset.IsAmbientCell(100d, new(0d, 100d, 0d, 0d, 0d, 0d, 0d), outdoorTotal, newOutdoor),
    "Player-mixed cells and oxygen stores cannot match the previous ambient mix.");

for (int phase = 0; phase < 8; phase++)
{
    long pass = phase - 23;
    float pull = phase % 4 == 0 ? 1f : phase % 4 == 2 ? 0f : 0.5f;
    var approach = new TideSchedule.Frame(1000d, pass, -1d, period);
    TideSchedule.SetMoonDate(approach, phase);
    Check(TideSchedule.MoonPhase(pass) == phase && TideSchedule.HeightForPass(pass) == 150f + 60f * pull &&
        TideSchedule.PressureForPass(pass) == 270f + 90f * pull, "Lunar phase, forecast and physical load agree.");
    foreach (float x in new[] { -2200f, 0f, 2200f })
    {
        double local = -TideSchedule.SecondsSinceCrest(new TideSchedule.Frame(1000d, pass, 0d, period), x);
        float At(double offset) => TideSchedule.SeaLevelAt(new TideSchedule.Frame(1000d, pass, local + offset, period), x);
        float ebb = TideSchedule.SeaLevel - (1.5f + 2f * pull);
        Check(At(-101) == 18 && At(-100) == 18 && At(-60) > ebb && At(-60) < 18 &&
              At(-20) == ebb && At(-5) == ebb && At(-2) > ebb && At(-2) < 18 &&
              At(0) == 18 && At(20) == 18, "Ocean withdrawal follows the local crest in either direction.");
    }
    var crossing = TideSchedule.AtSunsets(1051d, 0d, period, pass + 1);
    TideSchedule.SetMoonDate(crossing, phase + 1);
    Check(TideSchedule.MoonPhase(crossing.Pass) == phase, "Center sunset keeps the same tide during the pass.");
    var nextDay = TideSchedule.AtSunsets(1151d, 100d, period - 100d, pass + 1);
    TideSchedule.SetMoonDate(nextDay, phase + 1);
    Check(TideSchedule.MoonPhase(nextDay.Pass) == ((phase + 1) & 7), "The following sunset advances one phase.");
}
TideSchedule.SetOceanFrame(null);
Check(TideSchedule.SeaLevelAt(0) == 18 && TideSchedule.MoonPhase(0) == 0, "World exit clears the ocean state.");
Console.WriteLine("PASS all eight tide phases, lunar date rollover and local ocean withdrawal");
// Pass indices can be negative on Miller's retrograde orbit. Use the save's lunar epoch.
foreach (int seed in new[] { 0, 1, -1, 41871, int.MinValue })
{
    const long origin = -137;
    TideSchedule.SetMoonDate(new TideSchedule.Frame(0, origin, -10, period), 0, seed);
    int lastKing = 0, hits = 0;
    for (int night = 0; night < 2000; ++night)
    {
        long crossingId = origin + night;
        if (!TideSchedule.IsKingTide(crossingId)) continue;
        ++hits;
        Check((night - lastKing is 16 or 20 or 24) && night >= 20 &&
              TideSchedule.Pull(crossingId) == 1f && TideSchedule.HeightForPass(crossingId) == 300f &&
              TideSchedule.PressureForPass(crossingId) == 540f, "King Tide must be a spaced spring tide.");
        lastKing = night;
        var before = new TideSchedule.Frame(100, crossingId, 30, period);
        Check(TideSchedule.SeaLevelAt(before, 0) == 12f, "King Tide withdraws six metres at center.");
        var wake = TideSchedule.AtSunsets(186, 66, period - 66, crossingId + 1);
        float edge = wake.Direction * TideSchedule.HalfReach;
        Check(wake.Pass == crossingId && wake.Front > TideSchedule.HalfReach + TideSchedule.WaveTailReach &&
              wake.Active && TideSchedule.WaveOverlaps(wake, edge, edge) &&
              TideWaveCountdown.At(wake, edge, true).Phase == TideWaveCountdown.Stage.Wake,
              "Last shoreline must see the whole extended wake.");
        var after = TideSchedule.AtSunsets(195, 75, period - 75, crossingId + 1);
        Check(after.Pass == crossingId + 1 && !after.Active &&
              TideSchedule.TryGetContinuousSweepEnd(wake, after, out double tailEnd) &&
              Math.Abs(tailEnd - (100 + 2 * TideSchedule.TailSeconds)) < .00001, "Final flood sweep reaches the extended tail.");
        TideSchedule.SetOceanFrame(null);
        var initial = TideSchedule.AtSunsets(186, 66, period - 66, crossingId + 1);
        Check(TideSchedule.SetMoonDate(initial, night + 1, seed) &&
              TideSchedule.AtSunsets(186, 66, period - 66, crossingId + 1).Pass == crossingId &&
              !TideSchedule.SetMoonDate(wake, night + 1, seed), "Late join during extra wake must recover the same night.");
    }
    Check(hits == 99, "Exactly one King Tide in every twenty-night window after the grace period.");
    TideSchedule.SetOceanFrame(null);
}
Console.WriteLine("PASS 10,000 lunar dates, King Tide reloads, sweep rollover and doubled wake");
WaveProfileChecks.Run();
Console.WriteLine("Solar horizon, nightly tide, direction, countdown, sweep, camera shake, atmosphere migration and lightning rod budget checks passed.");
