// dotnet run --project verification/RocketEvaChecks -c Release
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using System.Xml.Linq;
using Assets.Scripts;
using Assets.Scripts.Networking;
using LaunchPadBooster.Networking;
using MillersTide;
using Mono.Cecil;
using Objects.Rockets;
using UnityEngine;

void Check(bool condition, string error)
{
    if (!condition) throw new InvalidOperationException(error);
}

Check(TideRocketEva.EvaKey == KeyCode.K, "Default rocket EVA binding");
foreach (var key in new[] { KeyCode.K, KeyCode.F11, KeyCode.Keypad6, KeyCode.K })
{
    TideRocketEva.EvaKey = key;
    Check(TideRocketEva.EvaKey == key &&
        TideRocketEva.BoardHint.StartsWith(key + "    Board rocket") &&
        TideRocketEva.LeaveHint.StartsWith(key + "    Leave rocket") &&
        TideRocketEva.ReturnHint.EndsWith("press " + key), "Rocket EVA prompt out of sync");
}
Console.WriteLine("PASS default, rebound and restored rocket EVA prompts");

int cases = 0;
foreach (var state in Enum.GetValues<RocketState>())
foreach (bool target in new[] { true, false })
foreach (bool transit in new[] { true, false })
foreach (float progress in new[] { 0f, .1f, 1f, float.NaN })
foreach (float velocity in new[] { 0f, float.Epsilon, .1f, -2f, float.NaN })
{
    bool safe = state is RocketState.InSpace or RocketState.OnLaunchMount &&
        !target && !transit && progress == 0f && velocity == 0f;
    Check(TideRocketEva.Stationary(state, target, transit, progress, velocity) == safe, "Travel state");
    cases++;
}
Console.WriteLine($"PASS {cases} flight state, queued target, progress and motion checks");
foreach (var center in new[] { new Vector3(-509, 1900, 100), new Vector3(-715, 3399, -767) })
foreach (var axis in new[] { Vector3.forward, Vector3.right, Vector3.back, Vector3.left, Vector3.up, Vector3.down })
{
    foreach (float gap in new[] { 3.5f, 4.5f, 5.5f, 6f })
        Check(TideRocketEva.WithinReach(center + axis * gap, center), "Exit not within reboarding reach");
    foreach (float gap in new[] { 6.01f, 32f, float.NaN, float.PositiveInfinity })
        Check(!TideRocketEva.WithinReach(center + axis * gap, center), "Boarding accepted at range");
}
Console.WriteLine("PASS orbital and lunar exits are within the 6 m reboarding radius");

var nodes = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Nodes.xml")).Descendants("SpaceMap")
    .Single().Descendants().Where(e => e.Name.LocalName is "LowOrbitHub" or "Node" or "Entry" or "Site")
    .Select(e => (string)e.Attribute("Id")).ToArray();
