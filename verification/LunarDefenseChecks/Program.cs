// dotnet run --project verification/LunarDefenseChecks -c Release
using System.Xml.Linq;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using MillersTide;
using UnityEngine;
using static MillersTide.TideLunarDefense;
using Stage = MillersTide.TideLunarDefenseMesh.Stage;

static void Check(bool ok, string reason)
{
    if (!ok) throw new InvalidDataException(reason);
}

static bool TryProtect(Vector3 point, out Vector3 emitter) =>
    TideLunarDefense.TryProtect(stackalloc Vector3[] { point }, out emitter);

static Device Place(long id, Vector3 location)
{
    var laser = new Device { ReferenceId = id };
    laser.ThingTransform.position = location + Vector3.up;
    Device.AllDevices.Add(laser);
    return laser;
}

Vector3 landing = TideLunarSite.Spawn;
var devices = Device.AllDevices;
Check(!TryProtect(landing, out _), "Empty base was protected");
foreach (Action<Device> disqualify in new Action<Device>[] {
    d => d.PrefabName = "PassiveSpeaker", d => d.OnOff = false, d => d.Powered = false,
    d => d.IsBroken = true, d => d.IsStructureCompleted = false, d => d.IsCursor = true,
    d => d.IsBeingDestroyed = true, d => d.GridController = new GridController()
}) disqualify(Place(devices.Count + 1, landing));
Check(!TryProtect(landing, out _), "Unavailable devices intercepted an impact");
var laser = Place(100, landing);
Check(!TideLunarDefenseIndicator.IsReady(null), "Unbound laser reports ready");
var indicator = new Device();
for (int mask = 0; mask < 64; mask++)
{
    indicator.IsStructureCompleted = (mask & 1) != 0;
    indicator.OnOff = (mask & 2) != 0;
    indicator.Powered = (mask & 4) != 0;
    indicator.IsBroken = (mask & 8) != 0;
    indicator.IsCursor = (mask & 16) != 0;
    indicator.IsBeingDestroyed = (mask & 32) != 0;
    Check(TideLunarDefenseIndicator.IsReady(indicator) == (mask == 7), $"Incorrect laser indicator for flags {mask}");
}
Check(TideLunarDefenseIndicator.IsReady(laser), "One laser changed another laser's light");
Console.WriteLine("PASS laser ready indicator across 64 switch, power, build, damage, preview and destruction states");
foreach (int x in new[] { -15, 15 })
foreach (int z in new[] { -20, 20 })
foreach (int y in new[] { -25, 25 })
{
    var point = landing + new Vector3(x, y, z);
    Check(TryProtect(point, out var muzzle) && muzzle == laser.ThingTransform.position + Muzzle, "Boundary or muzzle mismatch");
    Check(!TryProtect(point + Vector3.up * (.01f * y), out _), "Protected a different elevation");
    Check(!TryProtect(point + Vector3.right * (.01f * x), out _), "Radius exceeded 25 m");
}
for (int i = 0; i < 100; i++)
    Check(TryProtect(landing, out _), "Interception consumed coverage");
laser.Powered = false;
Check(!TryProtect(landing, out _), "Coverage survived power loss");
laser.Powered = true;
Check(TryProtect(landing, out _), "Restored grid power failed to arm");
Console.WriteLine("PASS 25 m footprint and elevation, all device exclusions, continuous protection and power loss");

