using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Entities;
using UnityEngine;

namespace MillersTide;

internal static class TideWaterMotion
{
    internal static float LiquidSurface(AtmosphericsController air, Grid3 cell) => air.WaterLevel;
}

internal sealed class TideVisuals
{
    internal bool WaveVisible = true;
    internal float Direction = 1;
    internal float Front = 30;
    internal float SurfaceHeightAt(Vector3 point) => 0f;
    internal const int Columns = 5;
    internal readonly Vector3[] Vertices = new Vector3[Columns * TideWaveLook.RenderRows];
    internal float WaveDepthAt(Vector3 p) => WaveVisible
        ? TideWaveImmersion.DepthAt(new Vector3(-Direction * p.z, p.y - TideSchedule.SeaLevel,
            Direction * p.x - Front), Vertices, Columns)
        : 0f;
}

internal static class WaveViewChecks
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static void Run()
    {
        const int columns = TideVisuals.Columns;
        var visuals = new TideVisuals();
        var vertices = visuals.Vertices;
        float Depth(Vector3 p) => TideWaveImmersion.DepthAt(p, vertices, columns);
        foreach (float anchor in new[] { -1880f, -190f, 0f, 74f, 1610f })
        {
            for (int i = 0; i < columns; i++)
            {
                float x = (i - 2) * 16;
                var shape = TideWaveLook.GetColumn(x + anchor);
                for (int row = 0; row < TideWaveLook.RenderRows; row++)
                {
                    shape.GetRenderPoint(row, TideSchedule.CrestHeight, new TideWaveLook.Shoulder(0f), out float y, out float z, out _);
                    vertices[columns * row + i] = new(x, y, z);
                }
            }

            const int crest = TideWaveLook.SurfRows + TideWaveLook.MeshHighestRow;
            for (int row = 0; row < TideWaveLook.RenderRows - 1; row++)
            for (int i = 0; i < columns - 1; i++)
            {
                int start = columns * row + i, next = start + columns;
                Vector3 shared = vertices[start + 1] * 0.25f + vertices[next] * 0.35f;
                foreach (int corner in new[] { start, next + 1 })
                {
                    Vector3 face = shared + vertices[corner] * 0.4f;
                    if (face.y < 0f) continue; // Below the sea the immersion query samples at sea level.
                    Vector3 inward = new(0, 0, row < crest ? -0.03f : 0.03f);
                    Require(Depth(face - inward) == 0f && Depth(face + inward) is > 0f and < 0.031f,
                        $"Camera missed rendered triangle on row {row}, column {i}, anchor {anchor}");
                }
            }

            var ascending = Enumerable.Range(0, crest).Select(row => vertices[row * columns + 2]);
            Require(Depth(new(0, 0, 16)) > 0f && Depth(new(0, 0, 21)) == 0f, "Bow waterline");
            var hollow = ascending.MinBy(p => p.z);
            var lip = ascending.Where(p => p.y > hollow.y).MaxBy(p => p.z);
            float underLip = lip.z - 1f;
            Require(Depth(new(0, hollow.y, underLip)) == 0f && Depth(new(0, lip.y, underLip)) > 0f,
                "Air pocket under curling lip filled with water");
            Require(Depth(new(0, 230, 0)) == 0 && Depth(new(0, 0, -550)) == 0 && Depth(new(0, -5, -30)) > 0,
                "Above crest, past tail or under the sea");
        }

        Vector3 eye = new(0, 35, 0);
        float AtEye(out float surge) => TideUnderwaterSurface.DepthAt(eye, null, false, visuals, out surge);
        foreach (float direction in new[] { -1f, 1f })
        {
            visuals.Direction = direction;
            Require(AtEye(out float surge) == surge && surge > 5, "No elevated wave immersion");
            Require(visuals.WaveDepthAt(new(60 * direction, eye.y, 0)) == 0f, "Wave reached ahead of front");
        }
        visuals.WaveVisible = false;
        Require(AtEye(out _) == 0, "Inactive wave left a wet camera");
        visuals.WaveVisible = true;
        Cell.Cabin = true;
        Require(AtEye(out _) == 0, "Closed crew module let in the surge");
        Cell.Cabin = false;
        RoomController.World.Sealed = true;
        Require(AtEye(out _) == 0, "Sealed room let in the surge");
        AtmosphericsController.World.WaterLevel = eye.y + 0.5f;
        Require(AtEye(out float roomSurge) == 0.5f && roomSurge == 0, "Room flood inherited outdoor murk");
        AtmosphericsController.World.WaterLevel = 0;
        RoomController.World.Sealed = false;
        RoomController.World.SealedAtBody = true;
        Human.LocalHuman = new Human();
        Human.LocalHuman.MasterCollider.bounds = new Bounds(eye - Vector3.right, Vector3.one);
        Require(AtEye(out _) == 0, "Camera seam let in the wave");
        CameraController.IsThirdPerson = true;
        Require(AtEye(out _) > 5, "Third-person camera ignored the outside water");
        CameraController.IsThirdPerson = false;
        RoomController.World.SealedAtBody = false;
        Human.LocalHuman = null;
        Console.WriteLine("PASS both directions, triangle boundaries, air pockets, divers, cabins, flooded rooms and eye seams");
    }
}
