using MillersTide;
using UnityEngine;

internal static class CladdingChecks
{
    internal static void Run()
    {
        var pool = OcclusionManager.AllThings.Items;
        var world = GridController.World;
        var wave = new WaveImpact();
        var origin = new Vector3(1, 21, 1);
        long id = 0;

        // A normal supporting frame protects the piece at contact. Move it to
        // a non-supporting position, then sweep the same piece from both sides.
        void Verify(Structure piece, Vector3 pivot, Vector3 forward, Vector3 support, Vector3 gap)
        {
            piece.ReferenceId = ++id;
            piece.Position = piece.ThingTransform.position = pivot;
            piece.ThingTransform.forward = forward;
            piece.Rotation = piece.ThingTransform.rotation = new(forward);
            piece.CenterPosition = pivot + forward * 0.22f;
            piece.DamageState.Total = 5f;
            pool.Add(piece);
            var frame = new Frame { PrefabName = "StructureFrame", CanAirPass = true };
            world.Supports.Add(new WorldGrid(support), frame);
            void Sweep(Vector3 normal, bool protectedByFrame)
            {
                float before = piece.DamageState.Total;
                wave.BeginWave();
                wave.Apply(normal, -200, 200, 18, 210, 360, 1);
                if (protectedByFrame ? piece.DamageState.Total != before : piece.DamageState.Total <= before)
                    throw new Exception($"{piece.PrefabName} facing {forward}, support={protectedByFrame}, health loss {piece.DamageState.Total - before}");
            }
            Sweep(Vector3.right, true);
            Sweep(Vector3.left, true);
            world.Supports.Clear();
            world.Supports.Add(new WorldGrid(gap), frame);
            Sweep(Vector3.right, false);
            world.Supports.Clear();
            Sweep(Vector3.left, false);
            pool.Clear();
        }

        foreach (Vector3 forward in new[] { Vector3.forward, Vector3.right })
        {
            foreach (string shape in new[] { "Angled", "AngledCorner", "AngledCornerLong", "AngledLong",
                "Cylindrical", "CylindricalPanel", "SphericalCorner", "SphericalCap", "Spherical",
                "RoundedCorner", "Rounded", "Panel", "AngledCornerLongR", "RoundedCornerInner",
                "AngledCornerInnerLongR", "AngledCornerInnerLongL", "AngledCornerInnerLong", "AngledCornerInner" })
            {
                bool face = shape is "Panel" or "CylindricalPanel" or "SphericalCap";
                bool wide = shape == "AngledCornerInnerLong";
                bool longPiece = shape.Contains("Long");
                var part = new Cladding
                {
                    PrefabName = "StructureCompositeCladding" + shape,
                    CanAirPass = true, PlacementType = face ? PlacementSnap.Face : PlacementSnap.Grid,
                    GridBounds = wide ? new(default, new(0,0,20), new(-20,0,0), new(-20,0,20)) :
                        longPiece ? new(default, new(0,0,20)) : new(new Grid3(0,0,0)),
                    BlockingGrids = [new WorldGrid(origin).Value]
                };
                var pivot = face ? origin + forward : origin;
                var support = face ? origin : origin + forward * (longPiece ? 4 : 2);
                if (wide) support -= Vector3.Cross(Vector3.up, forward) * 2;
                Verify(part, pivot, forward, support, origin + Vector3.up * 2 + forward * 2 - forward * (longPiece ? 4 : 0));
            }
            foreach (string finish in new[] { "Steel", "Lit", "Unlit", "TintedGlass" })
            {
                Frame Panel(string shape, Bounds bounds) => new()
                {
                    PrefabName = "StructureAAF" + finish + shape,
                    CurrentBuildState = new() { BlockAir = true }, CurrentBuildStateIndex = 2,
                    MaxPressureDelta = new(10000), RepairTools = new(), Bounds = bounds
                };
                // A half-height panel touches the back of the cell. A centered
                // thin sheet can sit on a frame but leaves a gap front and back.
                Verify(Panel("65", new(new(0,-0.5f,-0.94f), new(1,0.5f,0.06f))),
                    origin, forward, origin - forward * 2, origin + forward * 2);
                Verify(Panel("27", new(default, new(1,1,0.12f))),
                    origin, forward, origin - Vector3.up * 2, origin - forward * 2);
                var wall = new Wall
                {
                    PrefabName = "StructureAAF" + finish + "54", MaxPressureDelta = new(10000),
                    CurrentBuildState = new() { BlockAir = true }, CurrentBuildStateIndex = 1, RepairTools = new(),
                    BlockingGrids = [forward == Vector3.forward ? new(10,210,20) : new(20,210,10)]
                };
                Verify(wall, origin + forward, forward, origin, origin + Vector3.up * 2);
            }
        }
        Console.WriteLine("PASS 18 cladding shapes and AAF wall supports, rotated, multi-cell, opposite waves and gaps");
    }
}
