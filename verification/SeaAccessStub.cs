using Assets.Scripts;
using Assets.Scripts.GridSystem;

namespace MillersTide;

// BasinChecks exercises the actual voxel search. Supply just its per-sample
// result to isolate the client presentation and device integration here.
internal sealed class TideSeaAccess
{
    internal static bool Connected = true;
    internal static int Probes;
    internal static Grid3 Last;
    internal void BeginSample() { }
    internal bool ReachesSea(GridController world, Grid3 start)
    {
        Probes++;
        Last = start;
        return Connected;
    }
}
