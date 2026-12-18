using MillersTide;
using UnityEngine;

internal static class RollCoverChecks
{
    private static bool Blocked(SmallGrid candidate, SmallGrid existing)
    {
        bool blocked = (candidate.SmallCollisionType & existing.SmallCollisionType) != 0 ||
            candidate.IsPipeEndCollision(existing);
        TideRollCover.CheckApcPlacement(candidate, existing, ref blocked);
        return blocked;
    }

    private static void CheckPlacement(Action<bool, string> check, Door cover, AreaPowerControl apc)
    {
        var panel = cover.ThingTransform;
        var pose = apc.ThingTransform;
        Vector3 position = pose.position, up = pose.up;
        var center = apc.CenterPosition;
        foreach (var roll in new[] { panel.up, panel.right, -panel.up, -panel.right })
        foreach (var x in new[] { -.5f, 0f, .5f })
        foreach (var y in new[] { -.5f, 0f, .5f })
        {
            pose.up = roll;
            pose.position = panel.position + panel.right * x + panel.up * y;
            // The candidate's cached coordinates may still be from the previous frame.
            apc.IsCursor = true;
            apc.Position = apc.CenterPosition = default;
            cover.IsOpen = true;
            bool blocked = Blocked(apc, cover);
            apc.IsCursor = false;
            apc.Position = pose.position;
            apc.CenterPosition = pose.TransformPoint(apc.Bounds.center);
            cover.IsOpen = false;
            cover.IsCursor = true;
            cover.Position = default;
            blocked |= Blocked(cover, apc);
            cover.IsCursor = false;
            cover.Position = panel.position;
            check(!blocked && !Blocked(apc, cover) && !Blocked(cover, apc) && TideRollCover.Contains(apc, apc.CenterPosition),
                $"{apc.PrefabName} fits in both orders at ({x}, {y}), facing {panel.forward}, up {roll}");
        }
        pose.up = up;
        pose.position = apc.Position = position;
        apc.CenterPosition = center;

        pose.position = position + panel.forward * .02f;
        check(Blocked(apc, cover) && Blocked(cover, apc), "non-flush APC still blocked");
        pose.position = position;
        apc.PortBlocked = true;
        check(Blocked(apc, cover) && Blocked(cover, apc), "port collisions remain active");
        apc.PortBlocked = false;
        cover.PrefabName = "StructureWindowShutter";
        check(Blocked(apc, cover) && Blocked(cover, apc), "other doors remain blocked");
        cover.PrefabName = "CompositeRollCover";
        cover.GridController = new();
        check(Blocked(apc, cover), "cover on a different grid remains blocked");
        cover.GridController = GridController.World;
        WorldManager.CurrentWorldId = "Mars";
        check(Blocked(apc, cover) && Blocked(cover, apc), "stock collisions outside Miller's Tide");
        WorldManager.CurrentWorldId = TidePlugin.WorldId;
    }

