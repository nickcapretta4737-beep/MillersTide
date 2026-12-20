using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Objects.Rockets;
using UnityEngine;

namespace MillersTide;

// Each approach and its survey spur share one permanent native installation.
// Once visited, that site belongs to the save, including anything dismantled.
internal sealed class TideExpeditionSites
{
    internal const int All = (1 << TideExpeditionLayout.Count) - 1;
    internal const int Clearance = 18;
    private int attempted;
    private float nextCheck;
    internal int ProvisionedMask { get; private set; }

    internal void ResetSession()
    {
        attempted = ProvisionedMask = 0;
        nextCheck = 0f;
    }

    internal static int Pending(string node, int visited)
    {
        int index = TideExpeditionLayout.Index(node);
        return index >= 0 && (visited & (1 << index)) == 0 ? index : -1;
    }

    internal void Tick(int savedMask)
    {
        if (((savedMask | attempted) & All) == All || Time.unscaledTime < nextCheck ||
            !GameManager.RunSimulation || NetworkManager.IsClient || GameManager.GameState != GameState.Running ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || WorldManager.IsGamePaused ||
            GridController.World?.RoomController == null)
            return;

        nextCheck = Time.unscaledTime + 0.5f;
        for (int i = Rocket.AllRockets.Count - 1; i >= 0; --i)
        {
            var ship = Rocket.AllRockets[i];
            if (ship == null || ship.BeingDestroyed) continue;
            // A Survival crew lands on the paid mount's own map node.
            // Resolve that stop from its physical position instead of the
            // generic orbital hub that the game routed through.
            string id;
            if (ship.RocketState == RocketState.OnLaunchMount &&
                ship.CurrentNode?.Owner is LaunchMount pad && pad && pad.IsOrbital && !pad.IsBeingDestroyed)
            {
                int site = TideExpeditionLayout.At(pad.Position);
                if (site < 0) continue;
                id = TideExpeditionLayout.Id(site);
            }
            // An uncrewed carrier deploying the first mount gets here before
            // the crew. Build the landmark in time for their approach.
            else if (ship.RocketState == RocketState.InSpace &&
                ship.CurrentNode is { BeingDestroyed: false } node && ship.TargetNode == null &&
                ship.CurrentTransit == null && ship.Progress == 0f && ship.Velocity == 0f) id = node.Id;
            else continue;
            int index = Pending(id, savedMask | attempted);
            if (index < 0) continue;
            int bit = 1 << index;
            attempted |= bit;
            try
            {
                Vector3 origin = TideExpeditionLayout.Landmark(index);
                if (Clear(origin))
                {
                    var plan = Layout(index);
                    Build(origin, plan);
                    Debug.Log($"Miller's Tide placed {plan.Count} structures at {TideExpeditionLayout.Id(index)}.");
                }
                else
                    Debug.Log($"Miller's Tide left the occupied {TideExpeditionLayout.Id(index)} site untouched.");

                // Respect existing construction even if the player later removes it.
                ProvisionedMask |= bit;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Miller's Tide skipped {TideExpeditionLayout.Id(index)} this session. {e}");
            }
            return;
        }
    }

    private static bool Clear(Vector3 origin)
    {
        var area = new Bounds(origin, Vector3.one * (2 * Clearance));
        if (WorldManager.HasGravityAtHeight(origin.y) ||
            Physics.CheckBox(origin, area.extents, Quaternion.identity, Physics.AllLayers, QueryTriggerInteraction.Ignore))
            return false;

        // Remote construction may still have its physics colliders disabled.
        foreach (Thing thing in OcclusionManager.AllThings.Active())
        {
            if (!thing || thing.IsCursor || thing.IsBeingDestroyed || thing is DynamicThing { ParentSlot: not null }) continue;
            if (area.Contains(thing.CenterPosition)) return false;
        }
        var world = GridController.World;
        for (int x = -Clearance; x <= Clearance; x += 2)
        for (int z = -Clearance; z <= Clearance; z += 2)
        for (int y = -12; y <= 12; y += 2)
        {
            var grid = new WorldGrid(origin + new Vector3(x, y, z));
            var cell = world.GetCell(grid);
            if (cell?.AllStructures.Count is > 0 || Cell.IsInCrewModule(cell, out _) ||
                RoomController.IsRoomValid(world.RoomController.GetRoom(grid))) return false;
        }
        return true;
    }

