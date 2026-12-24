using MillersTide;
using Networks;
using Objects.Rockets;
using Objects.Structures;
using TerrainSystem;
using UnityEngine;

internal static class MountShelterChecks
{
    internal static void Run(Action<bool, string> check)
    {
        TideSchedule.SetMoonDate(new(0, 0, 0, 1200), 0);
        long king = Enumerable.Range(20, 20).Single(pass => TideSchedule.IsKingTide(pass));
        var pool = OcclusionManager.AllThings.Items;
        var density = VoxelTerrain.Density;
        var edits = VoxelTerrain.Octree.Edits;
        foreach (var normal in new[] { Vector3.right, Vector3.left })
        {
            var wave = new WaveImpact();
            string direction = normal == Vector3.right ? "+X" : "-X";
            void Reset()
            {
                OnServer.Destroyed.Clear();
                pool.Clear();
                Rocket.AllRockets.Clear();
                density.Clear();
                edits.Clear();
                GridController.World.RoomController.Sealed.Clear();
            }
            T Place<T>(T part, string prefab, Vector3 pivot, Vector3 offset = default) where T : Structure
            {
                part.ReferenceId = pool.Count + 100;
                part.PrefabName = prefab;
                part.Position = part.ThingTransform.position = pivot;
                part.CenterPosition = pivot + offset;
                pool.Add(part);
                return part;
            }
            void Hit(long pass)
            {
                wave.BeginWave();
                wave.Apply(normal, -22, 22, TideSchedule.SeaLevel, TideSchedule.HeightForPass(pass),
                    TideSchedule.PressureForPass(pass), pass);
            }

            Reset();
            var pivot = new Vector3(-7, 21, -13);
            var mount = Place(new LaunchMount(), "StructureLaunchMount", pivot, new(0, .67113f, 0));
            var parked = new RocketNetwork();
            parked.Rocket.SetCurrentNode(mount.SpaceMapNode);
            var high = Place(new Hull { RocketNetwork = parked }, "StructureFairingTypeA2", new(-7, 339, -13));
            parked.StructureList.Add(high);
            // The mount's base is at y=20. Give it live ground immediately beneath.
            for (int x = -8; x <= -7; x++)
            for (int z = -14; z <= -13; z++) density[new(x, 19, z)] = 255;
            var tower = Place(new RocketTower(), "StructureRocketTower", new(-7, 23, -13));
            var floating = Place(new LaunchMount(), "StructureLaunchMount", new(7, 21, 1));
            for (int x = 6; x <= 7; x++)
            for (int z = 0; z <= 1; z++) density[new(x, 17, z)] = 255;
            var orbital = Place(new LaunchMount(), "StructureLaunchMountOrbital",
                new(15, 21, -9), new(-.83231f, 0, 0));
            edits[new(15, 20, -9)] = 160;
            Hit(king);
            check(!mount.IsBeingDestroyed && !high.IsBeingDestroyed && parked.Rocket.CurrentNode == mount.SpaceMapNode &&
                parked.Rocket.RocketState == RocketState.OnLaunchMount && !parked.IsDeregistered,
                $"{direction} grounded mount preserves the parked ship's node through a King Tide");
            check(floating.IsBeingDestroyed && tower.IsBeingDestroyed && !orbital.IsBeingDestroyed,
                $"{direction} a gap and an exposed tower remain vulnerable, edited soil under the offset mount protects it");
            foreach (var cell in density.Keys) edits[cell] = 0;
            Hit(king + 1);
            check(mount.IsBeingDestroyed && parked.Rocket.CurrentNode == null && !high.IsBeingDestroyed,
                $"{direction} digging out the foundation exposes the mount on the next pass");

            Reset();
            var baseMount = Place(new LaunchMount(), "StructureLaunchMount", pivot, new(0, .67113f, 0));
            var rocket = new RocketNetwork();
            rocket.Rocket.SetCurrentNode(baseMount.SpaceMapNode);
            var hull = Place(new Hull { RocketNetwork = rocket }, "StructureEngineMountTypeA2", new(-7, 25, -13));
            rocket.StructureList.Add(hull);
            density[new(-8, 19, -14)] = 255;
            Hit(1);
            check(!baseMount.IsBeingDestroyed && hull.IsBeingDestroyed && rocket.IsDeregistered,
                $"{direction} grounded mount survives independently of the exposed rocket");
            Reset();
        }
        TideSchedule.SetOceanFrame(null);
    }
}
