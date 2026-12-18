using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using HarmonyLib;
using MillersTide;
using Mono.Cecil;
using Objects.Rockets;
using UnityEngine;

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

    private static SpaceMapNode Node(NodeType type, SpaceMapNode parent = null, float distance = 0f)
    {
        var node = (SpaceMapNode)RuntimeHelpers.GetUninitializedObject(typeof(SpaceMapNode));
        typeof(SpaceMapNode).GetField("<NodeType>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(node, type);
        typeof(SpaceMapNode).GetField(nameof(node.ChildConnections)).SetValue(node, new List<NodeConnection>());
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