Check(nodes.Length >= 16, "Missing destination or survey site");
var directions = new Vector3[4];
foreach (var id in nodes)
{
    Vector3 cabin = TideRocketEvaBerths.Center(id) + 12f * Vector3.up;
    var bearing = TideDestinationSky.Bearing(id, cabin);
    Check(TideDestinationSky.Kind(id) != null && MathF.Abs(bearing.magnitude - 1) < .001f, "Unknown destination " + id);
    var kind = TideDestinationSky.Kind(id);
    foreach (float clip in new[]{ 2500f, 4096f, 20000f })
    {
        Vector3 globe = default;
        float radius = 0;
        TideDestinationSky.Project(id, cabin, clip, ref globe, ref radius);
        var axis = (globe - cabin).normalized;
        var outer = radius * (TideDestinationSky.Texture(kind) == "Saturn" ? 2.318f : 1);
        Check((globe-cabin).magnitude + outer < clip && (globe-cabin).magnitude - outer > 450f,
            "Projection outside usable sky range " + id);
        if (kind is "Endurance" or "Gargantua")
            Check(Vector3.Dot(axis, bearing) < .7f, "Miller obscures the station or black hole");
        else
            Check(Vector3.Dot(axis, bearing) > .9999f, "Exit looks away from planet " + id);
        var walker = cabin + new Vector3(112, 15, -80);
        TideDestinationSky.Project(id, walker, clip, ref globe, ref radius);
        Check(Vector3.Dot(axis, (globe-walker).normalized) > .9999f, "EVA changes orbital view " + id);
    }
    for (int yaw = 0; yaw < 360; yaw += 15)
    {
        var half = yaw * Mathf.Deg2Rad * .5f;
        TideRocketEva.RankSides(new Quaternion(0, MathF.Sin(half), 0, MathF.Cos(half)), bearing, directions);
        var scores = directions.Select(d => Vector3.Dot(d, bearing)).ToArray();
        Check(scores[0] > 0 && scores.SequenceEqual(scores.OrderDescending()) && directions.Distinct().Count() == 4,
            "Exit directions failed to prioritize the destination " + id);
        var look = TideRocketEva.ExitHeading(bearing, -directions[0]);
        Check(look.y == 0 && look.x == bearing.x && look.z == bearing.z && Vector3.Dot(look, directions[0]) > 0,
            "Exit faces away from the destination " + id);
    }
}
TideRocketEva.RankSides(Quaternion.identity, default, directions);
Check(directions.SequenceEqual(new[] { Vector3.forward, Vector3.right, Vector3.left, Vector3.back }) &&
    TideRocketEva.ExitHeading(default, Vector3.back) == Vector3.back, "Landed hatch order or facing changed");
Console.WriteLine($"PASS {nodes.Length} destination bearings at 24 hull headings plus normal landed exits");

