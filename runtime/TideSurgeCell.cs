using Assets.Scripts.GridSystem;

namespace MillersTide;

// Direction is one incoming grid step in decimetres. Delay is measured in
// seconds from this mixing pass to the instant water enters the near face.
internal readonly record struct TideSurgeCell(Grid3 Grid, Grid3 Direction, float Delay);
