using Assets.Scripts.GridSystem;
using UnityEngine;

namespace MillersTide;

// Use Stationeers' actual WorldGrid, Grid3 and SmallGrid dimensions. Only the scene,
// shelter outcomes and the cable's electrical state are simulated.
internal sealed record Frame(bool Intact);

internal static class TideRollCover
{
    internal static Func<Vector3, bool> ContainsCable = _ => false;
}

internal sealed class GridController
{
    internal static readonly GridController World = new();
    internal readonly Dictionary<WorldGrid, Frame> Frames = [];
    internal readonly HashSet<WorldGrid> Queries = [];
    internal T Get<T>(WorldGrid cell) where T : class
    {
        if (!Queries.Add(cell)) throw new InvalidOperationException("Duplicate frame lookup");
        return Frames.GetValueOrDefault(cell) as T;
    }
}

internal sealed class Cable(Vector3 center, params Grid3[] cells)
{
    internal enum Type { normal, heavy }
    internal Type CableType { get; init; }
    internal bool IsCursor => false;
    internal bool IsBeingDestroyed { get; private set; }
    internal bool Indestructable => false;
    internal bool RupturedPrefab => true;
    internal object CableNetwork { get; init; } = new();
    internal (bool Indestructable, bool Defend) DamageState => default;
    internal long ReferenceId => 1;
    internal GridController GridController => GridController.World;
    internal Vector3 CenterPosition { get; } = center;
    internal Vector3 ThingTransformPosition { get; init; } = center;
    internal Quaternion ThingTransformRotation => Quaternion.identity;
    internal bool IsStraight => StraightUnitLength > 0;
    internal int StraightUnitLength { get; } = cells.Length;
    internal Grid3[] _gridsSmall { get; init; } = cells;
    internal Cable GridBounds => this;
    internal object GetLocalSmallGrid(Vector3 position, Quaternion rotation) => _gridsSmall;
    internal void Break() => IsBeingDestroyed = true;
    public static implicit operator bool(Cable cable) => cable != null;
}

internal sealed partial class WaveImpact
{
    private readonly List<(Cable Target, float Front, long Id, Vector3 Position)> _sweepTargets = [];
    internal bool Room { get; init; }
    internal bool Cover { get; init; }
    private bool InsideEquipmentShelter(Vector3 position) => Room;
    private bool IsSheltered(Cable cable, Vector3 position, Vector3 upstream) => Cover;
    private static bool IsIntactSeal(Frame frame) => frame is { Intact: true };

    internal bool Survives(Cable cable, float start = -5000f, float end = 5000f)
    {
        _sweepTargets.Clear();
        CollectCableContacts(cable, Vector3.right, start, end, 210f);
        foreach (var hit in _sweepTargets.OrderBy(t => t.Front))
        {
            GridController.World.Queries.Clear();
            ApplyCableHit(hit.Target, hit.Position, Vector3.left);
        }
        return !cable.IsBeingDestroyed;
    }
}
