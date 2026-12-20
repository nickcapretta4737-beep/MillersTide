// dotnet run --project verification/RocketBerthChecks -c Release
using MillersTide;
using Mono.Cecil;
using Objects.Rockets;
using System.Xml.Linq;
using UnityEngine;
using static MillersTide.TideRocketEvaBerths;

void Check(bool condition, string label)
{
    if (!condition) throw new InvalidOperationException(label);
}

var map = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Nodes.xml")).Descendants("SpaceMap").Single();
var stops = map.Descendants().Where(n => n.Name.LocalName is "Entry" or "LowOrbitHub" or "Node" or "Site")
    .Select(n => (string)n.Attribute("Id")).ToList();
Check(stops.Count == 16 && stops.Count(s => s.Contains("Site")) == 5, "Unexpected node definitions");
stops.Add("UnknownCustomNode");
var field = TideAsteroidLayout.Fields;
int NearestRock(Vector3 p) => Enumerable.Range(0, field.Length).MinBy(i => (p - field[i].center).sqrMagnitude);
foreach (bool legacy in new[] { false, true })
{
    TideLunarSite.SelectLayout(legacy);
    var anchors = new HashSet<Vector3>();
    int minimum = int.MaxValue;
    foreach (string id in stops)
    {
        var center = Center(id);
        Check(anchors.Add(center) && Matches(id, center), $"Invalid or reused center for {id}");
        if (id == "MillerTideEndurance")
            Check(Vector3.Distance(center, TideOrbitalClearance.Endurance.center) < 120, id);
        else if (TideExpeditionLayout.Index(id) is int index && index >= 0)
        {
            Check(TideExpeditionLayout.At(center) == index, "Wrong destination volume");
            Check(Vector3.Distance(center, TideExpeditionLayout.Landmark(index)) < 140, "Landmark too far");
            Check(field.All(b => Vector3.Distance(center, b.center) > 950), "Still in asteroid belt");
            Check(!ClearSpace(TideExpeditionLayout.Landmark(index) - Vector3.up * 16), "Landmark obstructed");
        }
        else
        {
            int nearest = NearestRock(center);
            Check(Vector3.Distance(center, field[nearest].center) < 150, $"No nearby terrain for {id}");
            if (id.Contains("Site"))
                Check(nearest == NearestRock(Center(id.Split("Site")[0])), $"Unexpected survey rock for {id}");
        }

        var offsets = new HashSet<Vector3>();
        var volumes = new List<Bounds>();
        for (int i = 0; i < Count; i++)
        {
            Vector3 p = center + Offset(i);
            Check(offsets.Add(p), $"Repeated offset {i}");
            if (!ClearSpace(p)) continue;
            Check(IsBerth(p) && Matches(id, p), "Unrecognised stop");
            Check(!Matches(id, p + Vector3.right) && !Matches(id, p + Vector3.up), "Off-grid stop");
            foreach (string other in stops)
                if (other != id) Check(!Matches(other, p), $"Ambiguous {id} / {other}");
            Check(Math.Abs(p.x % 2) == 1 && Math.Abs(p.y % 2) == 1 && Math.Abs(p.z % 2) == 1, "Grid parity");
            Bounds volume = TideRocketBerthService.Volume(p);
            Check(Math.Abs(p.x) + volume.extents.x < 2048 && Math.Abs(p.z) + volume.extents.z < 2048 &&
                volume.min.y > 1500 && volume.max.y < TideLunarFlight.Ceiling, "Rocket outside playable space");
            if (TideExpeditionLayout.Index(id) >= 0)
                Check(TideExpeditionLayout.At(p) == TideExpeditionLayout.Index(id) &&
                    !volume.Intersects(new Bounds(TideExpeditionLayout.Landmark(TideExpeditionLayout.Index(id)), Vector3.one * 48)),
                    "Remote berth in wrong sector or collides with landmark");
            Check(!volume.Intersects(TideOrbitalClearance.Endurance), "Station intersection");
            Check(!volumes.Any(previous => previous.Intersects(volume)), "Candidate overlap");
            volumes.Add(volume);
            volume.Expand(48);
            foreach (var rock in field) Check(!volume.Intersects(rock), "Rock or gravity hazard");
            foreach (int sx in new[] { -1, 1 })
                foreach (int sz in new[] { -1, 1 })
                {
                    Vector3 top = volume.center + Vector3.Scale(volume.extents, new Vector3(sx, 1, sz));
                    Check(!TideLunarRoute.Inside(top) && TideLunarRoute.Remaining(top) > 0, "Lunar transfer hazard");
                }
        }
        Check(volumes.Count >= 100, $"Only {volumes.Count} clear options near {id}");
        minimum = Math.Min(minimum, volumes.Count);
    }
    Console.WriteLine($"PASS {stops.Count} distinct stops including fallback, {minimum}+ options each, legacy={legacy}");
}
Check(field.All(b => !ClearSpace(b.center)) && !ClearSpace(TideOrbitalClearance.Endurance.center) &&
    !ClearSpace(TideLunarProjection.OrbitalCenter) && !ClearSpace(new Vector3(3001, 1001, 1)) &&
    !IsBerth(Vector3.zero) && !ClearSpace(new Vector3(float.NaN, 1901, 1)), "Unsafe position admitted");

