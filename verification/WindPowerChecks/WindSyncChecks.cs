using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using MillersTide;
using Objects;
using UnityEngine;
using TerrainSystem;

internal static class WindSyncChecks
{
    private static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    private static void Deliver(byte[] bytes, long source = 37)
    {
        using var reader = new RocketBinaryReader(bytes);
        var packet = new TideWindMessage();
        packet.Deserialize(reader);
        packet.Process(source);
    }

    internal static void Run(TideWind runtime, TideWeatherFront fog)
    {
        OcclusionManager.ClearAll();
        runtime.ResetSession();
        var field = new GridController();
        GameManager.RunSimulation = true;
        NetworkManager.NetworkRole = NetworkRole.Server;
        var joining = new Client();
        var self = new Client { IsHost = true, state = ClientState.Ready };
        var client = new Client { state = ClientState.Ready };
        NetworkBase.Clients.AddRange([self, joining, client]);
        // Keep the first machine clear of neighboring inlet paths so changing
        // water beneath it changes exactly one reading.
        var rotors = Enumerable.Range(1, 96).Select(i => new WindTurbineGenerator {
            ReferenceId = 2000 + i, CenterPosition = i==1 ? new(-120,23,111) : new(2*(i%12)-11, 23, 2*(i/12)-7) }).ToArray();
        foreach (var t in rotors) OcclusionManager.Register(t);
        var first = new WorldGrid(rotors[0].CenterPosition).Value;
        AtmosphereHelper.Water[first] = 24;
        TideWind.UpdateWind();
        for (int i=0; i<=8; i++)
        {
            Time.unscaledTime += 1f/32;
            runtime.RefreshOutdoorAir();
            if (i < 7) Require(client.Inbox.Count == 0, "Published a partial bank during server warmup");
        }
        var expected = rotors.Select(t => t.CalculateGenerationRate()).ToArray();
        Require(expected[0] == 0 && expected.Skip(1).All(w => w > 0), "Server did not sample its flooded bank");
        var batch = client.Inbox.ToArray();
        Require(batch.Length == 3 && batch.Sum(a=>a.Length) == 96*25+3*24 &&
            batch.Max(a=>a.Length) == 949 && self.Inbox.Count == 0 && joining.Inbox.Count == 0,
            "Wind chunks exceeded the target size or went to a loading client");
        client.Inbox.Clear();
        Time.unscaledTime += .5f;
        runtime.RefreshOutdoorAir();
        Require(client.Inbox.Count == 0, "Unchanged bank sent before refresh");
        Time.unscaledTime += 2;
        runtime.RefreshOutdoorAir();
        Require(client.Inbox.Count == 3, "Missing refresh for late join");
        var repeat = client.Inbox.ToArray();
        client.Inbox.Clear();
        AtmosphereHelper.Water.Clear();
        Time.unscaledTime += .25f;
        runtime.RefreshOutdoorAir();
        var dry = client.Inbox.ToArray();
        Require(dry.Length == 1 && dry[0].Length == 37 && rotors[0].CalculateGenerationRate() > 0,
            $"One changed rotor should need only its ID and conditions, got {dry.Sum(a=>a.Length)} bytes");
        client.Inbox.Clear();
        foreach (var t in rotors) AtmosphereHelper.Water[new WorldGrid(t.CenterPosition).Value] = 24;
        Time.unscaledTime += .25f;
        runtime.RefreshOutdoorAir();
        var flooded = client.Inbox.ToArray();
        Require(flooded.Length == 2 && flooded.Sum(b=>b.Length) == 95*13+2*24 &&
            flooded.Max(b=>b.Length) == 947, "Changed bank must split into bounded chunks");
        client.Inbox.Clear();
        AtmosphereHelper.Water.Clear();
        AtmosphereHelper.Water[first] = 24;
        Time.unscaledTime += .25f;
        runtime.RefreshOutdoorAir();
        var restored = client.Inbox.Single();
        Require(restored.Length == 24, "Returning to the reference readings needs just a header");
        client.Inbox.Clear();
        joining.state = ClientState.Ready;
        Time.unscaledTime += .125f;
        runtime.RefreshOutdoorAir();
        Require(joining.Inbox.Count == 3 && client.Inbox.Count == 3, "Late join waits on heartbeat");
        client.Inbox.Clear();
        OcclusionManager.Deregister(rotors[0]);
        Time.unscaledTime += .25f;
        runtime.RefreshOutdoorAir();
        var reduced = client.Inbox.ToArray();
        Require(reduced.Sum(b=>b.Length)==95*25+3*24,"Removal requires a new full bank");
        AtmosphereHelper.Water.Clear();
        client.Inbox.Clear();
        var pending = new WindTurbineGenerator { ReferenceId = 0, CenterPosition = new(-223,23,111) };
        OcclusionManager.Register(pending);
        Time.unscaledTime += .5f;
        runtime.RefreshOutdoorAir();
        Require(client.Inbox.Count == 0, "An unassigned rotor invalidated the server bank");
        pending.ReferenceId = 4100;
        Time.unscaledTime += .5f;
        runtime.RefreshOutdoorAir();
        Require(client.Inbox.Sum(b => b.Length) == 96*25+3*24, "An assigned rotor failed to join the next survey");
        client.Inbox.Clear();
        pending.CenterPosition = new(-241,23,111);
        Time.unscaledTime += .25f;
        runtime.RefreshOutdoorAir();
        Require(client.Inbox.Sum(b => b.Length) == 96*25+3*24, "Moving a rotor did not refresh its grid");
        OcclusionManager.Deregister(pending);
        foreach (var bytes in batch) Deliver(bytes);
        runtime.RefreshOutdoorAir();
        Require(!runtime.UsingServerWind, "Server accepted a client report");

        runtime.ResetSession();
        GameManager.RunSimulation = false;
        NetworkManager.NetworkRole = NetworkRole.Client;
        TideWind.UpdateWind();
        runtime.RefreshOutdoorAir();
        foreach(var bytes in batch) Deliver(bytes, 38);
        Deliver(batch[0][..^2]);
        Deliver(batch[2]);
        Deliver(batch[2]);
        Deliver(batch[1]);
        runtime.RefreshOutdoorAir();
        Require(!runtime.UsingServerWind, "Accepted an incomplete, truncated or spoofed snapshot");
        Deliver(batch[0]);
        field.FaceQueries = field.NeighborQueries = VoxelTerrain.DensityQueries = 0;
        for(int i=0;i<120;i++)
        {
            Time.unscaledTime += 1f/60;
            runtime.RefreshOutdoorAir();
            Require(runtime.UsingServerWind && runtime.Surveyed == 0, "Redundant local wind survey");
        }
        Require(field.FaceQueries == 0 && field.NeighborQueries == 0 && VoxelTerrain.DensityQueries == 0,
            "Local probes while synchronized");
        Require(expected.SequenceEqual(rotors.Select(t=>t.CalculateGenerationRate())), "Server power mismatch");
        Deliver(dry[0]);
        runtime.RefreshOutdoorAir();
        Require(rotors[0].CalculateGenerationRate() == 0, "Applied changes to the wrong bank");
        foreach(var bytes in repeat) Deliver(bytes);
        Deliver(dry[0]);
        foreach(var bytes in batch) Deliver(bytes);
        runtime.RefreshOutdoorAir();
        Require(rotors[0].CalculateGenerationRate() > 0, "Reordered updates resurrected a flood");
        TideWeatherFront.Current = fog;
        Require(runtime.UsingServerWind && rotors.All(t => t.CalculateGenerationRate() == 0),
            "Client must ignore a fully exposed bank during fog");
        TideWeatherFront.Current = default;
        Require(rotors.All(t => t.CalculateGenerationRate() > 0), "Fog recovery cannot wait for a new server snapshot");
        Deliver(flooded[1]);
        Deliver(flooded[1]);
        runtime.RefreshOutdoorAir();
        Require(rotors.All(t=>t.CalculateGenerationRate() > 0), "Partial changes affected generation");
        Deliver(flooded[0]);
        runtime.RefreshOutdoorAir();
        Require(rotors.All(t=>t.CalculateGenerationRate() == 0), "Lost an unchanged rotor during flooding");
        Deliver(restored);
        runtime.RefreshOutdoorAir();
        Require(expected.SequenceEqual(rotors.Select(t=>t.CalculateGenerationRate())), "Failed to restore original bank");
        foreach(var bytes in reduced) Deliver(bytes);
        runtime.RefreshOutdoorAir();
        Require(runtime.UsingServerWind && rotors[1].CalculateGenerationRate() > 0, "Roster replacement failed");
        Time.unscaledTime += 5;
        runtime.RefreshOutdoorAir();
        Require(!runtime.UsingServerWind && runtime.Surveyed == 12, "Timeout failed to restart the local survey");
        runtime.ResetSession();
        TideWind.UpdateWind();
        runtime.RefreshOutdoorAir();
        foreach(var bytes in repeat) Deliver(bytes);
        runtime.RefreshOutdoorAir();
        Require(expected.SequenceEqual(rotors.Select(t=>t.CalculateGenerationRate())), "Baseline for packet loss missing");
        foreach(var bytes in flooded) Deliver(bytes);
        runtime.RefreshOutdoorAir();
        Require(rotors.All(t=>t.CalculateGenerationRate() == 0), "A missed change packet broke a later change set");
        Deliver(restored);
        NetworkManager.Host = 42;
        Deliver(batch[0], 42);
        foreach (var bytes in reduced) Deliver(bytes);
        runtime.RefreshOutdoorAir();
        Require(!runtime.UsingServerWind, "Old host readings leaked into a new session");
        Deliver(batch[2], 42);
        Deliver(batch[1], 42);
        runtime.RefreshOutdoorAir();
        Require(runtime.UsingServerWind && expected.SequenceEqual(rotors.Select(t=>t.CalculateGenerationRate())),
            "A new host must be able to restart at sequence one without a menu reset");
        NetworkManager.Host = 37;
        runtime.ResetSession();
        runtime.RefreshOutdoorAir();
        foreach(var bytes in batch) Deliver(bytes);
        runtime.RefreshOutdoorAir();
        Require(runtime.UsingServerWind, "Fresh session failed to accept an earlier sequence");
        NetworkManager.NetworkRole = NetworkRole.None;
        NetworkBase.Clients.Clear();
        GameManager.RunSimulation = true;
        runtime.ResetSession();
        OcclusionManager.ClearAll();
        Console.WriteLine("PASS 96 server readings, 120 client frames with no local wind probes, packet loss, fallback and rejoin");
        Console.WriteLine("PASS 37-byte single change, 95 changed rotors in two messages, return to baseline and roster replacement");
    }
}