    private static void Build(Vector3 origin, List<Part> plan)
    {
        var prefabs = new Dictionary<string, Structure>();
        foreach (var piece in plan)
        {
            if (prefabs.ContainsKey(piece.Id)) continue;
            var prefab = Prefab.Find<Structure>(piece.Id);
            if (!prefab) throw new InvalidOperationException("Missing " + piece.Id);
            prefabs.Add(piece.Id, prefab);
        }
        var built = new List<Structure>(plan.Count);
        try
        {
            foreach (var piece in plan)
            {
                var rotation = Quaternion.Euler(piece.Pitch, piece.Yaw, 0f);
                var part = OnServer.Create<Structure>(prefabs[piece.Id], origin + piece.Offset, rotation);
                if (part) built.Add(part);
                if (!part || part.ReferenceId <= 0) throw new InvalidOperationException("Failed to register " + piece.Id);
                if (!part.IsStructureCompleted)
                    part.UpdateBuildStateAndVisualizer(part.BuildStates.Count - 1, 0);
                var swatch = GameManager.GetColorSwatch(piece.Color);
                if (swatch != null) part.SetCustomColor(swatch);
                if (piece.Label != null) part.RenameThing(piece.Label);
            }
        }
        catch
        {
            for (int i = built.Count - 1; i >= 0; --i)
                if (built[i] && !built[i].IsBeingDestroyed) OnServer.Destroy(built[i]);
            throw;
        }
    }

    internal readonly record struct Part(string Id, Vector3 Offset, int Pitch, int Yaw, string Color, string Label);

