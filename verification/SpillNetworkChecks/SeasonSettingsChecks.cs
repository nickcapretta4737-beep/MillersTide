using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using BepInEx.Configuration;
using LaunchPadBooster.Networking;
using MillersTide;
using UnityEngine;

internal static class SeasonSettingsChecks
{
    internal static void Run(Action<bool, string> check)
    {
        GameManager.GameState = GameState.Running;
        GameManager.RunSimulation = true;
        NetworkManager.NetworkRole = NetworkRole.Server;
        WorldManager.CurrentWorldId = TidePlugin.WorldId;
        var config = new ConfigFile();
        using (var local = new TideSeasonSettings(config, []))
        {
            check(local.Enabled && config.Entry == null, "local host used dedicated settings");
            TidePersistence.SeasonsEnabled = false;
            check(!local.Enabled, "local opt-out ignored");
        }

        GameManager.IsBatchMode = true;
        using (var host = new TideSeasonSettings(config, []))
        {
            check(!host.Enabled && config.Entry.Value, "dedicated server lost the saved opt-out");
            TidePersistence.SeasonsEnabled = true;
            config.Entry.Value = false;
            check(!host.Enabled && TidePersistence.SeasonsEnabled, "server override changed the saved selection");
            var ready = new Client();
            var joining = new Client { state = ClientState.Joining };
            NetworkBase.Clients = [ready, joining, new() { IsHost = true }];
            host.Tick();
            host.Tick();
            check(Messages.Seasons.Count == 1 && Messages.Seasons[0].Target == ready &&
                !Messages.Seasons[0].Packet.Enabled, "wrong season recipients or throttle");
            joining.state = ClientState.Ready;
            joining.Failed = true;
            Time.unscaledTime += 0.6f;
            host.Tick();
            joining.Failed = false;
            Time.unscaledTime += 0.6f;
            host.Tick();
            check(Messages.Seasons.Count == 2 && Messages.Seasons[1].Target == joining, "failed join was not retried");
            config.Entry.Value = true;
            Time.unscaledTime += 0.6f;
            host.Tick();
            check(Messages.Seasons.Count == 4 && Messages.Seasons[3].Packet.Enabled, "server change was not sent");
            Time.unscaledTime += 5f;
            host.Tick();
            check(Messages.Seasons.Count == 6, "missing periodic refresh");
        }
        config.Entry.Value = false;
        TidePersistence.SeasonsEnabled = false;
        using (var forceOn = new TideSeasonSettings(config, ["-MillerTideNoSeasons", "-millertideseasons"]))
            check(forceOn.Enabled && !TidePersistence.SeasonsEnabled, "force on ignored or saved");
        TidePersistence.SeasonsEnabled = true;
        GameManager.IsBatchMode = false;
        using (var forceOff = new TideSeasonSettings(config, ["-MillerTideNoSeasons"]))
            check(!forceOff.Enabled && TidePersistence.SeasonsEnabled, "force off ignored or saved");

        GameManager.RunSimulation = false;
        NetworkManager.NetworkRole = NetworkRole.Client;
        using var client = new TideSeasonSettings(config, ["-MillerTideSeasons"]);
        using var stream = new MemoryStream();
        Messages.Seasons.Last().Packet.Serialize(new RocketBinaryWriter(stream));
        stream.Position = 0;
        var update = new TideSeasonMessage();
        update.Deserialize(new RocketBinaryReader(stream));
        long id = NetworkManager.HostId;
        update.Process(id + 1);
        check(stream.Length == 5 && !client.Enabled, "client enabled seasons without a valid host packet");
        WorldManager.Seed++;
        update.Process(id);
        WorldManager.Seed--;
        check(!client.Enabled, "wrong seed accepted");
        update.Process(id);
        check(client.Enabled, "client missed host settings");
        NetworkManager.HostId++;
        check(!client.Enabled, "old host settings survived a change of host");
        Messages.Seasons[0].Packet.Process(NetworkManager.HostId);
        check(!client.Enabled, "client ignored disabled seasons");
        update.Process(NetworkManager.HostId);
        client.ResetSession();
        check(!client.Enabled && Relay.Registered.Count(t => t == typeof(TideSeasonMessage)) == 1,
            "client state leaked or double registration");
        Console.WriteLine("PASS season choices, dedicated overrides, late joins, retries, throttle and host-only delivery");
    }
}
