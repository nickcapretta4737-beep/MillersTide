using System;
using static MillersTide.TideGroundwater;

static void Check(double actual, double expected, string name)
{
    if (!double.IsFinite(actual) || actual < 0d || Math.Abs(actual - expected) > 1e-10)
        throw new InvalidOperationException($"{name} expected {expected:R}, got {actual:R}");
}

Check(Rate(false, false, 0), 1, "Exposed soil");
Check(Rate(true, false, 1), .5, "Unfinished frame");
Check(Rate(true, true, 0), 0, "Intact frame");
Check(Rate(true, true, .001), .1019, "Hairline damage");
Check(Rate(true, true, .5), 1.05, "Half damaged");
Check(Rate(true, true, 1), 2, "Maximum damage");
Check(Rate(true, true, 2), 2, "Overkill");
Check(Rate(true, true, -1), 0, "Negative damage");

static double Flow(double depth, double head = 0, double inside = 100, double outside = 100,
    double gravity = -10, double seconds = 1, double rate = 1) =>
    Litres(rate, depth, head, inside, outside, gravity, seconds);

foreach (var (depth, expected) in new[] { (-1d, 0), (0d, 0), (.01, 1), (4.999, 1),
    (5d, 2), (14.999, 2), (15d, 3), (29.999, 3), (30d, 5), (100d, 5) })
    Check(Flow(depth), expected, $"Dry soil at {depth} m");

Check(Flow(16, seconds: .25, rate: Rate(true, false, 0)), .375, "Fractional tick");
Check(Flow(30, seconds: 2, rate: Rate(true, true, .5)), 10.5, "Damaged deep frame");
Check(Flow(10, 5, gravity: 10), 1, "Half filled, positive gravity");
Check(Flow(10, 10), 0, "Equal water levels");
Check(Flow(10, 12), 0, "Higher indoor water level");
Check(Flow(10, 0, 150), 1, "Higher indoor gas pressure");
Check(Flow(10, 3, 150), .4, "Combined water and gas backpressure");
Check(Flow(10, 5, 150), 0, "Balanced total pressure");
Check(Flow(10, 0, 201), 0, "Overpressure");
Check(Flow(10, 0, 0), 2, "Dry vacuum rate cap");
Check(Flow(10, 10, 0), 1, "Outside gas pushes past equal levels");
Check(Flow(10, 20, 0), 0, "Vacuum pressure balance");
Check(Flow(10, 0, 150, gravity: -5), 0, "Lower gravity");

foreach (double bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
{
    Check(Rate(true, true, bad), 0, "Invalid damage");
    Check(Flow(10, rate: bad), 0, "Invalid rate");
    Check(Flow(bad), 0, "Invalid depth");
    Check(Flow(10, bad), 0, "Invalid water head");
    Check(Flow(10, inside: bad), 0, "Invalid inside pressure");
    Check(Flow(10, outside: bad), 0, "Invalid outside pressure");
    Check(Flow(10, gravity: bad), 0, "Invalid gravity");
    Check(Flow(10, seconds: bad), 0, "Invalid time");
}
Check(Flow(10, rate: -1), 0, "Negative rate");
Check(Flow(10, -1), 0, "Negative water head");
Check(Flow(10, inside: -1), 0, "Negative inside pressure");
Check(Flow(10, outside: -1), 0, "Negative outside pressure");
Check(Flow(10, gravity: 0), 0, "Zero gravity");
Check(Flow(10, seconds: 0), 0, "Paused");
Check(Flow(10, seconds: -1), 0, "Negative time");
Check(Flow(10, seconds: double.MaxValue), 0, "Overflow");

Console.WriteLine("PASS groundwater rates, depth bands, elapsed time, pressure balance and invalid inputs");
