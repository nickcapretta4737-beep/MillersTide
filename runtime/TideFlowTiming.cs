namespace MillersTide;

// Water inside the grid moves faster than the offshore crest. Keep the
// renderer, inlet budget and finite-volume transfers on the same scale.
internal static class TideFlowTiming
{
    internal const int Multiplier = 3;
    internal const double SurgeCellSeconds = 2d / (TideSchedule.CrestSpeed * Multiplier);
    internal const float FlowCellSeconds = .18f / Multiplier;
}