// Serialize through the real game packet types, without the Unity scene or network.
T RoundTrip<T>(T message, int size) where T : INetworkMessage, new()
{
    using var writer = new RocketBinaryWriter(64);
    message.Serialize(writer);
    Check(writer.Position == size, "Unexpected message payload");
    writer.WriteInt32(1234567);
    var bytes = (byte[])typeof(RocketBinaryWriter).GetField("_buffer",
        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(writer);
    var reader = new RocketBinaryReader(new MemoryStream(bytes, 0, writer.Position));
    T copy = new();
    copy.Deserialize(reader);
    Check(reader.ReadInt32() == 1234567, "Message lost alignment");
    return copy;
}
foreach (bool board in new[] { false, true })
{
    var request = new TideRocketEvaRequest { RocketId = 1L << 44, NodeId = (1L << 51) + 7, Board = board };
    var copy = RoundTrip(request, 17);
    Check(copy.Board == board && copy.RocketId == request.RocketId && copy.NodeId == request.NodeId,
        "Request changed in transit");
}
foreach (var result in Enum.GetValues<EvaResult>())
{
    var reply = RoundTrip(new TideRocketEvaReply { ActorId = long.MaxValue, Result = result }, 9);
    Check(reply.ActorId == long.MaxValue && reply.Result == result, "Reply changed in transit");
}
Console.WriteLine("PASS native request/reply serialization including 64-bit identities");

using var game = AssemblyDefinition.ReadAssembly(typeof(Rocket).Assembly.Location);
var controller = game.MainModule.GetType(typeof(OrbitalViewController).FullName);
var update = controller.Methods.Single(m => m.Name == "UpdateInternal");
var codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
    .Select(f => (OpCode)f.GetValue(null)).ToDictionary(c => c.Value);
var original = update.Body.Instructions.Select(i => new CodeInstruction(codes[i.OpCode.Value],
    i.Operand is FieldReference { Name: "y", DeclaringType.Name: "Vector3" }
        ? typeof(Vector3).GetField("y") : i.Operand)).ToList();
var adjusted = TideFlightView.HeightSample(original).ToList();
Check(adjusted.Count == original.Count + 1 && adjusted.Count(i => i.operand is MethodInfo {Name: "Height"}) == 1,
    "Unexpected rack flight rendering edit");
Console.WriteLine("PASS installed game flight sky hook");
VerticalChecks.Run();
int samples = 0;
foreach (string source in nodes)
foreach (string target in nodes)
{
    for (int i = 0; i <= 100; i++)
    {
        var passage = new TidePassage(source, target, i / 100f);
        Check(passage.Body == (i < 50 ? source : target) && passage.Size >= 0 && passage.Rim >= 0, "Wrong body");
        Vector3 eye = new(3001, 1001, 1);
        passage.Project(eye, 680, out var center, out var radius);
        float distance = Vector3.Distance(eye, center);
        float outer = radius * (TideDestinationSky.Texture(TideDestinationSky.Kind(passage.Body)) == "Saturn" ? 2.318f : 1);
        Check(distance + outer < 680 && distance - outer > 65, "Object outside sky dome");
        if (i == 50) Check(radius < .01f, "Visible swap");
        if (TideDestinationSky.Kind(passage.Body) == "Endurance")
            Check(radius < .01f && passage.Rim == 0, "A station must not approach as a planet");
        else if (i is 0 or 100)
            Check(Math.Abs(radius / distance - TideDestinationSky.RadiusRatio(TideDestinationSky.Kind(passage.Body))) < .001f,
                "Jump when docking");
        if (i == 100)
            Check(Vector3.Dot(TidePassage.Approach(target), passage.Axis) > .999f, "Camera aimed away from arrival");
        if (i == 50 && TideDestinationSky.Kind(source) == "Gargantua")
            Check(passage.BackgroundDisk == 0, "Gargantua popped at the midpoint");
        samples++;
    }
}
Console.WriteLine($"PASS {samples} chart flight samples at rack position");
foreach (int fps in new[] { 24, 60, 90, 144 })
{
    float shown = 0f;
    for (int tick = 0; tick <= fps * 12; tick++)
    {
        float reported = Math.Min(1f, (tick * 5 / fps) / 50f);
        float follow = TidePassage.Follow(shown, reported, 1f / fps);
        Check(follow >= shown && follow <= reported && reported - follow <= .025f, "Flight interpolation");
        shown = follow;
    }
    Check(shown == 1f && TidePassage.Follow(shown, 0, 1f / fps) == 0f, "Flight correction");
}
for (int flags = 0; flags < 32; flags++)
    Check(TideDestinationView.Bridge((flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0,
        (flags & 8) != 0, (flags & 16) != 0) == (flags == 11), "Stale flight view or missed handoff");
var rocket = game.MainModule.GetType(typeof(Rocket).FullName);
MethodDefinition Method(string name) => rocket.Methods.Single(m => m.Name == name);
bool Calls(MethodDefinition method, string name) => method.Body.Instructions.Any(i =>
    i.Operand is MethodReference member && member.Name == name);
Check(Method("PhysicsUpdate").Parameters.Count == 0 &&
    Method("ChangeTarget").Parameters.Single().ParameterType.Name == "SpaceMapNode", "Departure hooks");
Check(Calls(Method("PhysicsUpdate"), "TargetReached") && Calls(Method("PhysicsUpdate"), "Reset"), "Stop hook");
Check(Calls(Method("GetAltitude"), "get_TargetPosition") && Calls(Method("GetAltitude"), "get_RocketTransformPosition"),
    "Vertical view needs pad-relative, unclamped altitude");
foreach (string field in new[] { "TargetNode", "CurrentTransit", "Progress", "Velocity" })
    Check(Calls(Method("Reset"), "set_" + field), "Arrival no longer clears " + field);
var server = game.MainModule.GetType("OnServer");
foreach (var (name, count) in new[] { ("MoveToSlot", 2), ("MoveToWorld", 5) })
{
    var move = server.Methods.Single(m => m.Name == name && m.Parameters.Count == count);
    Check(Calls(move, name), "Server no longer invokes native " + name);
}
Check(typeof(NetworkManager).GetField("_hostId", BindingFlags.Static | BindingFlags.NonPublic)?.FieldType ==
    typeof(long), "Host ID no longer available");
Console.WriteLine("PASS native arrival reset, departure hooks, server transfers and host identity");

namespace MillersTide
{
    // Planetary gravity queries require a running scene.
    internal static class TidePlugin { internal const string ModId = "testing", WorldId = "MillerTide"; }
    internal static class TideEvaFlight { internal static void FaceDestination(CameraController controller, float yaw, float pitch) {} }
    internal static class TideAsteroidGravity { internal static bool InGravity(Vector3 p) => throw new NotSupportedException(); }
}