var target = landing + Vector3.right * 5;
var preferred = Place(50, landing + Vector3.right * 10);
var nearest = Place(110, target);
Check(TryProtect(target, out var closest) && closest == nearest.ThingTransform.position + Muzzle, "Did not select nearest device");
nearest.IsBroken = true;
for (int i = 0; i < 2; i++)
{
    devices.Reverse();
    Check(TryProtect(target, out var chosen) && chosen == preferred.ThingTransform.position + Muzzle,
        "Tied beam selection changed with device order");
}
WorldManager.CurrentWorldId = "Mars";
Check(!TryProtect(target, out _), "Other world affected");
WorldManager.CurrentWorldId = TidePlugin.WorldId;
devices.Clear();
Place(1, new Vector3(512, 20, 512));
Check(!TryProtect(new Vector3(512, 20, 512), out _), "Planet affected");
var edge = TideLunarSite.Center + Vector3.right * (TideLunarSite.Radius + 64);
Place(2, edge + Vector3.right * 10);
Check(TideLunarSite.Contains(edge) && !TryProtect(edge, out _), "Orbital emitter protected the lunar edge");
Check(!TryProtect(new Vector3(512, float.NaN, 512), out _), "Invalid position accepted");
Console.WriteLine("PASS nearest valid emitter, multiplayer tie-breaking and world boundaries");

string data = Path.Combine(AppContext.BaseDirectory, "../../../../../Mod/GameData");
string folder = Path.Combine(data, "Worlds/MillerTide/Turret");
var turret = new TideLunarDefenseMesh(Path.Combine(folder, "Defense.mesh"));
foreach (var name in new[] { "Albedo.jpg", "Normal.png", "Metallic.png", "Icon.png" })
    Check(new FileInfo(Path.Combine(folder, name)).Length > 1024, $"Missing turret texture {name}");
var ready = turret.Surfaces(Stage.Ready);
Check(ready.All(group => group is { Count: > 0 }) && ready[0].Count == (4178+1512+496+1370)*3,
    "The ready stage must retain all four imported parts and the control console");
Check(turret.Surfaces(Stage.Frame)[0].Count == (1370+496)*3 &&
      turret.Surfaces(Stage.Housing)[0].Count == (1370+496+4178)*3 &&
      turret.Surfaces(Stage.Wreck)[0].Count == 1370*3, "Construction stages crossed");
Check(turret.Vertices.All(v => Math.Abs(v.x) < 1 && Math.Abs(v.z) < 1 && v.y >= -1.00001f && v.y < 1),
    "Model protrudes from the structure cell");
Check(turret.Normals.All(n => Math.Abs(n.sqrMagnitude - 1f) < .001f), "Invalid exported normals");
var rim = ready[0].Select(i => turret.Vertices[i]).Where(v => v.x > .965f && v.y > -.31f && v.z > 0).Distinct().ToArray();
var midpoint = new Vector3(rim.Average(v => v.x), (rim.Max(v => v.y)+rim.Min(v => v.y))*.5f,
    (rim.Max(v => v.z)+rim.Min(v => v.z))*.5f);
Check(rim.Length >= 20 && (Muzzle - midpoint).sqrMagnitude < .000001f, "Beam missed the aperture");
var contact = CableContact(.5f);
var socketRing = ready[4].Select(i => turret.Vertices[i]).Where(v => Math.Abs(v.z-.751f) < .004f).ToArray();
Check(socketRing.Length >= 16 && socketRing.All(v => Math.Abs((v-contact).magnitude - .025f) < .001f),
    "Power contact missed the centre of the copper socket ring");
var controls = ready[3].Select(i => turret.Vertices[i]).ToArray();
var label = new Vector3(0, -.873f, .702f);
Check(ready[5].All(i => (turret.Vertices[i] - label).sqrMagnitude < .004f) &&
    label.y < Switch.y && label.y > contact.y, "Indicator finish extends beyond the bolt label under the rocker");
Check(controls.Count(v => (v-Switch).sqrMagnitude < .014f) > 0 &&
    controls.Any(v => v.x < -.04f && (v-contact).sqrMagnitude < .01f) &&
    controls.Any(v => v.x > .04f && (v-contact).sqrMagnitude < .01f), "Switch or clips missing");
