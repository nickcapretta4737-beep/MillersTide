using Assets.Scripts.Atmospherics;

namespace MillersTide;

// Keep the actual gas, temperature, pressure and combustion arithmetic from Assembly-CSharp.
internal static class TidePlugin { public const string ModId = "test", WorldId = "MillerTide"; }
internal static class GameManager
{
    public static uint GameTickCount = 0;
    public static bool RunSimulation = true;
    public static float GameTickSpeedSeconds = .5f;
}
internal static class WorldManager { public static string CurrentWorldId = TidePlugin.WorldId; }
internal sealed record WorldSetting(StartCondition StartConditionData)
{
    internal static WorldSetting Current;
}
internal sealed record StartCondition(string Id);

internal class ElectrolysisMachine
{
    public static TemperatureKelvin OutputTemperature = Chemistry.Temperature.TwentyDegrees;
    public static float ElectricEfficiency = 40f, ActiveUsedPower = 3600f, IdleUsedPower = 50f;
    public bool OnOff = true, Powered = true, Operable = true;
    protected virtual bool IsOperable => Operable;
    public int Mode = 1, Activate;
    public float UsedPower;
    public MoleQuantity ProcessedMoles;
    public ElectrolysisMachine InteractActivate => this;
    public PipeNetwork InputNetwork = new(), OutputNetwork = new();
    public int WorldGrid => 42;
    public GridController GridController = new();
    public void OnAtmosphericTick() { }

    public Atmosphere Input => InputNetwork?.Atmosphere;
    public Atmosphere Output => OutputNetwork?.Atmosphere;
    public AtmosphericsController Air => GridController.AtmosphericsController;
}

internal static class OnServer
{
    public static void Interact(ElectrolysisMachine machine, int value, bool flag = false) =>
        machine.Activate = value;
}

internal sealed class PipeNetwork { public Atmosphere Atmosphere = new(); }
internal sealed class Atmosphere
{
    public AtmosphereHelper.AtmosphereMode Mode = AtmosphereHelper.AtmosphereMode.World;
    public AtmosLifeState AtmosLifeState = AtmosLifeState.Passive;
    public PressurekPa PressureGasses => IdealGas.Pressure(GasMixture.GetTotalMolesGasses, GasMixture.Temperature, new VolumeLitres(8000));
    public MoleEnergy CombustionEnergy = MoleEnergy.Zero;
    public bool BeingDestroyed, IsAwaitingEvent, AboveArmstrong = true;
    public bool IsAboveArmstrong() => AboveArmstrong;
    public GasMixture GasMixture = GasMixtureHelper.Create();
    public VolumeLitres GetGasVolume() => new(100);
    public void Add(GasMixture mixture) => GasMixture.Add(mixture);
}

internal sealed class GridController
{
    public AtmosphericsController AtmosphericsController = new();
    public bool Solid;
    public bool CanContainAtmos(int grid, bool allowCrewModules) => grid == 42 && !allowCrewModules && !Solid;
}
internal sealed class AtmosphericsController
{
    public Atmosphere Sample = new() { Mode = AtmosphereHelper.AtmosphereMode.Global }, Room = new();
    public bool Local = true;
    public Atmosphere GetAtmosphereLocal(int grid, bool allowCrewModules) => Local && grid == 42 && !allowCrewModules ? Room : null;
    public Atmosphere SampleGlobalAtmosphere(int grid) => grid == 42 ? Sample : null;
    public Atmosphere CloneGlobalAtmosphere(int grid, bool allowCrewModules) => grid == 42 && !allowCrewModules ? Room : null;
}
