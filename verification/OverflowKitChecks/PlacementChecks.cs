using System.Reflection;
using System.Runtime.CompilerServices;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using UnityEngine;

internal static class PlacementChecks
{
    private delegate bool Align(GridController world, Vector3 cell, ref Vector3 forward, ref Vector3 up);
    private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance;

    public static void Run(Type buildable, Action<bool, string> check)
    {
        var placement = buildable.Assembly.GetType("MillersTide.TideOverflowPlacement", true);
        var align = placement.GetMethod("TryAlign", BindingFlags.NonPublic | BindingFlags.Static)
            .CreateDelegate<Align>();
        var world = (GridController)RuntimeHelpers.GetUninitializedObject(typeof(GridController));
        world.SmallGridCells = [];
        var cell = new Vector3(-3.5f, 1.5f, 6f);
        Grid3 Grid(Vector3 point) => new(point, SmallGrid.SmallGridSize, SmallGrid.SmallGridOffset);

        Piping AddPipe(Vector3 face, Pipe.ContentType content = Pipe.ContentType.Liquid,
            NetworkType network = NetworkType.PipeLiquid)
        {
            var pipe = (Piping)RuntimeHelpers.GetUninitializedObject(typeof(Piping));
            // Unity's managed bool operator checks this for nonzero. No engine calls use the sentinel.
            typeof(UnityEngine.Object).GetField("m_CachedPtr", Instance).SetValue(pipe, (IntPtr)1);
            typeof(Pipe).GetField("pipeContentType", Instance).SetValue(pipe, content);
            var socket = new Connection(pipe) { ConnectionType = network, LocalGrid = Grid(cell) };
            typeof(Connection).GetField("_isInitialized", Instance).SetValue(socket, true);
            pipe.OpenEnds = [socket];
            var location = Grid(cell + face * SmallGrid.SmallGridSize);
            world.SmallGridCells[location] = new SmallCell(location) { Pipe = pipe };
            return pipe;
        }

        Vector3[] faces = [Vector3.left, Vector3.right, Vector3.down, Vector3.up, Vector3.back, Vector3.forward];
        int orientations = 0;
        foreach (var start in faces)
        foreach (var cap in faces.Where(axis => Vector3.Dot(axis, start) == 0))
        {
            orientations++;
            foreach (var face in faces)
            {
                world.SmallGridCells.Clear();
                AddPipe(face);
                var forward = start;
                var up = cap;
                bool changed = align(world, cell, ref forward, ref up);
                if (changed != (start != -face) || -forward != face || !faces.Contains(up) ||
                    Vector3.Dot(up, forward) != 0 || (Vector3.Dot(cap, face) == 0 && up != cap))
                    throw new InvalidOperationException($"Invalid snap from {start} with cap {cap} to pipe at {face}");
            }
        }
        check(orientations == 24, "Each of 24 inlet and cap orientations aligns to all six liquid pipe faces");

        void Reject(string reason)
        {
            var forward = Vector3.forward;
            var up = Vector3.up;
            check(!align(world, cell, ref forward, ref up) && forward == Vector3.forward && up == Vector3.up,
                $"No snap to {reason}");
            world.SmallGridCells.Clear();
        }
        world.SmallGridCells.Clear();
        AddPipe(Vector3.right, Pipe.ContentType.Gas);
        Reject("a gas pipe, even with a liquid socket");
        AddPipe(Vector3.right, network: NetworkType.Pipe);
        Reject("a non-liquid socket on a liquid pipe");
        AddPipe(Vector3.right).OpenEnds[0].LocalGrid = Grid(cell + Vector3.up * SmallGrid.SmallGridSize);
        Reject("a socket facing another cell");
        AddPipe(Vector3.right).IsCursor = true;
        Reject("a preview pipe");
        AddPipe(Vector3.right).BeingDestroyed = true;
        Reject("a pipe pending destruction");
        AddPipe(Vector3.right).OpenEnds.Clear();
        Reject("a pipe without open ends");

        AddPipe(Vector3.right);
        AddPipe(Vector3.down);
        var f = Vector3.forward;
        var u = Vector3.up;
        check(align(world, cell, ref f, ref u) && -f == Vector3.right && u == Vector3.up,
            "Multiple liquid neighbors prefer the one that preserves the cap angle");
        f = Vector3.up;
        u = Vector3.left;
        check(!align(world, cell, ref f, ref u) && f == Vector3.up && u == Vector3.left,
            "A matching inlet keeps its current orientation even with another available socket");

        world.SmallGridCells.Clear();
        AddPipe(Vector3.right);
        MillersTide.CursorChecks.Run(buildable, world, cell, check);
    }
}