// The native reservation survives an excursion. Every rack is off the map,
// with grid-aligned displacements to/from every physical stop.
for (int x = 0; x < 10; ++x)
    for (int z = 0; z < 10; ++z)
    {
        Vector3 rack = new(3001 + 50 * x, 1001, 1 + 50 * z);
        Check(!IsBerth(rack) && !ClearSpace(rack), "Rack admitted as EVA space");
        foreach (string id in stops)
        {
            Vector3 move = Center(id) - rack;
            Check(move.x % 2 == 0 && move.y % 2 == 0 && move.z % 2 == 0, "Grid misalignment");
        }
    }

// Verify the installed game still transfers only the transform during flight
// and serializes the parking target and grid parent on a late join.
using var game = ModuleDefinition.ReadModule(typeof(Rocket).Assembly.Location);
var rocket = game.GetType(typeof(Rocket).FullName);
MethodDefinition Method(string name) => rocket.Methods.Single(m => m.Name == name);
bool Calls(string from, string to) => Method(from).Body.Instructions.Any(i =>
    i.Operand is MethodReference method && method.Name == to);
Check(Method("MoveToTarget").Parameters.Count == 0 && Calls("MoveToTarget", "UpdateStructurePositions") &&
    !Calls("MoveToTarget", "DetatchAll") && Calls("SetRocketTargetPosition", "GetWorldPosition"), "Native movement changed");
Check(Calls("BuildUpdate", "get_TargetPosition") && Calls("ProcessUpdate", "set_TargetPosition") &&
    Calls("Write", "get_TargetPosition") && Calls("OnFinishedLoad", "set_TargetPosition") &&
    Method("Write").Body.Instructions.Any(i => i.Operand is FieldReference { Name: "LastParentedPosition" }),
    "Native replication changed");
void InOrder(MethodDefinition method, params string[] names)
{
    int next = 0;
    foreach (var step in method.Body.Instructions)
        if (step.Operand is MemberReference member && member.Name == names[next] && ++next == names.Length)
            return;
    throw new InvalidOperationException($"{method.FullName} missing {names[next]} in expected sequence");
}

var rackType = game.GetType("Objects.Rockets.RocketParkSlot");
Check(rackType.Methods.Single(m => m.Name == ".cctor").Body.Instructions
    .Where(i => i.Operand is float).Select(i => (float)i.Operand).SequenceEqual(new[] { 3000f, 1001f, 0f }) &&
    rackType.Methods.Single(m => m.Name == "Initialise").Body.Instructions.Count(i => i.Operand is sbyte v && v == 50) == 2,
    "Recheck rack dimensions");
InOrder(Method("PhysicsUpdate"), "get_RunSimulation", "MoveToTarget", "get_TargetNode",
    "EvaluateLaunchOrLandState", "SetRocketTargetPosition", "MoveToTarget");
InOrder(Method("ProcessUpdate"), "set_TargetPosition", "set_RocketState", "SetParkSlot");
InOrder(Method("set_RocketState"), "_rocketState", "OnRocketStateUpdated");
InOrder(Method("OnRocketStateUpdated"), "ParkRocket", "AttachPartsToGrid", "LastParentedPosition",
    "set_TargetPosition", "set_position");
InOrder(game.GetType("Objects.Rockets.RocketSaveData").Methods.Single(m => m.IsConstructor && m.Parameters.Count == 1),
    "LastParentedPosition", "ParentedPosition", "RocketTransformPosition", "TargetPosition", "ParkLocation");
InOrder(Method("OnFinishedLoad"), "_savedPositionOnParent", "ReParentRocketParts", "ParkRocket",
    "_savedTargetPosition", "set_TargetPosition", "_savedTransformPosition", "set_position", "UpdateStructurePositions");
var network = game.GetType("Networks.RocketNetwork");
InOrder(network.Methods.Single(m => m.Name == "GetInternalCell"), "get_Transform", "get_position");
InOrder(network.Methods.Single(m => m.Name == "UpdateStructurePositions"), "set_WorldGrid", "CacheWorkingAtmosphere");
using var checks = ModuleDefinition.ReadModule(typeof(TideRocketBerthService).Assembly.Location);
var service = checks.GetType(typeof(TideRocketBerthService).FullName);
InOrder(service.Methods.Single(m => m.Name == "TransferGrid"), "LastParentedPosition", "set_position", "DetatchAll",
    "set_position", "LastParentedPosition", "AttachAll", "RebuildAllGridState", "UpdateStructurePositions");
var landing = service.Methods.Single(m => m.Name == "BeforeLanding");
InOrder(landing, "GetWorldPosition", "TransferGrid");
Check(landing.Body.Instructions.All(i => i.Operand is not MethodReference { Name: "set_TargetPosition" }),
    "Landing guard changed the approach target");
Console.WriteLine("PASS 100 rack slots, host departure, combined client landing, cabin grid refresh, save and late join API");

namespace MillersTide
{
    internal static class TidePlugin { internal const string ModId = "test", WorldId = "MillerTide"; }
    internal static class TideRocketEva { internal static bool Stopped(Rocket ship) => throw new NotSupportedException(); }
}
