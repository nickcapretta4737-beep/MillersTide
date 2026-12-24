using Assets.Scripts.Atmospherics;

namespace MillersTide;

// Use native gas mixtures and archive models, with just the world and room queries simulated.
internal static class TidePlugin { public const string ModId = "test", WorldId = "MillerTide"; }
internal static class Debug
{
    public static void Log(string message) => Console.WriteLine(message);
    public static void LogWarning(string message) => throw new Exception(message);
}
internal static class GameManager { public static bool RunSimulation = true; }
internal static class WorldManager { public static string CurrentWorldId => WorldSetting.Current.Id; }
internal class WorldSetting
{
    public static readonly WorldSetting Current = new();
    public string Id = TidePlugin.WorldId;
}
internal enum WorldGrid { Outdoor, Enclosed, Crew, Space, Blocked }
internal class GridController
{
    public static readonly GridController World = new();
    public GridController RoomController => this;
    public object GetRoom(WorldGrid grid) => grid == WorldGrid.Enclosed ? this : null;
    public bool CanContainAtmos(WorldGrid grid, bool allowCrewModules) => grid != WorldGrid.Blocked;
}
internal static class Cell
{
    public static bool IsInCrewModule(WorldGrid grid, out object crew)
    {
        crew = null;
        return grid == WorldGrid.Crew;
    }
}
internal static class PlanetaryAtmosphereSimulation
{
    private static readonly Assets.Scripts.GlobalGasMix Planet = new(new VolumeLitres(8000));
    public static Assets.Scripts.GlobalGasMix GetGlobalGasMix() => Planet;
    public static bool IsInSpaceAtmosphere(WorldGrid grid) => grid == WorldGrid.Space;
}
internal class Atmosphere
{
    public AtmosphereHelper.AtmosphereMode Mode = AtmosphereHelper.AtmosphereMode.World;
    public GridController ParentGridController = GridController.World;
    public bool BeingDestroyed;
    public object Room;
    public WorldGrid WorldGrid;
    public GasMixture GasMixture;
    public int Updates;
    public void Load(AtmosphereSaveData data) { }
    public void UpdateCache() => Updates++;
}
