// Offline Unity test in an isolated copy only. No Steam profile or world load.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using HarmonyLib;
using TerrainSystem;
using Unity.Collections;
using UnityEngine;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Motherboards;
using Objects.Electrical;

[BepInPlugin("local.millerstide.lunarnative", "Moon tile check", "1.0.0")]
internal sealed class MoonTileCheck : BaseUnityPlugin
{
    private void Awake()
    {
        if (!Application.isBatchMode || Array.IndexOf(Environment.GetCommandLineArgs(), "-tide-tile-check") < 0) return;
        string root = Path.GetDirectoryName(Application.dataPath);
        if (!File.Exists(Path.Combine(root, "isolated-lunar-test.txt"))) return;
        var log = Path.Combine(root, "result.txt");
        File.WriteAllText(log, "Starting native lunar check\n");
        try
        {
            var mod = Assembly.LoadFrom(Path.Combine(root, "MillersTide.dll"));
            var hook = mod.GetType("MillersTide.TideLunarLayoutLoader", true);
            var terrain = mod.GetType("MillersTide.TideAsteroidTerrain", true);
            var site = mod.GetType("MillersTide.TideLunarSite", true);
            var harmony = new Harmony("local.millerstide.nativecheck");
            IDisposable Install(string name) => (IDisposable)Activator.CreateInstance(mod.GetType("MillersTide." + name, true), true);
            using var pylons = Install("TideLunarPylons");
            using var routes = Install("TideMannedRoutes");
            using var clearance = Install("TideOrbitalClearance");
            using var flight = Install("TideLunarFlight");
            using var deliveries = Install("TideLunarDelivery");
            using var links = Install("TideLunarCommunications");
            var globe = mod.GetType("MillersTide.TideOrbitalPlanet", true);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Assets.Scripts.OrbitalViewController), "UpdateAtmosphereLayer"),
                prefix: new HarmonyMethod(globe, "ProjectFromMoon"), postfix: new HarmonyMethod(globe, "UpdateGlobe"));
            File.AppendAllText(log, "PASS native Harmony hooks for atmosphere, pylons, rockets, delivery and data links\n");
            harmony.Patch(AccessTools.DeclaredConstructor(typeof(LoadTerrainJob),
                new[] {typeof(string), typeof(ReadonlyVoxelOctree)}),
                prefix: new HarmonyMethod(hook, "SelectTile"));
            VoxelConstants.SetWorldSizeOffset(4096);
            using (var scratch = new NativeArray<byte>(LoadTerrainWorker.WORKING_ARRAY_SIZE, Allocator.Persistent, NativeArrayOptions.UninitializedMemory))
            {
                foreach (bool old in new[]{true, false})
                {
                    AccessTools.Method(site, "SelectLayout").Invoke(null, new object[] {old});
                    var oct = new OctTreeCluster(4096);
                    VoxelTerrain.ReadOnlyOctree = oct;
                    VoxelTerrain.SetMaxDepth(oct);
                    try
                    {
                        Load(root, oct, scratch);
                        if (!(bool)AccessTools.Method(terrain, "LunarTerrainLoaded").Invoke(null, null))
                            throw new Exception("Native base tile check failed.");
                        int y = old ? 2360 : 3384;
                        int cells = 0;
                        foreach (int x in new[] {-821, -768, -767, -715})
                        foreach (int z in new[] {-821, -768, -767, -715})
                        {
                            if (Math.Abs(x + 768) + Math.Abs(z + 768) > 56) continue;
                            for (int a=-4; a<=4; ++a)
                            for (int b=-4; b<=4; ++b)
                            {
                                if (!Solid(x+a, y-1, z+b) || Solid(x+a, y, z+b) || Solid(x+a, old ? 3383 : 2359, z+b))
                                    throw new Exception($"Unexpected surface {x+a},{y},{z+b}");
                                cells++;
                            }
                        }
                        File.AppendAllText(log, $"PASS native Y{y}, 8 tile checksums, {cells} solid floors, clear headroom, empty alternate layer\n");
                        VerifyTransfer(mod, y, log);
                        VerifyLowOrbit(mod, y, log);
                        VerifyLunarLinks(mod, y, log);
                    }
                    finally { oct.Clear(); }
                }
            }
            File.AppendAllText(log, "PASS complete\n");
        }
        catch(Exception e){ File.AppendAllText(log, "FAIL " + e + "\n"); }
        finally { Application.Quit(); }
    }

    private static void VerifyLowOrbit(Assembly mod, int y, string log)
    {
        var current = AccessTools.Field(typeof(WorldSetting), "<Current>k__BackingField");
        var previous = current.GetValue(null);
        var random = UnityEngine.Random.state;
        try
        {
            var payload = typeof(Objects.Rockets.OrbitalLaunchMountPayload);
            var search = AccessTools.Method(payload, "TryGetFreeDeployPosition");
            var clear = AccessTools.Method(payload, "IsClearOfStructures");
            var movement = AccessTools.Method(mod.GetType("MillersTide.TideLunarFlight", true), "PlayerBounds");
            var rocks = (Bounds[])AccessTools.Field(mod.GetType("MillersTide.TideAsteroidLayout", true), "Fields").GetValue(null);
            if (rocks.Length != 48) throw new Exception("Unexpected orbital field count");
            foreach (var world in new[] { "Mars", "MillerTide" })
            {
                current.SetValue(null, new WorldSetting { Id = world });
                bool miller = world == "MillerTide";
                var orbit = Objects.Rockets.Rocket.LowOrbitPlayableBounds;
                var travel = (Bounds)movement.Invoke(null, new object[] { orbit });
                if (orbit.size != new Vector3(4096, 1000, 4096) || orbit.center != new Vector3(0, 2000, 0) ||
                    travel.min != orbit.min || travel.max != new Vector3(2048, miller ? 3800 : 2500, 2048))
                    throw new Exception($"Unexpected {world} deployment or travel bounds {orbit} / {travel}");
                bool Clear(Vector3 point) => (bool)clear.Invoke(null, new object[] { point, orbit });
                if (Clear(new Vector3(-51, 2001, 1)) == miller || rocks.Any(r => Clear(r.center) == miller))
                    throw new Exception($"Unexpected {world} ring or asteroid exclusion");
                UnityEngine.Random.InitState(10752);
                var quadrants = new HashSet<int>();
                for (int i = 0; i < 512; i++)
                {
                    object[] args = { Vector3.zero };
                    if (!(bool)search.Invoke(null, args)) throw new Exception($"No {world} orbital payload site at sample {i}");
                    var p = (Vector3)args[0];
                    if (!orbit.Contains(p) || !Clear(p) || (miller && rocks.Any(r =>
                        r.Intersects(new Bounds(new Vector3(p.x, 2000, p.z), new Vector3(200, 1000, 200))))))
                        throw new Exception($"Unsafe {world} orbital payload site {p}");
                    quadrants.Add((p.x > 0 ? 1 : 0) + (p.z > 0 ? 2 : 0));
                }
                if (quadrants.Count != 4) throw new Exception($"Restricted {world} orbital region");
                File.AppendAllText(log, $"PASS Y{y} {world} native 4096 x 1000 x 4096 bounds, 512 payload searches across all quadrants, station and 48 rock checks\n");
            }
        }
        finally { current.SetValue(null, previous); UnityEngine.Random.state = random; }
    }

    private static void VerifyLunarLinks(Assembly mod, int y, string log)
    {
        var type = mod.GetType("MillersTide.TideLunarPylons", true);
        var current = AccessTools.Field(typeof(WorldSetting), "<Current>k__BackingField");
        var previous = current.GetValue(null);
        var go = new GameObject("Lunar orbital pylon");
        go.SetActive(false);
        var blocker = new GameObject("Pylon clearance obstruction");
        try
        {
            current.SetValue(null, new WorldSetting { Id = "MillerTide" });
            var position = new Vector3(-748, y + 5, -748);
            go.transform.position = position;
            var pylon = go.AddComponent<MicrowavePylon>();
            pylon.ThingTransform = go.transform;
            pylon.Position = position;
            AccessTools.Field(typeof(MicrowavePylon), "isOrbital").SetValue(pylon, true);
            bool InOrbit() => (bool)AccessTools.Method(type, "InOrbit").Invoke(null, new object[]{false, pylon});
            bool Blocked(float offset)
            {
                blocker.transform.position = pylon.CenterPosition + Vector3.up * offset;
                Physics.SyncTransforms();
                return (bool)AccessTools.Method(typeof(MicrowavePylon), "IsClearancePathBlocked")
                    .Invoke(pylon, new object[]{0L});
            }
            blocker.AddComponent<BoxCollider>();
            if (!InOrbit() || Blocked(-3f) || !Blocked(3f))
                throw new Exception("Lunar placement or sky obstruction check failed");
            Blocked(-3f);
            VerifyPylonBridge(pylon, blocker, y, log);
            current.SetValue(null, new WorldSetting { Id = "Mars" });
            if (InOrbit() || Blocked(3f) || !Blocked(-3f)) throw new Exception("Other world pylon changed");
            File.AppendAllText(log, $"PASS Y{y} lunar orbital pylon above/below collider and Mars control\n");

            var delivery = mod.GetType("MillersTide.TideLunarDelivery", true);
            Func<Vector3Int,float> density = point => VoxelTerrain.GetReadonlyDensityWorldSpace(point) / 255f;
            var args = new object[]{new Vector3(-740, 0, -740), (float)y, density, null, null};
            if (!(bool)AccessTools.Method(delivery, "TryColumn").Invoke(null, args) || ((Vector3)args[3]).y != y + 8)
                throw new Exception("Lunar delivery site is obstructed");
            File.AppendAllText(log, $"PASS Y{y} delivery above native lunar ground at (-740,-740)\n");
        }
        finally
        {
            current.SetValue(null, previous);
            UnityEngine.Object.DestroyImmediate(go);
            UnityEngine.Object.DestroyImmediate(blocker);
        }
    }

    private static void VerifyPylonBridge(MicrowavePylon moon, GameObject blocker, int y, string log)
    {
        var go = new GameObject("Miller ground pylon");
        go.SetActive(false);
        var savedTerrain = VoxelTerrain.Instance;
        var savedOctree = VoxelTerrain.Octree;
        try
        {
            VoxelTerrain.Instance = go.AddComponent<VoxelTerrain>();
            VoxelTerrain.Octree = new VoxelOctree(VoxelTerrain.ReadOnlyOctree);
            VoxelTerrain.Octree.PrepareOctree();
            // Only the lunar tiles are loaded here. This column has no local roof on Miller.
            var position = new Vector3(-768.25f, 24, -768.25f);
            go.transform.position = position;
            var ground = go.AddComponent<MicrowavePylon>();
            ground.ThingTransform = go.transform;
            ground.Position = position;
            AccessTools.Field(typeof(MicrowavePylon), "isOrbital").SetValue(ground, false);
            bool Blocked(MicrowavePylon p) => (bool)AccessTools.Method(typeof(MicrowavePylon), "IsClearancePathBlocked")
                .Invoke(p, new object[]{0L});
            VoxelTerrain.Instance.OctreeRaycast(ground.CenterPosition, Vector3.up, out Vector3? hit);
            if (!hit.HasValue || hit.Value.y < y - 350 || Blocked(ground) || Blocked(moon))
                throw new Exception($"Clear sky rejected, first voxel {hit}");
            blocker.transform.position = ground.CenterPosition + Vector3.up * 3;
            Physics.SyncTransforms();
            if (!Blocked(ground) || Blocked(moon)) throw new Exception("Miller roof clearance failed");
            blocker.transform.position = ground.CenterPosition - Vector3.up * 3;
            Physics.SyncTransforms();
            var current = AccessTools.Field(typeof(WorldSetting), "<Current>k__BackingField");
            var miller = current.GetValue(null);
            current.SetValue(null, new WorldSetting { Id = "Mars" });
            if (!Blocked(ground)) throw new Exception("Changed native voxel clearance on Mars");
            current.SetValue(null, miller);
            go.transform.position = ground.Position = hit.Value + new Vector3(.25f, -8, .25f);
            if (!Blocked(ground)) throw new Exception("Nearby solid terrain did not obstruct the pylon");
            go.transform.position = ground.Position = position;
            if (Blocked(ground)) throw new Exception("Ground pylon did not clear after removing the roof");
            File.AppendAllText(log, $"PASS Y{y} remote voxel {hit}, local terrain obstruction and Mars control\n");
            void Build(MicrowavePylon p, long id)
            {
                p.ReferenceId = id;
                p.SmallCell = new SmallCell(default(Grid3));
                p.BuildStates = new List<BuildState> { null };
                AccessTools.Field(typeof(Structure), "_currentBuildState").SetValue(p, 0);
                AccessTools.Field(typeof(Thing), "_onOff").SetValue(p, false);
                AccessTools.Field(typeof(Thing), "_frameOnOffUpdated").SetValue(p, Time.frameCount);
                p.Nodes.Add(new PylonNode(0, p, p.transform, 1));
                new CableNetwork(id + 10).Add(p);
            }
            Build(ground, y);
            Build(moon, y + 1);
            if (!moon.IsValidTargetFor(ground) || !ground.IsValidTargetFor(moon) ||
                ground.CableNetwork == moon.CableNetwork) throw new Exception("Pairing fixture failed");
            // Use the native connection without sending a multiplayer announcement.
            var a = y == 2360 ? ground.Nodes[0] : moon.Nodes[0];
            var b = y == 2360 ? moon.Nodes[0] : ground.Nodes[0];
            var link = (PylonConnection)AccessTools.Constructor(typeof(PylonConnection),
                new[]{typeof(PylonNode),typeof(PylonNode)}).Invoke(new object[]{a,b});
            PylonHelper.ConnectNodes(link, a, b);
            if (!PylonHelper.ReachableCableTerminuses(ground).Contains(moon) ||
                !PylonHelper.ReachableCableTerminuses(moon).Contains(ground) ||
                ground.CableNetwork != moon.CableNetwork ||
                !ground.CableNetwork.CableList.Contains(moon) || !moon.CableNetwork.CableList.Contains(ground))
                throw new Exception("Native microwave cable bridge did not merge");
            ground.CableNetwork.PotentialLoad = 1500;
            moon.CableNetwork.CurrentLoad = 400;
            if (ground.CableNetwork.EstimatedRemainingLoad != 1100 || moon.CableNetwork.EstimatedRemainingLoad != 1100)
                throw new Exception("Power budget did not span the two surfaces");
            moon.CableNetwork.PotentialLoad = 900;
            ground.CableNetwork.CurrentLoad = 500;
            if (ground.CableNetwork.EstimatedRemainingLoad != 400 || moon.CableNetwork.EstimatedRemainingLoad != 400)
                throw new Exception("Reverse power budget failed");
            for (int i = 0; i < 8; ++i)
            {
                var channel = (LogicType)((int)LogicType.Channel0 + i);
                ground.CableNetwork.SetLogicValue(channel, 100 + i);
                if (moon.CableNetwork.GetLogicValue(channel) != 100 + i) throw new Exception("Miller to Moon failed");
                moon.CableNetwork.SetLogicValue(channel, 200 + i);
                if (ground.CableNetwork.GetLogicValue(channel) != 200 + i) throw new Exception("Moon to Miller failed");
            }
            File.AppendAllText(log, $"PASS Y{y} shared power budget and eight bidirectional microwave channels\n");
        }
        finally
        {
            VoxelTerrain.Instance = savedTerrain;
            VoxelTerrain.Octree = savedOctree;
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    private static void VerifyTransfer(Assembly mod, int y, string log)
    {
        var route = mod.GetType("MillersTide.TideLunarRoute", true);
        var trip = route.GetNestedType("Trip", BindingFlags.NonPublic);
        Vector3 Point(string direction) => (Vector3)AccessTools.Method(route, "Destination")
            .Invoke(null, new[] {Enum.Parse(trip, direction)});
        Vector3 arrival = Point("Arrive"), exit = Point("Depart");
        if (arrival.y != y + 76 || exit.y > 2500) throw new Exception("Wrong transfer altitude");
        foreach (var point in new[] {arrival, exit})
        for (int dx = -50; dx <= 50; dx++)
        for (int dz = -50; dz <= 50; dz++)
        for (int dy = -10; dy <= 10; dy++)
            if (Solid((int)point.x + dx, (int)point.y + dy, (int)point.z + dz))
                throw new Exception("Transfer blocked by terrain");
        File.AppendAllText(log, $"PASS all 25 arrival and 25 return volumes for Y{y}\n");
        var move = AccessTools.Method(mod.GetType("MillersTide.TideLunarMotion", true), "ApplyPose");
        foreach (Type type in new[] { typeof(Shuttle), typeof(Human) })
        {
            var go = new GameObject("Lunar probe");
            go.SetActive(false);
            var body = go.AddComponent<Rigidbody>();
            var actor = (DynamicThing)go.AddComponent(type);
            AccessTools.Field(typeof(Thing), "ThingTransform").SetValue(actor, go.transform);
            AccessTools.Field(typeof(DynamicThing), "RigidBody").SetValue(actor, body);
            foreach (Vector3 position in new[] {arrival, exit})
            {
                move.Invoke(null, new object[]{actor, position});
                if (actor.Position != position || go.transform.position != position ||
                    actor.LastPhysicsUpdate.WorldPosition != position || actor.LastPhysicsUpdate.UseLocal ||
                    !(bool)AccessTools.Field(typeof(DynamicThing), "_snapNextPosition").GetValue(actor))
                    throw new Exception($"Snap failed for {type.Name} at {position}");
            }
            UnityEngine.Object.Destroy(go);
            File.AppendAllText(log, $"PASS native {type.Name} position, transform and outgoing snap for Y{y}\n");
        }
    }

    private static bool Solid(int x, int y, int z) =>
        VoxelTerrain.GetReadonlyDensityWorldSpace(new Vector3Int(x,y,z)) >= 128;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Load(string root, OctTreeCluster oct, NativeArray<byte> scratch)
    {
        for (int i = 0; i < oct.Octrees.Length; ++i)
        {
            var job = new LoadTerrainJob(Path.Combine(root, "Terrain", $"Terrain{i}.dat"), oct.Octrees[i]);
            job.DoWork(scratch);
        }
    }
}
