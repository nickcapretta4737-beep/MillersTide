using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Util.Commands;

namespace MillersTide;

// The native server console and authenticated serverrun requests use this
// same registry. A joining client must never write a setting or a room.
internal sealed class TideWaterCommands : IDisposable
{
    private readonly TideRoomWater water;
    private readonly WaterCommand seepage, clear;
    private bool disposed;

    internal TideWaterCommands(TideRoomWater water)
    {
        this.water = water;
        seepage = new WaterCommand(this, "seepage");
        clear = new WaterCommand(this, "clearroomwater");
        try
        {
            seepage.Register();
            clear.Register();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Tick()
    {
        if (!disposed && water.TryTakeClearReport(out var report))
            ConsoleWindow.Print(report);
    }

    public void Dispose()
    {
        disposed = true;
        seepage.Unregister();
        clear.Unregister();
    }

    private sealed class WaterCommand : CommandBase
    {
        private readonly TideWaterCommands owner;
        private readonly string key;
        private static readonly string[] Options = { "[on|off|status]" };
        private static readonly string[] Modes = { "on", "off", "status" };
        private bool IsClear => key == "clearroomwater";

        internal WaterCommand(TideWaterCommands owner, string key)
        {
            this.owner = owner;
            this.key = key;
        }

        internal void Register()
        {
            if (!CommandLine.CommandsMap.ContainsKey(key))
                CommandLine.AddCommand(key, this);
            else
                UnityEngine.Debug.LogWarning($"Miller's Tide left the existing {key} command in place.");
        }

        internal void Unregister()
        {
            if (CommandLine.CommandsMap is IDictionary<string, CommandBase> commands &&
                commands.TryGetValue(key, out var cmd) && ReferenceEquals(cmd, this))
                commands.Remove(key);
        }

        public override string HelpText => IsClear
            ? "Remove loose clean and polluted water from all rooms once. Active leaks can refill them."
            : "Check or change groundwater seepage for this Miller's Tide save. Existing water stays in place.";
        public override string[] Arguments => IsClear ? Array.Empty<string>() : Options;
        public override bool IsLaunchCmd => false;
        public override CommandScope Scope => CommandScope.InGame | CommandScope.HostOrSinglePlayer;

        public override IEnumerable<string> GetCompletions(int argIndex, string prefix)
        {
            if (IsClear || argIndex != 0) yield break;
            foreach (var mode in Modes)
                if (mode.StartsWith(prefix ?? "", StringComparison.OrdinalIgnoreCase)) yield return mode;
        }

        public override string Execute(string[] args)
        {
            if (owner.disposed || !TidePlugin.IsWorldSession()) return null;
            if (NetworkManager.IsClient)
                return $"Only the host can run {key}. Authorized server admins can use serverrun {key}.";
            if (!EnforceScope(key) || !GameManager.RunSimulation) return null;
            if (IsClear)
            {
                if (args.Length != 0) return ERROR_INVALID_SYNTAX;
                return owner.water.QueueRoomClear()
                    ? "Clearing loose water from all rooms on the next atmosphere update. Active sources can refill them."
                    : "A room water cleanup is already pending.";
            }

            if (args.Length > 1) return ERROR_INVALID_SYNTAX;
            switch (args.Length == 0 ? "status" : args[0].ToLowerInvariant())
            {
                case "on":
                case "enable":
                    TidePersistence.SetSeepage(true);
                    break;
                case "off":
                case "disable":
                    TidePersistence.SetSeepage(false);
                    break;
                case "status":
                    break;
                default:
                    return ERROR_INVALID_ARGUMENTS;
            }
            return TidePersistence.SeepageEnabled
                ? "Water seepage is ON for this world."
                : "Water seepage is OFF for this world. Existing water, waves and breaches are unchanged.";
        }
    }
}
