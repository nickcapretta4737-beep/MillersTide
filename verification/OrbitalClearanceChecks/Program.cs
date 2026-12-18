// dotnet run --project verification/OrbitalClearanceChecks -c Release
using Mono.Cecil;
using Mono.Cecil.Cil;
using Objects.Rockets;
using System.Xml.Linq;
using UnityEngine;

namespace MillersTide;

internal static class TidePlugin { internal const string ModId = "test", WorldId = "MillerTide"; }
internal static class WorldManager { internal static string CurrentWorldId = TidePlugin.WorldId; }

internal static class Program
{
    static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }

    static void CheckInstalledGame()
    {
        using var game = ModuleDefinition.ReadModule(typeof(OrbitalLaunchMountPayload).Assembly.Location);
        var recipes = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "rocketmanufactory.xml"))
            .Descendants("PrefabName").Select(e => e.Value).ToHashSet();
        Check(recipes.Contains("ItemKitLaunchMountOrbital") && recipes.Contains("ItemKitOrbitalLaunchMountPayload"),
            "Missing native mount or payload recipe");
        var pad = game.GetType(typeof(LaunchMount).FullName);
        var construct = pad.Methods.Single(m => m.Name == "CanConstruct").Body.Instructions;
        var orbital = construct.Single(i => i.Operand is FieldReference { Name: "isOrbital" });
        Check(orbital.Next.OpCode.Code is Code.Brtrue or Code.Brtrue_S && orbital.Next.Operand is Instruction bypass &&
            construct.Any(i => i.Offset > orbital.Offset && i.Offset < bypass.Offset &&
                i.Operand is FieldReference { Name: "PlacementRequiresMultipleSupportPillars" }) &&
            !construct.Any(i => i.Operand is MethodReference { Name: "get_LowOrbitPlayableBounds" }),
            "Recheck native orbital manual placement and altitude restrictions");
        foreach (string stage in new[] { "OnAssignedReference", "OnFinishedLoad" })
            Check(pad.Methods.Single(m => m.Name == stage).Body.Instructions.Any(i =>
                i.Operand is MethodReference { Name: "Create" } call && call.DeclaringType.Name == "SpaceMapNode"),
                "Missing native launch node registration at " + stage);
        var payload = game.GetType(typeof(OrbitalLaunchMountPayload).FullName);
        MethodDefinition Method(string name) => payload.Methods.Single(m => m.Name == name);
        var sample = Method("TryGetFreeDeployPosition");
        var clear = Method("IsClearOfStructures");
        Check(clear.IsStatic && clear.IsPrivate && clear.ReturnType.FullName == "System.Boolean" &&
            clear.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(["UnityEngine.Vector3", "UnityEngine.Bounds"]),
            "Native candidate check changed signature");
        Check(clear.Body.Instructions.Count(i => i.Operand is 100f) == 2 &&
            clear.Body.Instructions.Any(i => i.Operand is MethodReference { Name: "CheckBox" }),
            "Recheck native orbital column dimensions");
        foreach (string name in new[] { "CanDeploy", "OnDeploy" })
            Check(Method(name).Body.Instructions.Any(i => i.Operand == sample), name + " skipped random candidate sampling");
        var check = sample.Body.Instructions.Single(i => i.Operand == clear);
        Check(check.Next.OpCode.Code is Code.Brfalse or Code.Brfalse_S &&
            check.Next.Operand is Instruction retry && retry.Offset > check.Offset &&
            sample.Body.Instructions.Any(i => i.Offset > retry.Offset && i.Operand is Instruction dest &&
                dest.Offset < check.Offset), "Rejected candidate no longer retries");
        Check(sample.Body.Instructions.Any(i => i.Operand is MethodReference { Name: "get_LowOrbitPlayableBounds" }),
            "Native random deployment bounds changed");
        Check(sample.Body.Instructions.Any(i => i.Operand is MethodReference { Name: "IsClearOfOtherMounts" }) &&
            Method("OnDeploy").Body.Instructions.Any(i => i.Operand is "StructureLaunchMountOrbital"),
            "Missing native orbital spacing or mount prefab");
        Console.WriteLine("PASS native manual kit, node registration, payload prefab, spacing, column and retries");
    }

    static void CheckEndurance()
    {
        var plan = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "MillerTideOrbitalStation.xml"))
            .Descendants("Structure").ToArray();
        Check(plan.Length > 0, "Missing Endurance blueprint");
        var ring = TideOrbitalClearance.Endurance;
        var inner = ring.extents - Vector3.one;
        foreach (var structure in plan)
        {
            var offset = structure.Element("SpawnPosition").Element("Offset");
            var p = new Vector3((float)offset.Attribute("x"), (float)offset.Attribute("y"), (float)offset.Attribute("z"));
            var d = p - ring.center;
            Check(Math.Abs(d.x) <= inner.x && Math.Abs(d.y) <= inner.y && Math.Abs(d.z) <= inner.z,
                "Endurance outside exclusion at " + p);
        }
        Bounds orbit = new(new Vector3(0, 2000, 0), new Vector3(4096, 1000, 4096));
        Check(!Clear(new Vector3(1, 2001, 1), orbit), "Offscreen walkway clearance changed");
        foreach (var side in new[] { Vector3.left, Vector3.right })
        {
            var edge = ring.center + side * ring.extents.x;
            Check(!Clear(edge + side * 100f, orbit), "Missed Endurance edge " + edge.x);
            Check(Clear(edge + side * 101f, orbit), "Excessive exclusion near Endurance edge " + edge.x);
        }
        Console.WriteLine($"PASS offscreen Endurance clearance covers all {plan.Length} structures");
    }

    static bool Clear(Vector3 candidate, Bounds orbit, bool native = true)
    {
        TideOrbitalClearance.CheckCandidate(candidate, orbit, ref native);
        return native;
    }

    static void Main()
    {
        CheckInstalledGame();
        CheckEndurance();
        foreach (bool legacy in new[] { false, true })
        foreach (float ceiling in new[] { 2500f, 3500f })
        {
            TideLunarSite.SelectLayout(legacy);
            Bounds orbit = new();
            orbit.SetMinMax(new(-2048, 1500, -2048), new(2048, ceiling, 2048));
            Vector3 globe = TideLunarProjection.OrbitalCenter;
            Vector3 exit = TideLunarRoute.Destination(TideLunarRoute.Trip.Depart);
            Vector3 free = new(101, 1900, 101);
            WorldManager.CurrentWorldId = "Mars";
            Check(Clear(globe, orbit) && !Clear(free, orbit, false), "Changed another world");
            WorldManager.CurrentWorldId = TidePlugin.WorldId;
            Check(!Clear(free, orbit, false) && Clear(free, orbit), "Lost native rejection or blocked open sky");
            foreach (Bounds rock in TideAsteroidLayout.Fields)
                Check(!Clear(new Vector3(rock.max.x + 100f, 2200, rock.max.z + 100f), orbit),
                    "Missed edge of asteroid " + rock.center);
            Check(!Clear(globe, orbit) && !Clear(exit + new Vector3(-149, 0, 149), orbit),
                "Blocked approach or return slot");
            Check(Clear(TideLunarSite.Center, orbit) == (!legacy && ceiling == 2500),
                "Wrong Moon in this vertical band");

            // Sample every 20 m inside the native 250 m margins. Preserve
            // ample open sky for the game's normal 100-attempt search.
            int total = 0, available = 0;
            for (int x = -1797; x < 1798; x += 20)
            for (int z = -1797; z < 1798; z += 20)
            {
                total++;
                if (Clear(new Vector3(x, 2001, z), orbit)) available++;
            }
            Check(available > total / 3, "Too much orbital space reserved");
            Console.WriteLine($"PASS legacy={legacy}, ceiling={ceiling}, terrain-clear samples {available}/{total}");
        }

        // Isolate the transfer geometry above the asteroids. A bounding
        // square would incorrectly reserve the diagonal corners.
        var upper = new Bounds(new Vector3(0, 2550, 0), new Vector3(4096, 700, 4096));
        Vector3 center = TideLunarProjection.OrbitalCenter;
        Check(!Clear(center + Vector3.right * (TideLunarRoute.EntryRadius + 100), upper) &&
            Clear(center + Vector3.right * (TideLunarRoute.EntryRadius + 101), upper) &&
            Clear(center + new Vector3(450, 0, -450), upper), "Globe sphere/column boundary");
        var back = TideLunarRoute.Destination(TideLunarRoute.Trip.Depart);
        Check(!Clear(back - Vector3.right * 149, upper) && Clear(back - Vector3.right * 151, upper),
            "Return clearance width");
        Console.WriteLine("PASS spherical approach and return-slot boundaries");
    }
}
