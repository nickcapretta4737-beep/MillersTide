using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Util;
using MillersTide;
using Util.Commands;

namespace Assets.Scripts
{
    public static class ConsoleWindow
    {
        public static readonly List<string> Reports = new();
        public static void Print(string report) => Reports.Add(report);
    }
}

namespace Util.Commands
{
    [Flags] public enum CommandScope { InGame = 1, HostOrSinglePlayer = 2 }
    public abstract class CommandBase
    {
        protected const string ERROR_INVALID_SYNTAX = "Invalid syntax";
        protected const string ERROR_INVALID_ARGUMENTS = "Invalid arguments";
        public abstract string[] Arguments { get; }
        public abstract string HelpText { get; }
        public abstract bool IsLaunchCmd { get; }
        public abstract CommandScope Scope { get; }
        public abstract string Execute(string[] args);
        public virtual IEnumerable<string> GetCompletions(int index, string prefix) => null;
        protected bool EnforceScope(string key) => GameManager.GameState == GameState.Running &&
            Scope == (CommandScope.InGame | CommandScope.HostOrSinglePlayer) && !NetworkManager.IsClient;
    }
    public static class CommandLine
    {
        public static readonly Dictionary<string, CommandBase> Entries = new();
        public static IReadOnlyDictionary<string, CommandBase> CommandsMap => Entries;
        public static void AddCommand(string key, CommandBase value) => Entries.Add(key, value);
    }
}

internal static class WaterCommandChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var basin = new Basin(y: 13, width: 1, length: 1, depth: 1, roof: true, omit: (1, 0, 0));
        var grid = basin.Volume.Single();
        basin.World.TerrainFaces.Add(grid.Value.Middle(grid.Value + Grid3.East));
        SealedRoomChecks.RegisterConnectedRoom(basin);
        var cell = AtmosphericsController.World.Atmospheres[grid];
        double Litres() => cell.TotalVolumeLiquids.Value;
        using var commands = new TideWaterCommands(basin.Water);
        var toggle = CommandLine.CommandsMap["seepage"];
        var drain = CommandLine.CommandsMap["clearroomwater"];
        Basin.Mix();
        check(Litres() > 0 && toggle.Execute([]).Contains("ON") && !toggle.IsLaunchCmd && !drain.IsLaunchCmd,
            "F3 commands register, default on and report status without changing it");
        double wet = Litres();
        NetworkManager.IsClient = true;
        toggle.Execute(["off"]);
        drain.Execute([]);
        NetworkManager.IsClient = false;
        GameManager.RunSimulation = false;
        toggle.Execute(["off"]);
        drain.Execute([]);
        GameManager.RunSimulation = true;
        WorldManager.CurrentWorldId = "Moon";
        toggle.Execute(["off"]);
        drain.Execute([]);
        WorldManager.CurrentWorldId = TidePlugin.WorldId;
        toggle.Execute(["off", "now"]);
        toggle.Execute(["oops"]);
        drain.Execute(["all"]);
        Basin.Mix();
        check(Litres() > wet && TidePersistence.SeepageEnabled && ConsoleWindow.Reports.Count == 0,
            "clients, inactive simulation, foreign worlds and malformed commands cannot clear rooms or change seepage");
        wet = Litres();
        toggle.Execute(["OFF"]);
        Basin.Mix();
        check(!TidePersistence.SeepageEnabled && wet == Litres(), "seepage off keeps standing water");
        drain.Execute([]);
        check(drain.Execute([]).Contains("pending") && wet == Litres(), "duplicate clear queues one simulation pass");
        Basin.Mix();
        commands.Tick();
        commands.Tick();
        check(Litres() == 0 && ConsoleWindow.Reports.Count == 1 && !TidePersistence.SeepageEnabled,
            "cleanup reports once and preserves the saved setting");
        toggle.Execute(["on"]);
        Basin.Mix();
        check(Litres() > 0, "seepage on resumes supply after cleanup");
        drain.Execute([]);
        Basin.Mix();
        check(Litres() == 0 && TidePersistence.SeepageEnabled, "cleanup runs after inflow without disabling seepage");
        Basin.Mix();
        check(Litres() > 0, "active sources can refill a room on the next tick");
        commands.Tick();
        CommandLine.Entries["seepage"] = drain;
        commands.Dispose();
        toggle.Execute(["off"]);
        check(TidePersistence.SeepageEnabled && CommandLine.CommandsMap.Count == 1 &&
            CommandLine.CommandsMap["seepage"] == drain, "stale commands are inert and removal preserves other registrations");
        CommandLine.Entries.Clear();
        ConsoleWindow.Reports.Clear();
    }
}
