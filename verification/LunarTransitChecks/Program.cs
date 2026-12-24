// dotnet run --project verification/LunarTransitChecks -c Release
using Assets.Scripts;
using static MillersTide.TideLunarProjection;
using static MillersTide.TideLunarRoute;
using static MillersTide.TideLunarSite;

namespace MillersTide;

static class Program
{
    static readonly Vector3 Endurance = new(35.81f, 2003.85f, -45.81f);
    static readonly Vector3 Gate = OrbitalCenter + Vector3.right * EntryRadius;
    static readonly TideLunarTransit Transit = new();

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException($"Layout {Layer}, t={Time.unscaledTime}: {message}");
    }

    static Vector3 Tick(float seconds = 0.25f, Vector3? camera = null)
    {
        Time.unscaledTime += seconds;
        return Transit.Tick(camera ?? Endurance);
    }

    static Human Ready(Vector3 point)
    {
        Transit.Reset();
        Time.unscaledTime = 0;
        Human.LocalHuman = new Human { Position = point };
        Human.AllHumans = [Human.LocalHuman];
        return Human.LocalHuman;
    }

    static Shuttle Board(Vector3 point)
    {
        Human pilot = Ready(point);
        var ship = new Shuttle { Driver = pilot, Position = point };
        pilot.ParentSlot = ship.DriverSlot;
        pilot.RootParent = ship;
        return ship;
    }

    static void RoundTrip(DynamicThing root)
    {
        // The chase camera enters first, then stays outside when the pilot enters.
        root.Position = Gate + Vector3.right;
        Tick(camera: Spawn);
        Tick(camera: OrbitalCenter);
        var projection = From(Spawn, Transit.OnMap);
        Check(!Transit.OnMap && !projection.ShowTerrain && projection.Opacity == 1 &&
              projection.Center == OrbitalCenter && root.Brakes == 0, "camera triggered the crossing");
        root.Position = Gate;
        Tick();
        Tick(0.11f);
        Check(root.Brakes == 1 && root.Snaps == 0 && Transit.Draw(), "entry must brake and fade first");
        var arrived = Tick(0.12f);
        projection = From(Endurance, Transit.OnMap);
        Check(Transit.OnMap && projection.ShowTerrain && projection.Opacity == 0 && root.Snaps == 1 &&
              arrived == root.Position && arrived == Spawn + Vector3.up * ArrivalHeight, "wrong arrival");
        Check(Transit.Draw(), "missing cover over relocation");
        Tick(1.1f);
        Check(!Transit.Draw() && root.Snaps == 1, "arrival did not settle");

        root.Position = Spawn + Vector3.up * TideLunarRoute.DepartureHeight;
        Tick();
        Check(Transit.OnMap && !Transit.Draw(), "early departure");
        root.Position += Vector3.up;
        Tick();
        var orbit = Tick();
        Check(!Transit.OnMap && orbit == root.Position && Remaining(orbit) > 100 && root.Snaps == 2, "return failed");
        Tick(0.1f);
        Tick(1.1f);
        Tick();
        Check(!Transit.OnMap && !Transit.Draw() && root.Snaps == 2, "immediate reentry");
    }

    static void Approach(bool oldWaypoint)
    {
        // Fly from the Endurance in short steps, never a remote position snap.
        Shuttle ship = Board(Endurance);
        Vector3 target = oldWaypoint ? Spawn : OrbitalCenter;
        for (int i = 0; i < 250 && ship.Brakes == 0; i++)
        {
            ship.Position = Vector3.MoveTowards(ship.Position, target, 10f);
            Tick(0.1f);
        }
        Check(ship.Brakes == 1 && !Transit.OnMap, "approach skipped entry");
        if (oldWaypoint)
            Check(ship.Position.y < Center.y && Remaining(ship.Position) > 0, "missed underside");
        else
            Check(Remaining(ship.Position) == 0 && (ship.Position - target).magnitude > GlobeRadius,
                  "primary approach hit the wrong boundary");
        Check(Tick() == Destination(Trip.Arrive) && Transit.OnMap && ship.Snaps == 1, "approach did not transfer");
    }

    static void Crew()
    {
        Shuttle ship = Board(Gate);
        Human walker = new() { RootParent = ship };
        Human.AllHumans = [ship.Driver, walker];
        Tick();
        Tick();
        Check(ship.Snaps == 0 && Transit.Notice?.Contains("seat") == true, "unseated rider left behind");
        walker.ParentSlot = new object();
        Tick();
        Check(Transit.Notice != null && !Transit.Draw(), "retry before cooldown");
        ship.Cabin.Parked = true;
        Tick(0.4f);
        Tick();
        Check(ship.Snaps == 0 && Transit.Notice != null, "parked craft moved");
        ship.Cabin.Parked = false;
        Tick(0.6f);
        Tick();
        Check(Transit.OnMap && Transit.Notice == null && ship.Snaps == 1 && ship.Driver.Snaps == 0, "pilot retry failed");

        ship = Board(Gate);
        ship.Driver = new Human();
        Tick();
        Tick();
        ship.Position = Spawn;
        Tick();
        Tick();
        Check(Transit.OnMap && ship.Brakes == 0 && ship.Snaps == 0 && Human.LocalHuman.Snaps == 0,
              "passenger failed to follow replicated position or issued a move");
    }

    static void Rocket()
    {
        Human crew = Ready(Gate);
        Tick();
        int brakes = crew.Brakes;
        foreach (bool toMoon in new[] { false, true })
        {
            TideMannedRoutes.LunarLeg = toMoon;
            foreach (int height in new[] { 260, 150, 110, 100, 70, 30, 5 })
            {
                crew.Position = toMoon ? Spawn + Vector3.up * height : Gate;
                Tick();
                Check(Transit.InRocket && Transit.OnMap == toMoon && !Transit.Draw() &&
                    crew.Snaps == 0 && crew.Brakes == brakes, "EVA interfered with crew flight");
            }
        }
        TideMannedRoutes.LunarLeg = null;
        Tick();
        Tick();
        Check(Transit.OnMap && !Transit.InRocket && crew.Snaps == 0 && crew.Brakes == brakes,
            "crew teleported after landing");
    }

    static void Blocked()
    {
        Human pilot = Ready(Gate);
        TideAsteroidTerrain.Loaded = false;
        Tick();
        Tick();
        TideAsteroidTerrain.Loaded = true;
        VoxelTerrain.Octree = null;
        Tick();
        Tick();
        Check(pilot.Brakes == 0 && pilot.Snaps == 0 && !Transit.OnMap, "transfer without terrain");
        VoxelTerrain.Octree = new();
        Physics.Blocked = true;
        Physics.Checked.Clear();
        Tick();
        Tick();
        Check(pilot.Snaps == 0 && Physics.Checked.Count == 25 && Transit.Notice?.Contains("obstructed") == true,
              "blocked transfer did not search all slots and wait");

        // Reserve the preferred slot with a distant structure. Put rock inside the
        // safety radius of every other slot except one in the outside ring.
        Physics.Blocked = false;
        Vector3 center = Destination(Trip.Arrive);
        Vector3 free = center + new Vector3(40, 0, -40);
        OcclusionManager.AllThings.Add(new DynamicThing { Position = center });
        foreach (Vector3 point in Physics.Checked)
            if (point != center && point != free)
                VoxelTerrain.Solid.Add(Vector3Int.RoundToInt(point + Vector3.down * 9));
        Physics.Checked.Clear();
        Tick(0.8f);
        Vector3 arrival = Tick();
        Check(Transit.OnMap && pilot.Snaps == 1 && !Physics.Checked.Contains(center) &&
              arrival == free && Physics.Checked.Contains(arrival), "unsafe retry destination");
        OcclusionManager.AllThings.Clear();
        VoxelTerrain.Solid.Clear();
    }

    static void Reconnect()
    {
        Human pilot = Ready(Gate);
        Tick();
        pilot.HasAuthority = false;
        Tick();
        Check(pilot.Snaps == 0 && !Transit.Draw(), "move after losing authority");
        pilot.HasAuthority = true;
        Tick();
        Transit.Reset();
        pilot.Position = Spawn + Vector3.forward * 90;
        Tick();
        Tick();
        Check(Transit.OnMap && pilot.Snaps == 0 && !Transit.Draw(), "reconnected resident was relocated");
        pilot.Position = Endurance;
        Tick();
        Tick();
        Check(!Transit.OnMap && pilot.Snaps == 0, "remote snap treated as departure");
    }

    static void Main()
    {
        foreach (bool older in new[] { true, false })
        {
            SelectLayout(older);
            RoundTrip(Ready(Endurance));
            RoundTrip(Board(Endurance));
            Approach(false);
            Approach(true);
            Crew();
            Rocket();
            Blocked();
            Reconnect();
            Console.WriteLine($"PASS {Layer} lunar transit, EVA, Mk3, crew, camera, obstructions, old waypoint and reconnect");
        }
    }
}
