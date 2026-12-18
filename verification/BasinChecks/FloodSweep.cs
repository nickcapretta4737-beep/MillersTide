using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Structures;
using UnityEngine;

namespace MillersTide;

internal readonly record struct TidePersistedCell(int X, int Y, int Z);
internal readonly record struct TidePersistedFloodCell(TidePersistedCell Cell, float ReleaseFront);

internal sealed class TidePersistedWaveState
{
    internal TidePersistedFloodCell[] FloodedCells = Array.Empty<TidePersistedFloodCell>();
    internal long[] FloodDamagedPrinterIds = Array.Empty<long>();
}

internal sealed partial class WaveImpact
{
    private readonly Action<Human, Vector3, float, long> _notifyPlayerHit;
    private readonly Action<Human, Vector3, float, long> _notifyStructureHit;
    internal Func<Structure, Vector3, Vector3, bool> Shielded;

    internal void SweepSupports(IEnumerable<Structure> supports, Vector3 normal, float front, float crestTop)
    {
        bool refreshApertures = BeginFloodSearch(front);
        ReleaseRoomFlooding(front);
        foreach (Structure support in supports)
        {
            float distance = Vector3.Dot(support.CenterPosition, normal);
            if (support is Door door)
                CollectFloodEntrance(door, distance, front, door.CenterPosition.y, crestTop);
            else if (refreshApertures)
                CollectFloodSupport(support, distance, front, support.CenterPosition.y, crestTop);
        }
        ApplyRoomFlooding(normal, front, crestTop, refreshApertures);
    }

    internal TidePersistedWaveState Save() => new() { FloodedCells = CaptureFloodedCells() };
    internal void Load(TidePersistedWaveState state) => RestoreRoomFlooding(state);
    internal HashSet<WorldGrid> Held => _floodedCells.Keys.ToHashSet();

    private bool IsSheltered(Structure target, Vector3 point, Vector3 direction) => Shielded?.Invoke(target, point, direction) == true;
    private static bool IsIntactSeal(Structure structure) => structure && !structure.IsBeingDestroyed && !structure.CanAirPass;
    private static TidePersistedCell CaptureCell(WorldGrid grid) => new(grid.Value.x, grid.Value.y, grid.Value.z);
    private static WorldGrid RestoreCell(TidePersistedCell cell) => new(cell.X, cell.Y, cell.Z);
    private static void LogImpactTargetFailure(Exception exception) => throw new InvalidOperationException("Flood sweep threw unexpectedly.", exception);
}
