// dotnet run --project verification/ExpeditionPayloadChecks -c Release
using System.Xml.Linq;
using Mono.Cecil;
using Objects.Rockets;
using Objects.Rockets.Scanning;
using UnityEngine;
using static MillersTide.TideExpeditionPayload;

namespace MillersTide;

internal static class TidePlugin { internal const string ModId = "test", WorldId = "MillerTide"; }
internal static class TideRocketEva { internal static bool Stopped(Rocket ship) => throw new NotSupportedException(); }
internal static class WorldManager
{
    internal static string CurrentWorldId => TidePlugin.WorldId;
    internal static bool IsGamePaused => false;
    internal static bool IsCreative() => false;
    internal static bool HasGravityAtHeight(float y) => y < 1500;
}

internal static class Program
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static void Main()
    {
        var xml = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Nodes.xml")).Descendants("SpaceMap").Single();
        string map = (string)xml.Attribute("Id");
        var chart = xml.Elements("Node").OrderBy(n => (int)n.Attribute("Code")).ToArray();
        Check(chart.Select(n => (int)n.Attribute("Code")).SequenceEqual(Enumerable.Range(1,9)), "Changed chart codes");
        Check(xml.Descendants("Deploy").Count() == 10 && xml.Element("Entry")!.Element("Deploy") != null &&
            xml.Descendants("Deploy").All(e => (string)e.Attribute("Type") == nameof(DeployType.DeliveryPayload)),
            "Unexpected entry or deployment type");
        var sites = new HashSet<int>();
        foreach (var node in chart)
        {
            string id = (string)node.Attribute("Id");
            int site = Site(TidePlugin.WorldId, map, NodeType.Static, id);
            Check(node.Elements("Deploy").Count() == 1 && site >= 0 && sites.Add(site), "Deployment missing or repeated " + id);
            Check(Site("Mars", map, NodeType.Static, id) < 0 && Site(TidePlugin.WorldId, "Other", NodeType.Static, id) < 0 &&
                Site(TidePlugin.WorldId, map, NodeType.Generated, id) < 0, "World or node leak");
        }
        foreach (var other in xml.Descendants().Where(n => n.Name.LocalName is "Site" or "Entry" or "LowOrbitHub"))
            Check(Site(TidePlugin.WorldId, map, NodeType.Static, (string)other.Attribute("Id")) < 0, "Non-primary override");
        Check(Site(TidePlugin.WorldId, map, NodeType.Entry, "MillerTideCloseOrbit") < 0 &&
            Site(TidePlugin.WorldId, map, NodeType.LowOrbitLaunchPad, null) < 0, "Native node override");
        Console.WriteLine("PASS codes 1–9 only, stock Entry, no survey, hub, mount, foreign world or foreign map override");

        foreach (bool legacy in new[] { false, true })
        {
            TideLunarSite.SelectLayout(legacy);
            var positions = new List<Vector3>();
            int minimum = int.MaxValue;
            foreach (int index in sites)
            {
                int clear = 0;
                Vector3 first = default;
                for (int i = 0; i < Candidates; i++)
                {
                    Vector3 p = Candidate(index,i);
                    Check(Math.Abs(p.x % 2) == 1 && Math.Abs(p.y % 2) == 1 && Math.Abs(p.z % 2) == 1, "Center parity");
                    Check((p - Origin(index)).sqrMagnitude is >= 16900 and <= 40000, "Offset outside local region");
                    if (!Corridor(index, p, out var column)) continue;
                    Check(!TideLunarRoute.Inside(p) && TideLunarSite.Gravity(p).sqrMagnitude == 0 &&
                        !column.Intersects(TideOrbitalClearance.Endurance) &&
                        !TideAsteroidLayout.Fields.Any(b => b.Intersects(column)), "Terrain conflict");
                    Check(index == Endurance ? p.y == 2001 : p.y == TideExpeditionLayout.Height &&
                        TideExpeditionLayout.At(p) == index &&
                        !column.Intersects(new Bounds(TideExpeditionLayout.Landmark(index), Vector3.one * 48)),
                        "Wrong height or installation collision");
                    Check(positions.All(previous => Separated(p, previous)), "Two chart locations conflict");
                    if (clear++ == 0) first = p;
                }
                Check(clear >= 2, "No reserve slot available at site " + index);
                positions.Add(first);
                minimum = Math.Min(minimum, clear);
            }
            Console.WriteLine($"PASS 9 concurrent paid mounts at both altitudes, {minimum}+ alternative positions, legacy={legacy}");
        }
        Check(!Separated(Vector3.zero, new(249, 1200, 0)) && Separated(Vector3.zero, new(250,0,0)),
            "Native planar spacing");

        using var game = ModuleDefinition.ReadModule(typeof(OrbitalLaunchMountPayload).Assembly.Location);
        using var tests = ModuleDefinition.ReadModule(typeof(TideExpeditionPayload).Assembly.Location);
        static string[] Calls(ModuleDefinition assembly, Type type, string method) => assembly.GetType(type.FullName)
            .Methods.Single(m => m.Name == method).Body.Instructions.Where(i => i.Operand is MethodReference)
            .Select(i => ((MethodReference)i.Operand).Name).ToArray();
        static void Ordered(string[] calls, params string[] expected)
        {
            int current = -1;
            foreach (string name in expected)
            {
                current = Array.IndexOf(calls, name, current + 1);
                Check(current >= 0, "Missing or out of order " + name);
            }
        }
        Ordered(Calls(game, typeof(RocketPayloadBay), "CanProgressAction"), "get_OnOff", "get_Powered", "get_IsOpen", "CanDeploy");
        Ordered(Calls(game, typeof(RocketPayloadBay), "OnServerTick"), "get_DeployProgress", "OnDeploy", "set_DeployProgress");
        Ordered(Calls(game, typeof(DeliveryPayload), "CanDeploy"), "CanMountDeploy");
        Ordered(Calls(game, typeof(OrbitalLaunchMountPayload), "OnDeploy"), "CanDeploy", "TryGetFreeDeployPosition", "Create", "Destroy");
        Ordered(Calls(game, typeof(LaunchMount), "OnAssignedReference"), "get_RunSimulation", "Create", "set_SpaceMapNode");
        Ordered(Calls(game, typeof(Rocket), "get_IsManned"), "get_Internals", "get_Occupant");
        Ordered(Calls(game, typeof(OnServer), "Destroy"), "DestroyGameObject", "set_BeingDestroyed");
        Ordered(Calls(tests, typeof(TideExpeditionPayload), "Release"), "Destination", "get_RunSimulation", "get_IsClient",
            "Eligible", "get_IsOpen", "get_DeployProgress", "get_RocketMode", "TryPosition", "Create",
            "get_SpaceMapNode", "UpdateBuildStateAndVisualizer", "get_IsStructureCompleted", "RenameThing", "Destroy");
        Console.WriteLine("PASS native bay power, open door, timed server deployment, occupied-seat check and landing node registration");
    }
}