devices.Clear();
var rotated = Place(1, TideLunarSite.Spawn);
var pose = rotated.ThingTransform;
var local = midpoint;
for (int i = 0; i < 4; i++)
{
    var angle = Math.PI * i / 4;
    pose.rotation = new Quaternion(0, (float)Math.Sin(angle), 0, (float)Math.Cos(angle));
    Check(TryProtect(landing, out var muzzle) && (muzzle - (pose.position + local)).sqrMagnitude < .000001f,
        $"Rotated muzzle missed the mesh for orientation {i}");
    var cableMid = (pose.TransformPoint(CableCell) + pose.TransformPoint(CableCell + Vector3.back * .5f))*.5f;
    Check((pose.TransformPoint(contact) - cableMid - Vector3.up * .035f).sqrMagnitude < .000001f,
        $"Socket missed the native wire for orientation {i}");
    local = new Vector3(local.z, local.y, -local.x);
}
Console.WriteLine("PASS actual FBX aperture, cable cell, clips, rocker, textures, stages and all four rotations");
var kit = new MultiConstructor();
var direct = new CreateStructureInstance { Prefab = rotated };
var msg = new ConstructionCreationMessage { PrefabHash = Animator.StringToHash(StructureName) };
var planet = new Vector3(1, 21, -1);
var moon = landing + new Vector3(1, 1, -1);
foreach (var (map, place, allowed) in new[]
{
    (TidePlugin.WorldId, moon, true),
    (TidePlugin.WorldId, moon + Vector3.forward * 1010, false),
    (TidePlugin.WorldId, planet, false),
    (TidePlugin.WorldId, moon + Vector3.forward * 1300, false),
    (TidePlugin.WorldId, moon + Vector3.up * 300, false),
    (TidePlugin.WorldId, new Vector3(float.NaN, moon.y, moon.z), false),
    ("Mars", moon, false)
})
{
    WorldManager.CurrentWorldId = map;
    msg.WorldPosition = direct.WorldPosition = pose.position = place;
    msg.LocalGrid = new(place);
    var check = new CanConstructInfo(false, "native clearance check");
    Check(Preview(rotated, ref check) == allowed && !check.CanConstruct &&
        (allowed ? check.ErrorMessage == "native clearance check" : check.ErrorMessage.Contains("moon")),
        "Placement preview disagrees or overrides a native rejection");
    Check(UseKit(kit, msg.LocalGrid) == allowed, "Rejected site could consume a kit");
    Check(Spawn(direct) == allowed && Receive(msg) == allowed, "Construction authority disagrees with preview");
}
WorldManager.CurrentWorldId = TidePlugin.WorldId;
msg.LocalGrid = new(planet);
Check(!Receive(msg), "Server trusted the world position alone");
msg.LocalGrid = new(moon);
msg.WorldPosition = planet;
Check(!Receive(msg), "Server trusted the supplied grid alone");
direct.GridController = new GridController();
Check(!Spawn(direct), "A mobile grid permitted a moon-only structure");
kit.PrefabName = "ItemSteelFrames";
rotated.PrefabName = "PassiveSpeaker";
pose.position = planet;
msg.PrefabHash = Animator.StringToHash("PassiveSpeaker");
var unchanged = default(CanConstructInfo);
Check(Preview(rotated, ref unchanged) && UseKit(kit, new(planet)) && Spawn(direct) && Receive(msg),
    "Stock construction was intercepted");
Console.WriteLine("PASS moon-only preview, kit spending, direct placement and server messages, stock bypass");
var book = XDocument.Load(Path.Combine(data, "MillerTideLunar.xml"));
var cost = book.Root.Element("ElectronicsPrinterRecipes").Elements("RecipeData")
    .Single(recipe => recipe.Element("PrefabName")?.Value == KitName).Element("Recipe");
Check((int)cost.Element("Steel") == 6 && (int)cost.Element("Copper") == 2 && (int)cost.Element("Gold") == 1 &&
      (int)cost.Element("Silicon") == 1 && (int)cost.Element("Energy") == 2400 && (int)cost.Element("Time") == 4,
      "Unexpected printer cost");
var entries = XDocument.Load(Path.Combine(data, "Language/English.xml")).Descendants("RecordThing");
foreach (var key in new[] { StructureName, KitName })
    Check(entries.Count(entry => entry.Element("Key")?.Value == key) == 1, $"Missing or duplicate {key}");
Console.WriteLine("PASS Electronics Printer recipe and language keys");