    internal static List<Part> Layout(int index)
    {
        var pieces = new List<Part>(40);
        // Local -Z faces the arriving ship. Turn in exact quarter turns to
        // preserve cell centers and mounting faces even at large coordinates.
        int turn = index switch { 1 => 180, 2 or 3 => 270, 4 or 5 => 90, _ => 0 };
        void Place(string id, int x, int y, int z, string color, int yaw = 0, int pitch = 0, string label = null)
        {
            Vector3 offset = turn switch
            {
                90 => new(z, y, -x),
                180 => new(-x, y, -z),
                270 => new(-z, y, x),
                _ => new(x, y, z)
            };
            pieces.Add(new Part(id, offset, pitch, (yaw + turn) % 360, color, label));
        }
        // The hull and dish use 2 m cells. Solar wings stand on their front
        // faces, and the arrival grating is level with the top of the sill.
        void Hull(int x, int y, string color = "White") => Place("StructureFrameIron", 2*x, 2*y, 0, color);
        void Dish(int x, int y, string label) =>
            Place("StructureSatelliteDish", 2*x, 2*y, 0, "White", 180, label: label);
        void Wing(int x, int y = 0) => Place("StructureSolarPanel1x5", 2*x, 2*y, -1, "Blue", 180);
        void Walk(int y, string color)
        {
            Place("StructureFrameIron", 0, 2*y, -2, color);
            for (int z = -4; z >= -6; z -= 2)
            {
                Place("StructureCompositeFloorGrating", 0, 2*y + 1, z, "Gray", pitch: -90);
                Place("StructureRailing", -1, 2*y + 2, z, color, 90);
                Place("StructureRailing", 1, 2*y + 2, z, color, 270);
            }
        }

        switch (index)
        {
            case 0: // Mann. A white instrument bus with twin banks of photovoltaic wings.
                Hull(0, 0, "Blue");
                Hull(0, -1);
                Hull(0, 1);
                for (int s = -1; s <= 1; s += 2)
                {
                    for (int i = 1; i <= 6; ++i) Hull(i*s, 0, i is 2 or 3 ? "Gray" : "White");
                    Hull(s, -1, "Blue");
                    Hull(s, 1, "Blue");
                    Wing(4*s);
                    Wing(5*s);
                    Wing(6*s);
                }
                Dish(0, 2, "Mann • Ice survey satellite");
                Walk(-1, "Yellow");
                break;
            case 1: // Edmunds. A stepped ochre science deck with an elevated western receiver.
                for (int x = -4; x <= 4; x++) Hull(x, -1, x % 2 == 0 ? "Orange" : "Gray");
                for (int x = -3; x <= -1; x++) Hull(x, 0, "Orange");
                Hull(-3, 1);
                Hull(-3, 2, "Orange");
                Dish(-3, 3, "Edmunds • Ridge observatory");
                Hull(3, 0);
                Hull(4, 0);
                Wing(3);
                Wing(4);
                Walk(-1, "Orange");
                break;
            case 2: // Saturn. Two long outriggers straddle the narrow particle counter.
                for (int x = -4; x <= 4; ++x) Hull(x, 0, "Gray");
                for (int s = -1; s <= 1; s += 2)
                {
                    for (int i = 1; i <= 3; i++)
                    {
                        Hull(4*s, i, i == 3 ? "Yellow" : "White");
                        Hull(4*s, -i, i == 3 ? "Yellow" : "White");
                    }
                    Wing(4*s);
                }
                Dish(0, 1, "Saturn • Ring particle survey");
                Walk(0, "Yellow");
                break;
            case 3: // Cooper. A hollow wheel with a passage through the center.
                for (int s = -1; s <= 1; s += 2)
                {
                    for (int i = -2; i <= 2; ++i)
                    {
                        Hull(i, 4*s, i == 0 ? "Orange" : "White");
                        Hull(4*s, i);
                    }
                    for (int k = -1; k <= 1; k += 2)
                    {
                        Hull(2*k, 3*s, "Orange");
                        Hull(3*k, 3*s);
                        Hull(3*k, 2*s, "Orange");
                    }
                    Wing(4*s);
                }
                Dish(0, 5, "Cooper Station • Outer wheel");
                Walk(-4, "Orange");
                break;
            case 4: // Accretion debris. A broken truss with one surviving panel.
                for (int x = -5; x <= 2; ++x) Hull(x, -1, x == 2 ? "Yellow" : "Gray");
                for (int y = 0; y <= 2; ++y) Hull(-5, y, "Black");
                Wing(-5);
                Hull(-2, 0, "Yellow");
                Dish(-2, 1, "Accretion • Salvage transponder");
                Hull(2, -2, "Black");
                Hull(3, -2, "Gray");
                Hull(3, -3, "Yellow");
                Walk(-1, "Yellow");
                break;
            case 5: // Transfer. Paired receivers on widely spaced towers.
                for (int x = -3; x <= 3; x++) Hull(x, -1, "Black");
                for (int s = -1; s <= 1; s += 2)
                {
                    for (int y = 0; y <= 2; ++y) Hull(3*s, y, y == 1 ? "Red" : "White");
                    Dish(3*s, 3, s < 0 ? "Gargantua • Inbound relay" : "Gargantua • Outbound relay");
                }
                Walk(-1, "Red");
                break;
            case 6: // Gargantua mouth. A red and white fork with a clear sight line between its tips.
                Hull(0, -2, "Red");
                Hull(0, -1);
                Dish(0, 0, "Gargantua • Lens monitor");
                for (int s = -1; s <= 1; s += 2)
                {
                    Hull(s, -2);
                    Hull(2*s, -2, "Red");
                    Hull(2*s, -1);
                    Hull(2*s, 0, "Red");
                    Hull(3*s, 0);
                    Hull(3*s, 1, "Red");
                    Hull(3*s, 2);
                    Hull(3*s, 3, "Red");
                    Wing(3*s, 1);
                }
                Walk(-2, "Red");
                break;
            case 7: // Saturn mouth. A tall striped timing mast with short transverse arms.
                for (int y = -3; y <= 4; ++y) Hull(0, y, y % 2 == 0 ? "Blue" : "White");
                for (int s = -1; s <= 1; s += 2)
                {
                    for (int i = 1; i <= 3; i++) Hull(s*i, 1, i == 2 ? "Blue" : "White");
                    Wing(3*s, 1);
                }
                Dish(0, 5, "Saturn • Passage timing mast");
                Walk(-3, "Blue");
                break;
            default: throw new ArgumentOutOfRangeException(nameof(index));
        }
        return pieces;
    }
}
