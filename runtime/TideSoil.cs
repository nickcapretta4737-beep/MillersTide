using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

// Only for real liquid in the planet's world grid. The rendered ocean
// and the moving crest are independent of these finite pools.
internal static class TideSoil
{
    // Groundwater and a spill share the same liquid in a room. Once the
    // floor is saturated, neither should disappear during the next mix.
    // Brief pre-wave withdrawal can halt inflow but cannot drain a room.
    internal static bool Absorbs(GridController world, WorldGrid grid) =>
        Touches(world, grid) && (grid.Value.y * .1f - 1f >= TideSchedule.SeaLevel ||
            !RoomController.IsRoomValid(world.RoomController?.GetRoom(grid)));

    internal static bool Touches(GridController world, WorldGrid grid) =>
        !HasFloor(world, grid.Value) && GroundAtFloor(grid);

    // A damaged but still airtight frame can be in contact with soil.
    // The groundwater caller checks overlaid panels and welds separately.
    internal static bool GroundAtFloor(WorldGrid grid)
    {
        Grid3 here = grid.Value;
        // WorldGrid centers are odd whole metres, including at negative X/Z.
        int x = here.x / 10, y = here.y / 10, z = here.z / 10;
        if (y < 1 || VoxelTerrain.Octree?.Root == null || VoxelTerrain.ReadOnlyOctree == null) return false;
        int limit = VoxelConstants.Offset;
        if (y >= VoxelConstants.Size || x < 1 - limit || x >= limit ||
            z < 1 - limit || z >= limit || !WorldManager.HasGravityAtHeight(y)) return false;

        // The two-metre footprint has four 1 m columns. Check live densities
        // straddling the floor, including partially filled slopes and edits.
        // Sampling deeper would absorb a falling stream before it lands.
        for (int ix = x - 1; ix <= x; ix++)
        for (int iz = z - 1; iz <= z; iz++)
        {
            if ((y > 1 && Solid(ix, y - 2, iz)) || Solid(ix, y - 1, iz))
                return !Cell.IsInCrewModule(grid, out _) &&
                    !PlanetaryAtmosphereSimulation.IsInSpaceAtmosphere(grid);
        }
        return false;
    }

    private static bool Solid(int x, int y, int z) =>
        VoxelTerrain.GetDensityWorldSpace(new Vector3Int(x, y, z)) >= 127f / 255f;

    // A horizontal panel can be registered to either side of the face.
    // Inspect structure slots because terrain can also close an air link.
    internal static bool HasFloor(GridController world, Grid3 here)
    {
        Grid3 below = here - Grid3.Up;
        return HoldsWater(world.Get<Structure>(below, StructureElement.Center)) ||
            HoldsWater(world.Get<Structure>(here, StructureElement.Down)) ||
            HoldsWater(world.Get<Structure>(below, StructureElement.Up));
    }

    private static bool HoldsWater(Structure part) =>
        part && !part.IsCursor && !part.IsBeingDestroyed && !part.CanAirPass && part is not Door { IsOpen: true };

    // Mole.Clear preserves the species and sets the game's replication flags.
    internal static void ClearWater(ref GasMixture mix)
    {
        if (mix.Water.Quantity > MoleQuantity.Zero) mix.Water.Clear();
        if (mix.PollutedWater.Quantity > MoleQuantity.Zero) mix.PollutedWater.Clear();
    }
}
