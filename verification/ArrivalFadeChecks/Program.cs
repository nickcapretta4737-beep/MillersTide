using MillersTide;

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
    Console.WriteLine("PASS " + message);
}

static TideArrivalFade Approach(int fps, float duration, int packets)
{
    var fade = new TideArrivalFade();
    float dt = 1f / fps;
    for (int frame = 0; frame < fps; frame++)
    {
        float remaining = 1f - (frame / (fps / packets)) / (float)packets;
        float progress = (float)(Half)(1f - remaining / duration);
        fade.Tick(true, true, progress, false, dt);
        if (fade.Alpha > 0f && remaining > .4f)
            throw new InvalidOperationException($"early fade at {remaining}s, {duration}s leg");
        if (fade.Alpha >= 1f) throw new InvalidOperationException("black before a confirmed handoff");
    }
    return fade;
}

foreach (var pair in new[] { (30, 3f, 30), (60, 25f, 10), (60, 25f, 5), (120, 200f, 60) })
{
    var (fps, duration, packets) = pair;
    var fade = Approach(fps, duration, packets);
    Check(fade.Alpha > .7f, $"brief progressive fade on a {duration}s leg at {fps} fps and {packets} packets/s");
    float step = 1f / fps;
    for (int i = 0; i < fps / 2; i++)
    {
        fade.Tick(false, false, 0f, false, step);
        if (fade.Alpha != 1f) throw new InvalidOperationException("exposed the native rack during host parking");
    }
    for (int i = 0; i < fps; i++)
    {
        float previous = fade.Alpha;
        fade.Tick(false, false, 0f, true, step);
        if (fade.Alpha > previous || i >= fps / 3 && fade.Alpha > 0f)
            throw new InvalidOperationException("arrival darkened twice or lingered after parking");
    }
    Check(fade.Alpha == 0f, "the berth handoff stays covered and reveals once when the hull is ready");
}

const float dt = 1f / 60f;
var test = new TideArrivalFade();
for (int i = 0; i < 300; i++)
{
    test.Tick(true, false, (i % 100) / 99f, false, dt);
    if (test.Alpha != 0f) throw new InvalidOperationException("intermediate leg blink");
}
test.Tick(false, false, 0f, true, dt);
Check(test.Alpha == 0f && !test.Draw(), "no mask over intermediate nodes or an already parked ship");
for (int i = 0; i < 100; i++) test.Tick(true, true, .9999f, false, dt);
Check(test.Alpha == 0f, "joining a stationary rocket near its destination does not darken the screen");
test = Approach(60, 4f, 60);
for (int i = 0; i < 30; i++) test.Tick(true, true, .99999f, false, dt);
Check(test.Alpha == 0f, "a stalled final burn clears the fade");
test = Approach(60, 4f, 60);
for (int i = 0; i < 60; i++) test.Tick(false, false, 0f, false, dt);
Check(test.Alpha == 0f, "an unavailable berth clears in under a second");
test = Approach(60, 4f, 60);
test.Tick(false, false, 0f, true, dt);
Check(test.Alpha == 1f, "same-frame arrival hides the rack jump");
test.Tick(false, false, 0f, false, 0f);
Check(test.Alpha == 0f, "a paused game cannot hold a black screen");
test = Approach(60, 4f, 60);
test.Tick(true, false, 1f, false, dt);
Check(test.Alpha == 0f, "a reroute cancels the final approach");
test = Approach(60, 4f, 60);
test.Reset();
Check(test.Alpha == 0f, "leaving the seat clears all fade state");