    internal static void Run(Action<bool, string> check)
    {
        var world = GridController.World;
        var pool = OcclusionManager.AllThings.Items;
        var wave = new WaveImpact();
        long id = 0;
        void Clear()
        {
            pool.Clear();
            OnServer.Destroyed.Clear();
            world.Faces.Clear();
            world.Supports.Clear();
            world.RoomController.Sealed.Clear();
            TideRoomWater.Held.Clear();
            TideRoomWater.Surface.Clear();
            wave.BeginWave();
        }
        void Sweep(Vector3 direction, float start = -200, float end = 200) =>
            wave.Apply(direction, start, end, 18, 210, 360, 1);

        // The real cover and device pivots are coplanar even on a floor.
        // Shape values below are the stock model bounds rounded to millimetres.
        foreach (var forward in new[] { Vector3.right, Vector3.left, Vector3.up, Vector3.down,
                                       Vector3.forward, Vector3.back })
        {
            Clear();
            var anchor = new Vector3(-151, 23, -107) + forward;
            var face = new Grid3((int)anchor.x * 10, (int)anchor.y * 10, (int)anchor.z * 10);
            var up = forward.y != 0 ? Vector3.forward : Vector3.up;
            var right = Vector3.Cross(up, forward);
            Vector3 At(float x, float y, float z) => anchor + right * x + up * y + forward * z;
            T Place<T>(T obj, string name, Vector3 position, Vector3 center, Vector3 extents) where T : Thing
            {
                obj.ReferenceId = ++id;
                obj.PrefabName = name;
                obj.Position = obj.ThingTransform.position = position;
                obj.ThingTransform.forward = forward;
                obj.ThingTransform.up = up;
                obj.CenterPosition = center;
                obj.Bounds = new(default, extents);
                if (obj is Structure s) s.PlacementType = PlacementSnap.FaceMount;
                pool.Add(obj);
                return obj;
            }

            var cover = Place(new Door(), "CompositeRollCover", anchor, At(0, 0, .126f), new(1, 1, .126f));
            cover.SmallCollisionType = SmallGridBlock.Covers;
            cover.BlockingGrids = [face];
            cover.CurrentBuildState = new() { BlockAir = true };
            cover.MaxPressureDelta = new(200);
            world.Faces[face] = [cover];
            AreaPowerControl Apc(float x, float z = .100417f)
            {
                var device = Place(new AreaPowerControl(), "StructureAreaPowerControl",
                    At(x, .5f, 0), At(x, .5f, z), new(.258764f, .248945f, .159244f));
                device.Bounds = new(new(0, 0, .100417f), device.Bounds.extents);
                return device;
            }
            var apc = Apc(-.5f);
            var reversed = Apc(.5f);
            reversed.PrefabName = "StructureAreaPowerControlReversed";
            var small = Place(new Transformer(), "StructureTransformerSmallReversed",
                At(.5f, 0, 0), At(.5f, 0, .13f), new(.25f, .208f, .177f));
            var medium = Place(new Transformer(), "StructureTransformerMedium",
                At(-.5f, 0, 0), At(-.5f, -.247f, .103f), new(.259f, .481f, .162f));
            var housing = Place(new Structure(), "StructureCircuitHousing",
                At(.5f, -.5f, 0), At(.5f, -.5f, .039f), new(.25f, .255f, .085f));
            var chip = Place(new Item(), "ItemIntegratedCircuit10", default, At(.5f, -.5f, .073f), new(.089f, .125f, .055f));
            var socket = new Slot(housing);
            housing.Slots.Add(socket);
            socket.Insert(chip);
            var battery = Place(new Item(), "ItemBatteryCellLarge", default, At(-.5f, .5f, .12f), new(.049f, .082f, .048f));
            var slot = new Slot(apc);
            apc.Slots.Add(slot);
            slot.Insert(battery);
            var loose = Place(new Item(), "ItemIntegratedCircuit10", default, At(0, 0, .1f), new(.089f, .125f, .055f));
            var disk = Place(new Item(), "ItemDataDisk", default, At(0, -.5f, .1f), new(.058f, .05f, .006f));
            var back = Apc(0, -.1f);
            back.ThingTransform.forward = -forward;
            var beside = Apc(1.5f);
            var rim = Apc(.75f);
            CheckPlacement(check, cover, apc);
            CheckPlacement(check, cover, reversed);
            check(new[] { back, beside, rim }.All(device => Blocked(device, cover) && Blocked(cover, device)),
                "rear, adjacent and overhanging APCs retain stock collisions");
            check(Blocked(apc, reversed) && Blocked(apc, small) && Blocked(cover, cover) && Blocked(cover, small),
                "unrelated collisions remain active");
            small.SmallCollisionType = (SmallGridBlock)23;
            check(!Blocked(cover, small), "stock transformer clearance remains unchanged");
            var large = Place(new Transformer(), "StructureTransformer", anchor,
                At(0, 0, .1f), new(.552f, .609f, .553f));
            large.PlacementType = PlacementSnap.Grid;
            var outside = Place(new Item(), "ItemDataDisk", default, At(0, 0, .26f), new(.058f, .05f, .006f));
            var overhang = Place(new Item(), "ItemLarge", default, At(0, 0, .12f), new(.1f, .1f, .4f));
            check(TideRollCover.Contains(housing, housing.CenterPosition) &&
                TideRollCover.ContainsCable(At(.5f, -.5f, 0)) && !TideRollCover.ContainsCable(At(1, 0, 0)) &&
                !TideRollCover.ContainsCable(At(0, 0, .5f)), $"IC housing and wiring on face {face}");
            Sweep(Vector3.right);
            Sweep(Vector3.left);
            check(new Thing[] { apc, reversed, small, medium, housing, chip, battery, loose, disk }.All(pool.Contains) &&
                socket.Get() == chip && slot.Get() == battery && cover.DamageState.Total == 0,
                $"closed cover protects mounted devices, batteries, installed and loose IC10s and disks on {face}");
            check(new Thing[] { back, beside, rim, large, outside, overhang }.All(t => t.IsBeingDestroyed),
                $"rear, adjacent, protruding and oversized objects are exposed on {face}");

            var cell = new WorldGrid(apc.CenterPosition);
            check(!TideRollCover.ProtectsPort(apc), "no electrical exemption outside active wave flooding");
            TideRoomWater.Held[cell] = 200;
            TideRoomWater.Surface[cell] = 25;
            Sweep(Vector3.right, 50, 51); // The direct crest has already passed.
            check(pool.Contains(apc) && pool.Contains(medium) && pool.Contains(loose) &&
                TideRollCover.ProtectsPort(apc) && TideRollCover.ProtectsPort(small),
                "closed cover stops delayed flood damage and terminal shorts");
            cover.IsOpen = true; // AlwaysBlockAir means CanAirPass is still false.
            check(!TideRollCover.ProtectsPort(apc) && !TideRollCover.ContainsCable(anchor),
                "rolling up an airtight cover immediately ends protection");
            Sweep(Vector3.right, 51, 52);
            check(apc.IsBeingDestroyed && medium.IsBeingDestroyed && loose.IsBeingDestroyed,
                "opening a flooded cover exposes its contents after the crest");
            TideRoomWater.Held.Clear();
            TideRoomWater.Surface.Clear();
            foreach (string invalid in new[] { "open", "broken", "destroying", "lethal", "unfinished", "cursor",
                                                "different grid", "shutter", "removed" })
            {
                cover.IsOpen = invalid == "open";
                cover.IsBroken = invalid == "broken";
                cover.IsBeingDestroyed = invalid == "destroying";
                cover.DamageState.Total = invalid == "lethal" ? 100 : 0;
                cover.CurrentBuildStateIndex = invalid == "unfinished" ? -1 : 0;
                cover.IsCursor = invalid == "cursor";
                cover.GridController = invalid == "different grid" ? new() : world;
                cover.PrefabName = invalid == "shutter" ? "StructureWindowShutter" : "CompositeRollCover";
                if (invalid == "removed") world.Faces.Clear();
                var target = Apc(.5f);
                Sweep(Vector3.left);
                check(target.IsBeingDestroyed, $"{invalid} cover gives no protection");
            }
        }
        Clear();
    }
}
