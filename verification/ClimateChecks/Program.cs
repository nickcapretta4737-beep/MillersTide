using System;
using MillersTide;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

static TideClimate Sample(long day, double untilDawn = 0, double period = 1200)
{
    TideClimate.Update(true, day, untilDawn, period);
    return TideClimate.Current;
}

Check(!TideClimate.Current.Enabled && TideClimate.Current.AirKelvin(423.15, false) == 423.15, "Disabled climate");
Check(Sample(0, 600).Status.StartsWith("Spring  1/15"), "First night");
Check(Sample(43).Status.Contains("Winter approaching"), "Prepare for winter");
Check(Sample(46).Enabled && TideClimate.WinterActive && !TideClimate.IceActive, "Cooling");
Check(Sample(50).Status.Contains("Coastal ice") && TideClimate.IceActive, "Deep winter");
Check(Sample(59).Status.Contains("Thaw") && !TideClimate.IceActive, "Thaw");
Check(!Sample(60).Status.Contains("Winter") && !TideClimate.WinterActive, "Spring returns");
Check(Sample(52).AirKelvin(423.15, false) < 273.15 && Sample(52).SeaC > 5, "Cold air, liquid open sea");
Check(Sample(22).Solar == 1 && Sample(22).AirKelvin(423.15, false) == 423.15, "Summer restores full output");
Check(Sample(52).Solar == .35f && Sample(52).AirKelvin(423.15, true) < 240, "Winter gale");
var snapshot = Sample(51, -30);
Check(ReferenceEquals(snapshot, Sample(51, -30.05)), "One sample per simulated second");
TideClimate.Update(true, 0, double.NaN, 0);
Check(ReferenceEquals(snapshot, TideClimate.Current), "Transient loss of dawn");
TideClimate.Reset();
var rejoin = Sample(111, -60, 2400);
Check(snapshot.Status == rejoin.Status && snapshot.Solar == rejoin.Solar && snapshot.SeaC == rejoin.SeaC, "Rejoin, year repeat and day length");

var last = Sample(0);
int iceSeconds = 0;
for (int tick = 1; tick <= 60 * 1200; ++tick)
{
    long dawn = (tick + 600) / 1200;
    var now = Sample(dawn, dawn * 1200 - tick);
    Check(now.SeaC >= 6 && now.SeaC <= 28 && Math.Abs(now.SeaC - last.SeaC) < .002, "Ocean thermal inertia");
    Check(now.Solar >= .35f && now.Solar <= 1f && Math.Abs(now.Solar - last.Solar) < .001, "Disk brightness");
    double step = now.AirKelvin(423.15, false) - last.AirKelvin(423.15, false);
    if (Math.Abs(step) >= .06 || !double.IsFinite(step))
        throw new Exception($"Noon temperature changed by {step:R} at tick {tick}, {last.Status} to {now.Status}");
    if (TideClimate.IceActive)
    {
        Check(TideClimate.WinterActive && now.AirKelvin(423.15, false) < 273.15, "Cool before forming ice");
        ++iceSeconds;
    }
    last = now;
}
Check(iceSeconds > 11 * 1200 && iceSeconds < 13 * 1200, "Ice has finite mining window");
Sample(50);
TideClimate.Update(false, 50, 0, 1200);
Check(!TideClimate.Current.Enabled && !TideClimate.WinterActive && !TideClimate.IceActive &&
    TideClimate.Current.Status == null && TideClimate.Current.Solar == 1f, "Seasons disabled midwinter");
Console.WriteLine($"PASS year, 72,000 climate samples, {iceSeconds} coastal ice seconds, season changes, host clock and disabled mode");
