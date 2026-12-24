using System.Globalization;
using BepInEx.Configuration;
using ImGuiNET;
using MillersTide;
using UnityEngine;
using static MillersTide.TideHud;

CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
int checks = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    checks++;
}

Rect Standard(int id, bool immune = true, bool forecast = true, float height = 148)
{
    var l = new TideCountdownLayout(Screen.width, forecast, immune);
    return id == Forecast
        ? new(l.StatusX, l.StatusY, l.StatusWidth, height)
        : new(id == Wave ? l.WaveX : l.ImmunityX, TideCountdownLayout.Top, l.TimerWidth, TideCountdownLayout.Height);
}
var config = new ConfigFile();
var hud = new TideHud(config);
Rect At(int id) => hud.Place(id, Standard(id));

void Drag(int id, Vector2 destination, bool saved = true)
{
    int initial = config.Changes;
    var grab = new Vector2(19, 21);
    var down = ImGui.Preview(id).position + grab;
    Check(!ImGui.Frame(config.Draw, action: Gesture.Press, at: down), "Press should not commit");
    Check(!ImGui.Frame(config.Draw, action: Gesture.Held, at: destination + grab), "Drag should not commit");
    Check(config.Changes == initial, "No intermediate config changes");
    Check(ImGui.Frame(config.Draw, action: Gesture.Release, at: destination + grab) == saved, "Drawer edit flag");
    Check(config.Changes == initial + (saved ? 1 : 0), "Commit only on valid drop");
}

Check(!ImGui.Frame(config.Draw) && !ImGui.Open && ImGui.Panels == 0, "Editor closed initially");
foreach (int width in new[] { 640, 800, 1920, 3440 })
{
    Screen.width = width;
    foreach (var (id, immune, forecast) in new[] { (Forecast, true, true), (Wave, true, true),
        (Immunity, true, true), (Forecast, false, true), (Wave, false, true), (Immunity, true, false) })
    {
        Rect normal = Standard(id, immune, forecast);
        Check(hud.Place(id, normal) == normal, "Default stacking, absent tray and orbit");
    }
}

Screen.width = 1920;
Check(!ImGui.Frame(config.Draw, "Move timers") && ImGui.Open && ImGui.Panels == 3, "Open editor");
Drag(Wave, Standard(Wave).position, false);
Drag(Immunity, Standard(Immunity).position + new Vector2(1, 0), false);
Drag(Wave, Standard(Forecast).position, false);
Check(config.Entry.Value == "Default" && At(Wave) == Standard(Wave), "Click, jitter and overlap revert");
Drag(Wave, new(1256, 610));
Check(At(Wave).position == new Vector2(1256, 610), "Grab offset and preview scale");
Check(config.Entry.Value.StartsWith(",,") && config.Entry.Value.EndsWith(",,"), "Only moved panel pinned");
Drag(Forecast, new(1256, 600), false);
Check(At(Wave).position == new Vector2(1256, 610), "Rejected overlap preserves prior edit");
Drag(Immunity, new(-1000, -800));
Check(At(Immunity).position == new Vector2(6, 6), "Off-canvas top left");
Drag(Wave, new(5000, 5000));
Check(At(Wave).position == new Vector2(1778, 1004), "Off-canvas bottom right");
Drag(Forecast, new(614, 5000));
Rect full = At(Forecast);
Check(full.position == new Vector2(614, 926), "Maximum advisory height on screen");
foreach (int height in new[] { 52, 76, 100, 124, 148 })
{
    Rect r = hud.Place(Forecast, Standard(Forecast, height: height));
    Check(r.y >= full.y && r.y + r.height <= full.y + full.height && r.height == height, "Forecast expands upward");
}
Check(!ImGui.Frame(config.Draw, "Done") && !ImGui.Open, "Done closes without another write");

string saved = config.Entry.Value;
config = new ConfigFile(saved);
hud = new TideHud(config);
Check(At(Wave).position == new Vector2(1778, 1004) && At(Immunity).position == new Vector2(6, 6) &&
    At(Forecast) == full && config.Changes == 0, "Restart preserves exact positions");
Screen.width = 3440;
Screen.height = 1440;
Check(At(Wave).position == new Vector2(3298, 1364) && At(Immunity).position == new Vector2(6, 6),
    "Ultrawide preserves screen anchors");
float normalized = (full.x - 6) / (1920 - 12 - full.width);
Check(Math.Abs(At(Forecast).x - (6 + normalized * (3440 - 12 - full.width))) <= 1, "Normalized horizontal position");
Check(config.Changes == 0, "Resize should not rewrite config");

config.Entry.Value = "5000,0,8000,0,1000,0";
var wide = At(Wave);
Check(wide != Standard(Wave), "Live config change");
Screen.width = 720;
Check(At(Wave) == Standard(Wave) && At(Forecast) == Standard(Forecast), "Resize overlap falls back to stacking");
Screen.width = 3440;
Check(At(Wave) == wide && config.Changes == 1, "Restore saved layout on return");
foreach (var bad in new[] { null, "", "garbage", "0,1,2,3,4", "0,0,0,0,0,0", ",,42,,,", "0,0,3.0,0,2,2",
    "0,0,10001,0,0,10000", "0,0,-1,0,0,10000", "0,0,999999999999,0,0,10000", "0,0,1,1,2,2,3", ",,,,," })
{
    config.Entry.Value = bad;
    Check(At(Wave) == Standard(Wave) && At(Immunity) == Standard(Immunity) && At(Forecast) == Standard(Forecast),
        "Malformed or overlapping config falls back to standard");
}

config.Entry.Value = saved;
ImGui.Frame(config.Draw, "Move timers");
var pressed = ImGui.Preview(Wave).position + new Vector2(4, 4);
ImGui.Frame(config.Draw, action: Gesture.Press, at: pressed);
Screen.width = 1920;
Screen.height = 1080;
Check(!ImGui.Frame(config.Draw, action: Gesture.Release, at: new(1100, 650)) &&
    config.Entry.Value == saved, "Resize cancels drag");
var box = Standard(Wave);
var pos = hud.Place(Wave, box);
long start = GC.GetAllocatedBytesForCurrentThread();
for (int i = 0; i < 50000; i++)
    if (hud.Place(Wave, box).x != pos.x) throw new Exception("Gameplay moved cached panel");
Check(GC.GetAllocatedBytesForCurrentThread() == start, "No steady gameplay allocations");
Check(ImGui.Frame(config.Draw, "Reset layout") && config.Entry.Value == "Default", "Restore defaults");
Check(!ImGui.Frame(config.Draw, "Reset layout") && At(Wave) == Standard(Wave), "Idempotent reset");
Check(!ImGui.Frame(config.Draw, "Done") && !ImGui.Open, "Close after reset");
Console.WriteLine($"PASS {checks} HUD checks including 50,000 allocation-free placement calls.");
