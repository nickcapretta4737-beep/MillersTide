using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Motherboards;
using Assets.Scripts.Objects.Structures;
using MillersTide;
using Mode = Assets.Scripts.Atmospherics.AtmosphereHelper.AtmosphereMode;
using static MillersTide.TidePassiveDrain;

internal static class AirlockChecks
{
    private sealed class TestDoor : Door { public override bool IsOpen { get; set; } }
    private static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    internal static void Run(Func<Mode, double, double, double, double, Atmosphere> make, Action<bool, string> check)
    {
        const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        var board = typeof(AirlockControlBase);
        var sync = board.GetField("_lockGasSensors", hidden);
        var flag = typeof(Motherboard).GetField("_flag", hidden);
        var inside = Empty<TestDoor>();
        var outside = Empty<TestDoor>();
        var sensor = Empty<GasSensor>();
        var world = GridController.World;
        GridController.World = Empty<GridController>();
        Atmosphere RoomCell(Room room)
        {
            var cell = make(Mode.World, 0, 0, 300, 7738);
            cell.ParentGridController = GridController.World;
            cell.Room = room;
            return cell;
        }
        void Observe(Enum state, Room room)
        {
            AirlockControlBase controller = state is AirlockControlState
                ? Empty<AirlockControl>() : Empty<AdvancedAirlockControl>();
            flag.SetValue(controller, (int)(object)state);
            board.GetField("_interiorAirlock", hidden).SetValue(controller, inside);
            board.GetField("_exteriorAirlock", hidden).SetValue(controller, outside);
            sensor.WorldAtmosphere = RoomCell(room);
            board.GetField("_gasSensors", hidden).SetValue(controller, new List<GasSensor> { sensor });
            sync.SetValue(controller, new object());
            TideAirlockDrain.Observe(controller, sync.GetValue(controller));
        }

        var line = make(Mode.Network, 100, 0, 300, 20);
        var control = RoomCell(Empty<Room>());
        AtmosphereHelper.Mix(control, line, AtmosphereHelper.MatterState.Gas);
        check(control.PressureGasses.ToDouble() > .25, "Native floor drain backflow raises a dry chamber above the 5 Pa threshold");
        line = make(Mode.Network, 100, 0, 300, 20);
        foreach (var state in new Enum[] { AirlockControlState.Depressurizing, AirlockControlState.Pressurizing,
            AdvancedAirlockState.DepressurizingInternal, AdvancedAirlockState.DepressurizingExternal,
            AdvancedAirlockState.PressurizingInternal, AdvancedAirlockState.PressurizingExternal })
        {
            var room = Empty<Room>();
            var chamber = RoomCell(room);
            Observe(state, room);
            if (AllowGasMix(chamber, line))
                AtmosphereHelper.Mix(chamber, line, AtmosphereHelper.MatterState.Gas);
            check(chamber.PressureGasses.ToDouble() == 0 && Math.Abs(line.PressureGasses.ToDouble() - 100) < 1e-6 &&
                AllowGasMix(RoomCell(Empty<Room>()), line), $"{state} isolates the drain across the sensor room only");
            check(!TideAirlockDrain.Isolated(room, Stopwatch.GetTimestamp() + 3 * Stopwatch.Frequency),
                "A lost controller or cancelled cycle releases the seal");
        }
        var active = Empty<Room>();
        Observe(AirlockControlState.Depressurizing, active);
        var wet = make(Mode.World, 100, 2, 300, 7738);
        wet.Room = active;
        wet.ParentGridController = GridController.World;
        var empty = make(Mode.Network, 0, 0, 300, 20);
        double moved = CollectLiquid(wet, empty, new VolumeLitres(1e6), .99f);
        check(moved > 0 && Math.Abs(wet.GasMixture.VolumeLiquids.ToDouble() +
            empty.GasMixture.VolumeLiquids.ToDouble() - 2) < 1e-6, "Airlock liquid intake still moves real water without loss");
        WorldSetting.Current.Id = "Mars";
        check(AllowGasMix(wet, line), "Even a marked room cannot change another map");
        WorldSetting.Current.Id = TidePlugin.WorldId;
        var idle = Empty<Room>();
        Observe(AirlockControlState.Pressurized, idle);
        Observe(AdvancedAirlockState.PressurizedExternal, idle);
        outside.IsOpen = true;
        Observe(AirlockControlState.Depressurizing, idle);
        outside.IsOpen = false;
        NetworkManager.NetworkRole = NetworkRole.Client;
        Observe(AdvancedAirlockState.DepressurizingExternal, idle);
        NetworkManager.NetworkRole = NetworkRole.Server;
        check(AllowGasMix(RoomCell(idle), line), "Idle boards, open doors and clients leave gas mixing alone");
        GridController.World = world;
    }
}
