using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using HarmonyLib;
using MillersTide;
using Mono.Cecil;
using Objects.Rockets;
using UnityEngine;
using Mount = MillersTide.LaunchMount;
using World = MillersTide.WorldManager;

internal static class LunarRockets
{
    private static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }

    internal static void CheckRoutes()
    {
        var sky = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "MillerTideCelestials.xml"));
        var chart = sky.Root.Element("SpaceMap");
        Check((string)chart.Attribute("Id") == "MillerTideSpaceMap" &&
            (bool)chart.Element("Entry").Attribute("IsCharted") &&
            (bool)chart.Element("LowOrbitHub").Attribute("IsCharted"), "Missing charted route");

        // Build a minimal in-memory graph with the installed game's own node,
        // edge and pathfinding implementations. Do not register nodes in a save.
        var entry = Node(NodeType.Entry);
        var hub = Node(NodeType.LowOrbitHub, entry, 1f);
        var surface = Node(NodeType.LaunchPad, entry, (float)chart.Attribute("OrbitDistance"));
        var alternate = Node(NodeType.LaunchPad, entry, (float)chart.Attribute("OrbitDistance"));
        var moon = Node(NodeType.LowOrbitLaunchPad, hub, 200f);
        // The starter route must work before anyone builds an orbital pad.
        Route(surface, entry, hub, moon);
        Route(moon, hub, entry, surface);
        Route(moon, hub, entry, alternate);
        var manual = Node(NodeType.LowOrbitLaunchPad, hub, 200f);
        var payload = Node(NodeType.LowOrbitLaunchPad, hub, 200f);
        foreach (var orbital in new[] { manual, payload })
        {
            Check(Rocket.IsValidMannedTarget(orbital), "Native crew cannot select orbital pad");
            Route(moon, hub, orbital);
            Route(orbital, hub, moon);
            Route(surface, entry, hub, orbital);
            Route(orbital, hub, entry, surface);
        }
        Route(manual, hub, payload);
        Route(payload, hub, manual);
        Check(!SpaceMapPathFinder.GetNextConnection(surface, Node(NodeType.LowOrbitLaunchPad), out _, out _),
            "An orphaned launch mount should be unreachable");
        Console.WriteLine("PASS native Miller ↔ Moon routes with no station pad, plus manual and payload orbital pads");
        CheckCrewTargets(chart, entry, hub, surface, alternate, moon, manual, payload);

        foreach (bool legacy in new[] {true, false})
        {
            TideLunarSite.SelectLayout(legacy);
            var mount = TideLunarSite.Spawn + new Vector3(53f, 3f, 1f);
            float height = TideMannedRoutes.ApproachHeight(1000f, mount);
            Check(height >= 240f && height + mount.y <= TideLunarFlight.Ceiling - 128f,
                $"Unsafe physical approach at {mount.y}");
            Check(height == (legacy ? 1000f : 285f), "Only trim the height that exceeds the lunar ceiling");
            Check(TideMannedRoutes.ApproachHeight(150f, mount) == 150f, "Raised a lower flight limit");
            foreach (var other in new[]{ new Vector3(1,2003,1), new Vector3(69,23,13), new Vector3(1600,2500,1700) })
                Check(TideMannedRoutes.ApproachHeight(1000f, other) == 1000f, "Changed open approach");
            foreach (int y in new[] { 1500, 1751, 2001, 2249, 2500, 3251, 3387, 3500 })
            {
                var open = new Vector3(1600, y, 1700);
                float cap = TideMannedRoutes.ApproachHeight(1000f, open);
                Check(cap == Math.Min(1000f, TideLunarFlight.Ceiling - 128f - y), "Open orbit at Y=" + y);
                if (y >= TideLunarSite.Layer) continue;
                foreach (int offset in new[] { 0, 500, 900, 1035 })
                {
                    var below = new Vector3(-768 + offset, y, -768);
                    float room = TideMannedRoutes.ApproachHeight(1000f, below);
                    float margin = Math.Min(room, 128f);
                    Check(room > 0 && room <= 1000 && !TideLunarRoute.Inside(below + Vector3.up * (room + margin - 1)),
                        $"Clipped lunar underside at Y={y} and radius={offset}");
                    if (room < 1000)
                        Check(TideLunarRoute.Inside(below + Vector3.up * (room + margin + 1)), "Overlimited approach");
                    Check(TideMannedRoutes.ApproachHeight(150, below) == Math.Min(150f, room), "Shortened safe flight");
                }
            }
        }

        using var game = ModuleDefinition.ReadModule(typeof(Rocket).Assembly.Location);
        var rocket = game.GetType(typeof(Rocket).FullName);
        var landed = rocket.Methods.Single(m => m.Name == "OnLanded" && m.Parameters.Count == 1 &&
            m.Parameters[0].ParameterType.MetadataType == MetadataType.Boolean);
        foreach (string phase in new[] { "OnRocketStateUpdated", "OnFinishedLoad" })
        {
            var calls = rocket.Methods.Single(m => m.Name == phase).Body.Instructions
                .Select(i => i.Operand as MethodReference).ToList();
            int grid = calls.FindLastIndex(m => m?.Name == "AttachPartsToGrid");
            Check(grid >= 0 && calls.FindIndex(m => m?.FullName == landed.FullName) > grid,
                "Lunar mount completion must run after grid attachment in " + phase);
        }
        Console.WriteLine("PASS installed game calls OnLanded after grid attachment on touchdown and reload");
        foreach (var (name, method) in new[]
        {
            ("Rocket", "EnforceMannedTargetRestriction"), ("RocketAvionicsDevice", "SetTargetDestination"),
            ("UI.MapView", "IsInvalidMannedDestination"), ("UI.SelectedDestinationPanel", "IsInvalidMannedDestination")
        })
        {
            var calls = game.GetType("Objects.Rockets." + name).Methods.Single(m => m.Name == method)
                .Body.Instructions.Select(i => (i.Operand as MethodReference)?.Name).ToList();
            int crew = calls.IndexOf("get_IsManned");
            Check(crew >= 0 && calls.IndexOf("IsValidMannedTarget") > crew, "Missing crew-only destination check on " + name);
            if (name == "Rocket")
                Check(calls.Contains("get_RunSimulation") && calls.Contains("ChangeTarget"), "Host recheck no longer cancels a queued route");
        }
        Console.WriteLine("PASS native crew-only client, host and boarding destination checks");
        CheckRequestPath(game);
        var transform = typeof(TideMannedRoutes).GetMethod("AdjustPhysicalHeight", BindingFlags.Static | BindingFlags.NonPublic)
            .CreateDelegate<Func<IEnumerable<CodeInstruction>,MethodBase,IEnumerable<CodeInstruction>>>();
        foreach (string name in new[] { "OnRocketStateUpdated", "MoveToTarget" })
        {
            var method = rocket.Methods.Single(m => m.Name == name);
            var constants = method.Body.Instructions.Where(i => i.OpCode == Mono.Cecil.Cil.OpCodes.Ldc_R4 &&
                i.Operand is 1000f).ToArray();
            Check(constants.Length == (name == "MoveToTarget" ? 2 : 1) &&
                constants.All(i => i.Next.Operand is MethodReference { Name: "Min" } ||
                    i.Next.OpCode == Mono.Cecil.Cil.OpCodes.Add && i.Previous.Operand is FieldReference { Name: "y" }),
                "Unexpected native rocket height limits in " + name);
            var code = new List<CodeInstruction> { new(OpCodes.Ldc_R4, 1000f), new(OpCodes.Pop) };
            foreach (var constant in constants)
            {
                bool motion = name == "MoveToTarget";
                code.Add(motion ? new(OpCodes.Ldfld, typeof(Vector3).GetField("y")) : new(OpCodes.Ldloc_1));
                code.Add(new(OpCodes.Ldc_R4, 1000f));
                code.Add(motion ? new(OpCodes.Add) :
                    new(OpCodes.Call, typeof(Mathf).GetMethod("Min", new[]{typeof(float), typeof(float)})));
            }
            var patched = transform(code, typeof(Rocket).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic))
                .ToArray();
            Check(patched.Length == 2 + 5 * constants.Length && patched[1].opcode == OpCodes.Pop &&
                patched.Skip(2).Chunk(5).All(chunk =>
                chunk[1].operand is 1000f && chunk[2].opcode == OpCodes.Ldarg_0 &&
                chunk[3].opcode == OpCodes.Call && chunk[3].operand is MethodInfo {Name: "PhysicalHeight"}),
                "Missing physical height guard for " + name);
        }
        Console.WriteLine("PASS first approach, launch and landing height guards on both lunar layouts");
    }

    private delegate void CrewCheck(SpaceMapNode node, ref bool valid);

    private static void CheckRequestPath(ModuleDefinition game)
    {
        using var tests = ModuleDefinition.ReadModule(typeof(TideMannedRoutes).Assembly.Location);
        static List<string> Calls(ModuleDefinition module, string type, string method) =>
            module.GetType(type).Methods.Single(m => m.Name == method).Body.Instructions
                .Where(i => i.Operand is MethodReference)
                .Select(i => ((MethodReference)i.Operand).Name).ToList();
        var ui = Calls(game, "Objects.Rockets.UI.MapView", "SetTargetDestination");
        Check(ui.Contains("SelectedRocket") && ui.Contains("SetTargetDestination"), "Changed map selection API");
        var avionics = Calls(game, "Objects.Rockets.RocketAvionicsDevice", "SetTargetDestination");
        Check(avionics.IndexOf("get_IsOperable") >= 0 && avionics.IndexOf("get_IsOperable") < avionics.IndexOf("SendToServer")
            && avionics.IndexOf("IsValidMannedTarget") < avionics.IndexOf("ChangeTarget"), "Changed native dispatch path");
        var process = Calls(game, "Assets.Scripts.Networking.SetRocketTargetDestinationMessage", "Process");
        Check(process.Count(c => c == "Find") == 2 && process.Contains("SetTargetDestination"), "Changed host resolver");
        var selection = Calls(tests, typeof(TideMannedRoutes).FullName, "SelectTarget");
        Check(selection.Count(c => c == "SendToServer") == 1 && !selection.Contains("ChangeTarget") &&
              selection.Contains("SelectedRocket") && selection.Contains("CurrentDevice") &&
              selection.Contains("CurrentTarget") && selection.Contains("GetIsOperable"), "Unsafe chart click path");
        var receive = Calls(tests, typeof(TideMannedRoutes).FullName, "ReceiveTarget");
        Check(receive.Contains("CurrentDevice") && receive.Contains("CurrentTarget") &&
              !receive.Contains("ChangeTarget") && !receive.Contains("SendToServer"), "Host must keep normal validation");
        foreach (var (type, fields) in new[]
        {
            ("MapView", new[] { "_mapPanel" }),
            ("MapLocation", new[] { "_hovered" }),
            ("SelectedDestinationPanel", new[] { "_mapPanel", "_location", "_setDestinationButton" })
        })
            Check(fields.All(field => game.GetType("Objects.Rockets.UI." + type).Fields.Any(f => f.Name == field)),
                "Chart hook field mismatch in " + type);
        var view = typeof(Objects.Rockets.UI.MapView);
        foreach (var (name, read, replacement) in new[]
        {
            ("InitializeRocketIcons", "GetIsOperable", "CanShowIcon"),
            ("RocketIsConnected", "get_Rocket", "LinkedRocket")
        })
        {
            var original = view.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance);
            var lookup = typeof(RocketAvionicsDevice).GetMethod(read);
            var calls = game.GetType(view.FullName).Methods.Single(m => m.Name == name).Body.Instructions;
            Check(calls.Count(i => i.OpCode == Mono.Cecil.Cil.OpCodes.Callvirt &&
                i.Operand is MethodReference call && call.DeclaringType.FullName == typeof(RocketAvionicsDevice).FullName &&
                call.Name == read) == 1, "Native icon call changed in " + name);
            var body = calls.Select(i => i.Operand is MethodReference call && call.Name == read ?
                new CodeInstruction(OpCodes.Callvirt, lookup) : new CodeInstruction(OpCodes.Nop)).ToArray();
            var guarded = TideMannedRoutes.GuardIconRead(body, original).ToArray();
            Check(guarded.Length == calls.Count && guarded.Count(i => i.opcode == OpCodes.Call &&
                i.operand is MethodInfo method && method.Name == replacement) == 1, "Unexpected map icon rewrite");
        }
        Console.WriteLine("PASS installed map selection, native avionics dispatch, host validation and chart hook fields");
    }

    private static void CheckCrewTargets(XElement chart, SpaceMapNode entry, SpaceMapNode hub,
        SpaceMapNode surface, SpaceMapNode alternate, SpaceMapNode moon, SpaceMapNode mann, SpaceMapNode endurance)
    {
        var check = typeof(TideMannedRoutes).GetMethod("CheckCrewDestination", BindingFlags.Static | BindingFlags.NonPublic)
            .CreateDelegate<CrewCheck>();
        bool Accept(SpaceMapNode node)
        {
            bool valid = Rocket.IsValidMannedTarget(node);
            check(node, ref valid);
            return valid;
        }

        var map = (SpaceMap)RuntimeHelpers.GetUninitializedObject(typeof(SpaceMap));
        var data = (SpaceMapData)RuntimeHelpers.GetUninitializedObject(typeof(SpaceMapData));
        data.Id = (string)chart.Attribute("Id");
        typeof(SpaceMap).GetField("Data").SetValue(map, data);
        map.EntryNode = entry;
        map.LowOrbitHubNode = hub;
        map.Nodes = [entry, hub, surface, alternate, moon, mann, endurance];
        SpaceMap.Current = map;
        World.CurrentWorldId = TidePlugin.WorldId;
        World.Creative = false;

        Mount Attach(SpaceMapNode node, float height, string name)
        {
            var pad = new Mount { SpaceMapNode = node, IsOrbital = node.NodeType == NodeType.LowOrbitLaunchPad,
                Position = new(21, height, 35), DisplayName = name };
            typeof(SpaceMapNode).GetField("<Owner>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(node, pad);
            return pad;
        }

        var surfacePad = Attach(surface, 25, "Home");
        // The stock payload and the manually placed orbital kit share a
        // two-stage prefab. A node exists as soon as stage zero is placed.
        var delivered = Node(NodeType.LowOrbitLaunchPad, hub, 200f);
        map.Nodes.Add(delivered);
        var orbital = Attach(delivered, 2001, "Orbital Launch Mount");
        orbital.BuildStates = [0, 1];
        orbital.CurrentBuildStateIndex = 0;
        orbital.IsStructureCompleted = false;
        Check(!Accept(delivered) && TideMannedRoutes.MountProblem(map, delivered).Contains("Weld"),
            "Unfinished low-orbit fitting accepted or missing construction instructions");
        orbital.CurrentBuildStateIndex = 1;
        orbital.IsStructureCompleted = true;
        Check(Accept(delivered) && TideMannedRoutes.MountProblem(map, delivered) == null, "Finished payload delivery rejected");
        CheckTargetIdentity(map, delivered);
        Route(surface, entry, hub, delivered);
        Route(delivered, hub, entry, surface);
        var moonPad = Attach(moon, 3385, "Moon");
        moonPad.CurrentBuildStateIndex = 0;
        TideFirstLanding.Starter = moonPad;
        var mannPad = Attach(mann, 3241, "Mann");
        Check(Accept(null) && Accept(surface) && Accept(mann) && Accept(moon), "Valid return, arrival or cancellation blocked");
        Check(!Accept(endurance), "Unowned orbital node accepted");
        var endPad = Attach(endurance, 2001, "Endurance");
        endPad.CurrentBuildStateIndex = 1;
        Check(!Accept(endurance) && Accept(mann), "Occupied manufacturing stage counted as final weld");
        endPad.CurrentBuildStateIndex = 2;
        mannPad.CurrentBuildStateIndex = 0;
        Check(!Accept(mann) && Accept(endurance), "Finished pad elsewhere authorized Mann");
        TideFirstLanding.Starter = null;
        Check(!Accept(moon), "Ordinary Moon ghost accepted");
        mannPad.CurrentBuildStateIndex = 2;
        mannPad.IsStructureCompleted = false;
        Check(!Accept(mann), "Final stage marked incomplete");
        mannPad.IsStructureCompleted = true;
        mannPad.IsBroken = true;
        Check(!Accept(mann) && TideMannedRoutes.MountProblem(map, mann).Contains("Repair"), "Broken mount accepted");
        mannPad.IsBroken = false;
        mannPad.BeingDestroyed = true;
        Check(!Accept(mann), "Destroyed mount accepted");
        mannPad.BeingDestroyed = false;
        mannPad.SpaceMapNode = endurance;
        Check(!Accept(mann), "Wrong reciprocal owner accepted");
        mannPad.SpaceMapNode = mann;
        // A normal three-stage mount built at asteroid height still has an
        // Entry connection. The native joining client lacks the hub cache.
        var remote = Attach(alternate, 1923, "Asteroid");
        remote.Position = new(-1147, 1923, 1697);
        foreach (bool creative in new[] { false, true })
        foreach (bool joining in new[] { false, true })
        {
            World.Creative = creative;
            map.LowOrbitHubNode = joining ? null : hub;
            Check(Accept(alternate) && Accept(surface) && Accept(mann) && Accept(endurance) && Accept(delivered),
                "Working player pad blocked by altitude, game mode or missing hub cache");
            Route(entry, alternate);
            Route(surface, entry, alternate);
            Route(alternate, entry, surface);
            Route(alternate, entry, hub, mann);
            Route(mann, hub, entry, alternate);
            var link = hub.ParentConnection;
            hub.ParentConnection = null;
            Check(!Accept(mann), "Disconnected orbital hub accepted");
            hub.ParentConnection = link;
            remote.IsBroken = true;
            Check(!Accept(alternate), "Broken high-altitude launchpad accepted");
            remote.IsBroken = false;
        }
        map.LowOrbitHubNode = hub;
        World.Creative = false;
        Console.WriteLine("PASS player mount at 1923 m, same-type return routes and joining clients without a hub cache");
        surfacePad.CurrentBuildStateIndex = 1;
        TideFirstLanding.Starter = surfacePad;
        Check(!Accept(surface), "Old surface starter accepted as Moon ghost");
        surfacePad.CurrentBuildStateIndex = 2;
        TideFirstLanding.Starter = moonPad;

        foreach (var item in chart.Elements().Where(x => x.Name.LocalName is "Node" or "Entry"))
        {
            var site = item.Name == "Entry" ? entry : Node(NodeType.Static, entry, 100);
            if (site != entry) map.Nodes.Add(site);
            site.Data = (SpaceMapNodeData)RuntimeHelpers.GetUninitializedObject(typeof(SpaceMapNodeData));
            site.Data.Id = (string)item.Attribute("Id");
            World.Creative = false;
            Check(!Accept(site), "Free Survival crew stop at " + site.Data.Id);
            World.Creative = true;
            Check(Accept(site), "No Creative chart access to " + site.Data.Id);
        }
        Check(!Accept(hub), "Transit hub accepted as a stop");
        var deposit = Node(NodeType.Generated, entry, 50);
        deposit.Data = entry.Data;
        map.Nodes.Add(deposit);
        Check(!Accept(deposit), "Generated mining deposit accepted as a crew stop");
        World.Creative = false;
        World.CurrentWorldId = "Mars";
        Check(Accept(moon) && !Accept(entry), "Crew policy leaked into another world");
        SpaceMap.Current = null;
        TideFirstLanding.Starter = null;
        Console.WriteLine("PASS Survival, Creative, selected orbital mount, Moon exception, surface returns and cancellation");
    }

    private static void CheckTargetIdentity(SpaceMap map, SpaceMapNode pad)
    {
        const long id = 7654321;
        pad.ReferenceId = id;
        Referencable.Referencables.Add(id, pad);
        try
        {
            bool Current(SpaceMapNode node, long requested) => TideMannedRoutes.CurrentTarget(map, node, requested);
            Check(Current(pad, id) && Current(null, 0), "Current destination or explicit cancel blocked");
            Check(!Current(null, id) && !Current(pad, 0) && !Current(null, -1) && !Current(pad, id + 1),
                "Missing or mismatched request treated as a valid destination/cancel");
            pad.BeingDestroyed = true;
            Check(!Current(pad, id), "Destroyed target accepted");
            pad.BeingDestroyed = false;
            map.Nodes.Remove(pad);
            Check(!Current(pad, id), "Foreign chart node accepted");
            map.Nodes.Add(pad);
            Referencable.Referencables[id] = map.EntryNode;
            Check(!Current(pad, id), "Stale node ID accepted");
        }
        finally
        {
            Referencable.Referencables.Remove(id);
            pad.ReferenceId = 0;
        }
        Console.WriteLine("PASS live node ID, cancellation and stale, removed or unrelated destinations");
    }

    private static SpaceMapNode Node(NodeType type, SpaceMapNode parent = null, float distance = 0f)
    {
        var node = (SpaceMapNode)RuntimeHelpers.GetUninitializedObject(typeof(SpaceMapNode));
        typeof(SpaceMapNode).GetField("<NodeType>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(node, type);
        typeof(SpaceMapNode).GetField(nameof(node.ChildConnections)).SetValue(node, new List<NodeConnection>());
        typeof(SpaceMapNode).GetField("_isCharted", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(node, true);
        if (parent != null)
        {
            // Give the hub a fixed cost. Its native Standard multiplier needs
            // Unity's active difficulty, which is unavailable in a .NET test.
            var link = new NodeConnection(node, parent, distance, ConnectionType.Orbit, 0);
            node.ParentConnection = link;
            parent.ChildConnections.Add(link);
        }
        return node;
    }

    private static void Route(params SpaceMapNode[] nodes)
    {
        Check(SpaceMapPathFinder.GetNextConnection(nodes[0], nodes[^1], out var next, out var path) &&
            path.Count == nodes.Length - 1 && next.Destination == nodes[1], "Wrong first leg");
        for (int i = 1; i < nodes.Length; ++i)
            Check(path[^i].From == nodes[i - 1] && path[^i].Destination == nodes[i] &&
                path[^i].GetDistance() > 0, "Wrong leg " + i);
    }
}
