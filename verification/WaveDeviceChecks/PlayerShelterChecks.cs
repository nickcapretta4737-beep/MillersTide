using MillersTide;
using TerrainSystem;
using UnityEngine;

internal static class PlayerShelterChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var pool = OcclusionManager.AllThings.Items;
        var rooms = GridController.World.RoomController.Sealed;
        var safe = TideArrivalProtection.Ids;
        var density = VoxelTerrain.Density;
        foreach (var normal in new[] { Vector3.right, Vector3.left })
        {
            long id = 12_000_000_000;
            var direction = normal.x > 0 ? "+X" : "-X";
            var notices = new List<(Human Player, Vector3 Normal, float Pressure, long Pass)>();
            var wave = new WaveImpact((player, n, pressure, pass) => notices.Add((player, n, pressure, pass)));
            T Place<T>(T thing, int z, int y = 21) where T : Thing
            {
                thing.ReferenceId = ++id;
                thing.ThingTransform.position = thing.CenterPosition = thing.Position = new(normal.x, y, z);
                pool.Add(thing);
                return thing;
            }
            Human Guest(int z, int y = 21) => Place(new Human { OrganBrain = new() { IsOnline = true } }, z, y);

            // A sealed building face fills all three upstream probes for the player
            // standing outside and the APC below, but misses the control player.
            var wall = new Wall { Indestructable = true, CenterPosition = new(-3 * normal.x, 20, 1) };
            var collider = new Collider { layer = 1, Owner = wall };
            int wallHits = 0;
            Physics.FirstHit = (point, ray, range) =>
            {
                float distance = Vector3.Dot(wall.CenterPosition - point, ray);
                if (ray != -normal || distance < 0 || distance > range || point.z is < 0 or > 2 ||
                    point.y is < 18 or > 22) return null;
                wallHits++;
                return collider;
            };
            var behind = Guest(1);
            var control = Guest(5);
            var apc = Place(new AreaPowerControl { PrefabName = "StructureAreaPowerControl" }, 1, 19);
            var indoors = Guest(7);
            rooms[new WorldGrid(indoors.CenterPosition)] = new();
            var cabin = Guest(9);
            Cell.Crew = new WorldGrid(cabin.CenterPosition);
            var arrival = Guest(11);
            safe.Add(arrival.ReferenceId);
            var high = Guest(13, 230);
            var uphill = Guest(15, 11);
            var underground = Guest(19, 11);
            var breach = Guest(23);
            // Parallel rock faces. Only the tunnel has a rock ceiling.
            int face = normal.x > 0 ? -4 : 5;
            for (int y = 9; y <= 12; y++)
            for (int z = 13; z <= 20; z++)
                density[new(face, y, z)] = 192;
            for (int x = -6; x <= 7; x++)
            for (int z = 17; z <= 20; z++)
                density[new(x, 13, z)] = 192;

            wave.BeginWave();
            TideRoomWater.Held[new WorldGrid(breach.CenterPosition)] = 100f;
            wave.Apply(normal, 0, 2, 18, 210, 360, 5);
            check(breach.DamageState.Total == 0 && !notices.Any(hit => hit.Player == breach) &&
                !wave.CaptureState().PlayerHitIds.Contains(breach.ReferenceId),
                $"{direction} a breached room defers its shove until the water reaches the player");
            check(wallHits > 0 && !apc.IsBeingDestroyed, $"{direction} upstream building still shields a utility");
            check(control.DamageState.Total > 0 && behind.DamageState.Total == control.DamageState.Total,
                $"{direction} a player outdoors behind a building takes the same damage as in the open");
            float pressure = notices.Single(hit => hit.Player == control).Pressure;
            check(pressure > 0 && notices.Contains((behind, normal, pressure, 5)),
                $"{direction} same throw pressure, direction and pass behind the building");
            check(uphill.DamageState.Total > 0 && notices.Any(hit => hit.Player == uphill),
                $"{direction} a terrain face with open sky is insufficient shelter");
            check(new[] { indoors, cabin, arrival, high, underground }.All(p => p.DamageState.Total == 0) &&
                notices.Count == 3, $"{direction} room, cabin, arrival, altitude and underground protections remain");
            float once = behind.DamageState.Total;
            wave.Apply(normal, 0, 2, 18, 210, 360, 5);
            check(behind.DamageState.Total == once && notices.Count == 3, $"{direction} same crest hits only once");

            Physics.FirstHit = null;
            TideRoomWater.Held.Clear();
            Cell.Crew = null;
            rooms.Clear();
            pool.Clear();
            safe.Clear();
            density.Clear();
        }
    }
}
