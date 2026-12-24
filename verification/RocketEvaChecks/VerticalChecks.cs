using MillersTide;
using UnityEngine;
using Site = MillersTide.TideVerticalFlight.Site;

internal static class VerticalChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal static void Run()
    {
        const float dt = 1f / 60f;
        var eye = new Vector3(-1147f, 996f, 1697f);
        float Ratio(TideVerticalFlight view)
        {
            float clip = 25000f, radius = 2600f;
            var center = eye + Vector3.down * 4600f;
            view.Project(eye, ref clip, ref center, ref radius);
            float range = Vector3.Distance(eye, center);
            Check(float.IsFinite(radius) && range - radius > 90f && range + radius < clip &&
                center.y < eye.y, "Planet intersects cabin, sky boundary or flips overhead");
            Check(view.CameraPitch is >= 0f and <= 60f && Math.Abs(view.Trail) <= 1f, "Unbounded framing");
            if (view.Lift == 1f)
            {
                new TidePassage(TideVerticalFlight.Orbit, "MillerTideEndurance", 0f)
                    .Project(eye, 680f, out var target, out float size);
                Check(Vector3.Distance(target, center) < .001f && Math.Abs(size - radius) < .001f,
                    "Different globe at chart handoff");
            }
            return radius / range;
        }

        int count = 0;
        Ratio(TideVerticalFlight.AtOrbit);
        foreach (var site in new[] { Site.Surface, Site.LocalOrbit })
        foreach (int fps in new[] { 24, 60, 90, 144 })
        {
            float step = 1f / fps;
            foreach (float top in new[] { 480f, 3200f, 25000f, 120000f })
            {
                var flight = new TideVerticalFlight();
                float last = 1f;
                for (int i = 0; i <= 10 * fps; i++)
                {
                    // A client seeing five network updates per second.
                    float fraction = (i * 5 / fps) / 50f;
                    float h = top * fraction * fraction;
                    var next = flight.Sample(site, true, h, fraction, 25000f, step);
                    Check(next.Active && next.Altitude >= flight.Altitude && next.Altitude <= h + .01f &&
                        next.Lift >= flight.Lift - .00001f, "Launch reversed or extrapolated");
                    flight = next;
                    if (!flight.AboveSurface) continue;
                    float ratio = Ratio(flight);
                    Check(ratio <= last + .00001f && (site != Site.Surface ||
                        flight.SkyHeight(eye.y) is > 1000f and <= 1650f), "Planet grew on launch or missed the blend");
                    last = ratio;
                    count++;
                }
                Check(flight.Lift == 1f && last < .341f, "Short burn missed chart framing");
            }
            foreach (float start in new[] { 25000f, 40000f, 70000f, 120000f })
            {
                var flight = TideVerticalFlight.AtOrbit;
                float last = 0;
                for (int i = 0; i <= 20 * fps; i++)
                {
                    float h = start * (1f - i / (20f * fps));
                    var next = flight.Sample(site, false, h, 0f, start, step);
                    Check(next.Lift <= flight.Lift + .00001f && next.Altitude + .02f >= h, "Re-entry reversed");
                    flight = next;
                    if (!flight.AboveSurface) continue;
                    float ratio = Ratio(flight);
                    Check(ratio >= last - .00001f && flight.Trail <= 0, "Landing motion went the wrong way");
                    last = ratio;
                    count++;
                }
                Check(!flight.AboveSurface && flight.SkyHeight(650) == 650 && last > .51f,
                    "Landing never reached the native approach");
            }
        }
        var empty = new TideVerticalFlight();
        var low = empty.Sample(Site.Surface, true, 100, .5f, 25000, dt);
        Check(!low.AboveSurface && low.Dust == 0 && low.SkyHeight(135) == 135, "Pad hidden too soon");
        foreach (float h in new[] { 310f, 2600f, 70000f })
        {
            var up = empty.Sample(Site.Surface, true, h, .87f, 25000, dt);
            var paused = up.Sample(Site.Surface, true, h + 100, .9f, 25000, 0f);
            Check(paused.Altitude == h && paused.Lift == up.Lift, "Motion during pause");
            var abort = up.Sample(Site.Surface, false, h, 0f, 25000, dt);
            Check(Math.Abs(up.Lift - abort.Lift) < .001f, "Discontinuous abort");
            for (int i = 1; i <= 240; i++) abort = abort.Sample(Site.Surface, false, h * (1f - i / 240f), 0f, 25000, dt);
            Check(!abort.AboveSurface && abort.Trail < 0f, "Abort failed to return to ground");
        }
        var remote = empty.Sample(Site.Remote, false, 70000, 0f, 70000, dt);
        Check(remote.Active && !remote.AboveSurface && remote.SkyHeight(3600) == 3600, "Moon or expedition sky replaced");
        Check(!remote.Sample(Site.Surface, true, float.NaN, .45f, 25000, dt).Active, "Bad altitude survived");
        Console.WriteLine($"PASS {count} vertical globe projections, four re-entry profiles, pauses, short burns and aborts");
    }
}
