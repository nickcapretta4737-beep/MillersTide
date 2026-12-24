using System;
using System.IO;
using System.Reflection;
using System.Xml.Serialization;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Motherboards;
using MillersTide;
using Weather;

internal static class StationRoundTrip
{
    private const BindingFlags Callbacks = BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly MethodInfo Write = typeof(TideWeatherFilters).GetMethod("WriteFilter", Callbacks)!;
    private static readonly MethodInfo Save = typeof(TideWeatherFilters).GetMethod("SaveFilter", Callbacks)!;
    private static readonly MethodInfo Load = typeof(TideWeatherFilters).GetMethod("LoadFilter", Callbacks)!;
    private static readonly MethodInfo Report = typeof(TideWaveSignal).GetMethod("ReportLocalWeather", Callbacks)!;
    private static readonly XmlSerializer Serializer = new(typeof(ThingSaveData));

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static void Set(WeatherStation station, double value) =>
        Require(!(bool)Write.Invoke(null, [station, LogicType.Setting, value])!, "Setting escaped the station hook");

    private static double Read(WeatherStation station, LogicType pin)
    {
        object[] args = [station, pin, 123d];
        Report.Invoke(null, args);
        return (double)args[2];
    }

    private static ThingSaveData SaveXml(WeatherStation station)
    {
        var data = station.SerializeSave();
        data.States.Add(new InteractableState { StateName = "Power", State = 1 });
        Save.Invoke(null, [station, data]);
        using var xml = new MemoryStream();
        Serializer.Serialize(xml, data);
        xml.Position = 0;
        var restored = (ThingSaveData)Serializer.Deserialize(xml)!;
        Require(restored.States.Exists(s => s.StateName == "Power" && s.State == 1), "Native state lost on save");
        return restored;
    }

    internal static void Run(TideWaveSignal signal, TideWeatherFilterNetwork network)
    {
        GameManager.RunSimulation = true;
        WorldManager.CurrentWorldId = TidePlugin.WorldId;
        WeatherStation.AllWeatherStations.Clear();
        NetworkBase.Clients.Clear();
        var filters = new[] { TideWeatherFilters.Wave, TideWeatherFilters.Rain, TideWeatherFilters.Gale, 0,
            TideWeatherFilters.Superstorm, TideWeatherFilters.OceanFog, TideWeatherFilters.DeadCalm };
        const int count = 64;
        var saves = new ThingSaveData[count];
        var expected = new int[count];
        for (int i = 0; i < count; i++)
        {
            var station = new WeatherStation { ReferenceId = i + 1 };
            expected[i] = filters[i % filters.Length];
            Set(station, TideWeatherFilters.Gale);
            Set(station, expected[i]);
            Set(station, double.NaN);
            Set(station, 1.5);
            Set(station, 123456789);
            Require(TideWeatherFilters.Read(station) == expected[i], $"Invalid write changed station {i}");
            saves[i] = SaveXml(station);
        }

        // Discard queued writes. Load fresh objects before their network IDs are assigned.
        network.ResetSession();
        TideWeatherFilters.ResetSession();
        signal.SetFrame(new TideSchedule.Frame(100, 0, 55, 1200));
        WeatherManager.CurrentWeatherEvent = new WeatherEvent { Id = "Rain" };
        WeatherManager.NativeSeconds = -12;
        WeatherManager.IsWeatherEventRunning = true;
        var stations = WeatherStation.AllWeatherStations;
        for (int i = 0; i < count; i++)
        {
            var station = new WeatherStation { Position = new TestVector(0, 20) };
            Load.Invoke(null, [station, saves[i]]);
            station.ReferenceId = (1L << 36) + i;
            stations.Add(station);
            Require(Read(station, LogicType.Setting) == expected[i], $"Restored selection mismatch at {i}");
        }
        var malformed = new ThingSaveData();
        malformed.States.Add(new InteractableState { StateName = "MillerTideWeatherFilter", State = 123456789 });
        Load.Invoke(null, [stations[3], malformed]);
        Require(TideWeatherFilters.Read(stations[3]) == 0, "Unknown saved hash was accepted");

        void CheckOverlap(WeatherStation station, int hash, int timer)
        {
            Require(Read(station, LogicType.Mode) == (hash == 0 ? 0 : 2) &&
                Read(station, LogicType.NextWeatherHash) == hash &&
                Read(station, LogicType.NextWeatherEventTime) == timer, "Overlapping reports crossed stations");
        }
        CheckOverlap(stations[0], TideWeatherFilters.Wave, -5);
        CheckOverlap(stations[1], TideWeatherFilters.Rain, -12);
        CheckOverlap(stations[2], 0, 0);
        CheckOverlap(stations[3], TideWeatherFilters.Wave, -5);

        var peer = new Client { connectionId = 81, state = ClientState.Joining };
        NetworkBase.Clients.Add(peer);
        void Poll()
        {
            typeof(TideWeatherFilterNetwork).GetField("nextPoll", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(network, 0L);
            network.Tick();
        }
        void Deliver(Client client, int expectedUpdates)
        {
            GameManager.RunSimulation = false;
            int updates = 0;
            foreach (var bytes in client.Messages)
            {
                using var reader = new RocketBinaryReader(new MemoryStream(bytes));
                var packet = new TideWeatherFilterMessage();
                packet.Deserialize(reader);
                packet.Process(NetworkManager.HostId);
                if (packet.StationId != 0) updates++;
            }
            client.Messages.Clear();
            network.Tick();
            Require(updates == expectedUpdates, $"Expected {expectedUpdates} station updates, got {updates}");
            for (int i = 0; i < count; i++)
            {
                var replica = new WeatherStation { ReferenceId = stations[i].ReferenceId };
                Require(Read(replica, LogicType.Setting) == expected[i], $"Client selection mismatch at {i}");
            }
            GameManager.RunSimulation = true;
        }

        Poll();
        Require(peer.Messages.Count == 0, "Snapshot sent before client was ready");
        peer.state = ClientState.Ready;
        Poll();
        Deliver(peer, Array.FindAll(expected, hash => hash != 0).Length);
        Set(stations[0], expected[0] = TideWeatherFilters.Rain);
        Set(stations[1], expected[1] = 0);
        Set(stations[2], expected[2]); // Repeated configuration must not retransmit.
        Poll();
        Deliver(peer, 2);

        var late = new Client { connectionId = 82, state = ClientState.Ready };
        NetworkBase.Clients.Add(late);
        TideWeatherFilters.ResetSession();
        Poll();
        Deliver(late, Array.FindAll(expected, hash => hash != 0).Length);
        Require(peer.Messages.Count == 0, "Fresh snapshot leaked to an existing client");
        network.ResetSession();
        TideWeatherFilters.ResetSession();
        NetworkBase.Clients.Clear();
        stations.Clear();
        Console.WriteLine($"PASS {count} XML station reloads, overlapping rain and wave, join snapshots, changes and resets.");
    }
}
