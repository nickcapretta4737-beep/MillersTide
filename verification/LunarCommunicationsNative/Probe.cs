// Run only in a disposable, offline client copy with no world or Steam session.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Assets.Scripts.Networking;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Motherboards;
using Assets.Scripts.Objects.Pipes;
using BepInEx;
using HarmonyLib;
using UnityEngine;

[BepInPlugin("local.millerstide.communicationcheck", "Lunar link check", "1.0.0")]
internal sealed class LunarLinkCheck : BaseUnityPlugin
{
    private long reference = 1000;
    private string log;

    private void Awake()
    {
        if (!Application.isBatchMode || Array.IndexOf(Environment.GetCommandLineArgs(), "-tide-comms-check") < 0) return;
        string root = Path.GetDirectoryName(Application.dataPath);
        if (!File.Exists(Path.Combine(root, "isolated-comms-test.txt"))) return;
        log = Path.Combine(root, "result.txt");
        File.WriteAllText(log, "Checking lunar communications\n");
        var current = AccessTools.Field(typeof(WorldSetting), "<Current>k__BackingField");
        object previous = current.GetValue(null);
        try
        {
            var mod = Assembly.LoadFrom(Path.Combine(root, "MillersTide.dll"));
            var type = mod.GetType("MillersTide.TideLunarCommunications", true);
            using var comms = (IDisposable)Activator.CreateInstance(type, true);
            current.SetValue(null, new WorldSetting { Id = "MillerTide" });
            Vector3 ground = new(420f, 14f, 106f);
            foreach (int y in new[] { 2360, 3384 })
            {
                var moon = new Vector3(-768f, y, -768f);
                CheckLink(ground, moon);
                CheckLink(moon, ground);
            }
            current.SetValue(null, new WorldSetting { Id = "Mars" });
            var other = Make<RocketDataDownLink>(ground);
            other.AddReceiver(Make<RocketDataUpLink>(ground));
            Check(Ids(other).Count == 0, "Non-Miller pairing was changed");
            File.AppendAllText(log, "PASS non-Miller control and complete\n");
        }
        catch (Exception error) { File.AppendAllText(log, "FAIL " + error + "\n"); }
        finally { current.SetValue(null, previous); Application.Quit(); }
    }

    private static void Check(bool passed, string what)
    {
        if (!passed) throw new InvalidOperationException(what);
    }

    private static List<long> Ids(RocketDataDownLink link) =>
        (List<long>)AccessTools.Field(typeof(RocketDataDownLink), "_connectedDeviceIds").GetValue(link);

    private static void CheckJoin(RocketDataDownLink link, params long[] expected)
    {
        var packet = new RocketBinaryWriter(1024);
        var suffix = new RocketBinaryWriter(128);
        try
        {
            link.SerializeOnJoin(packet);
            suffix.WriteUInt16((ushort)expected.Length);
            foreach (long id in expected) Assets.Scripts.Network.WritePackedId(suffix, id);
            Check(packet.AsSpan().EndsWith(suffix.AsSpan()), "Join packet contains stale receiver IDs");
        }
        finally
        {
            packet.Dispose();
            suffix.Dispose();
        }
    }

    private static void Power(Thing thing, int state)
    {
        AccessTools.Field(typeof(Thing), "_powered").SetValue(thing, state);
        AccessTools.Field(typeof(Thing), "_framePoweredUpdated").SetValue(thing, Time.frameCount);
    }

    // These inactive components do not have animators or circuit ticks. Seed the
    // same one-frame cache a powered device would have on the simulation thread.
    private T Make<T>(Vector3 at, int mode = 0) where T : Structure
    {
        var go = new GameObject("Lunar link fixture");
        go.SetActive(false);
        go.transform.position = at;
        T thing = go.AddComponent<T>();
        thing.ThingTransform = go.transform;
        thing.ReferenceId = ++reference;
        thing.Position = at;
        thing.BuildStates = new List<BuildState> { null };
        AccessTools.Field(typeof(Structure), "_currentBuildState").SetValue(thing, 0);
        AccessTools.Field(typeof(Thing), "_onOff").SetValue(thing, true);
        AccessTools.Field(typeof(Thing), "_mode").SetValue(thing, mode);
        AccessTools.Field(typeof(Thing), "_frameModeUpdated").SetValue(thing, Time.frameCount);
        AccessTools.Field(typeof(Thing), "_frameOnOffUpdated").SetValue(thing, Time.frameCount);
        Power(thing, 1);
        return thing;
    }

    private void CheckLink(Vector3 origin, Vector3 remote)
    {
        var sender = Make<LogicTransmitter>(remote, 1);
        var receiver = Make<LogicTransmitter>(origin);
        receiver.CurrentDevice = sender;
        sender.SetLogicValue(LogicType.Setting, 42);
        Check(receiver.GetLogicValue(LogicType.Setting) == 42, "Unreadable remote logic signal");
        receiver.SetLogicValue(LogicType.Setting, 53);
        Check(sender.Setting == 53, "Missing return command");
        Power(receiver, 0);
        Check(receiver.GetLogicValue(LogicType.Setting) == 0, "Unpowered radio still readable");

        var down = Make<RocketDataDownLink>(remote);
        down.DamageState = new IndestructableDamageState(down, 100f);
        down.Interactables = new List<Interactable>();
        var cable = Make<Cable>(remote);
        AccessTools.Field(typeof(Cable), "_cableNetwork").SetValue(cable, new CableNetwork());
        AccessTools.Field(typeof(Device), "<DataCable>k__BackingField").SetValue(down, cable);
        var up = Make<RocketDataUpLink>(origin);
        var second = Make<RocketDataUpLink>(remote);
        List<long> ids = Ids(down);
        ids.Add(911); // pending resolution from a previously saved pairing
        up.ConnectedDataNetTransmitter = down;
        down.AddReceiver(up);
        Check(up.DataConnectionActive() && down.DataConnectionActive(), "Rocket link inactive");
        Check(ids.SequenceEqual(new[] { 911L, up.ReferenceId }), "Late join duplicate or missing IDs");
        CheckJoin(down, 911L, up.ReferenceId);
        down.OnLaunch(false);
        down.Position = origin;
        down.OnLanded(false);
        Check(up.DataConnectionActive() && down.DataConnectionActive(), "Link lost after movement");
        Power(up, 0);
        Check(!up.DataConnectionActive() && !down.DataConnectionActive(), "Unpowered uplink");
        second.ConnectedDataNetTransmitter = down;
        Check(down.DataConnectionActive(), "Second uplink inactive");
        up.ConnectedDataNetTransmitter = null;
        Check(ids.SequenceEqual(new[] { 911L, second.ReferenceId }), "Wrong receiver disconnected");
        CheckJoin(down, 911L, second.ReferenceId);
        second.ConnectedDataNetTransmitter = null;
        Check(!down.DataConnectionActive() && ids.SequenceEqual(new[] { 911L }), "Disconnected link still active");
        CheckJoin(down, 911L);
        File.AppendAllText(log, $"PASS Y{origin.y} to Y{remote.y} logic read/write, remote rocket links, join packets, simulated landing and power loss\n");
    }
}
