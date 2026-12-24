using System.Reflection;
using System.Runtime.CompilerServices;
using Assets.Scripts.Objects.Motherboards;
using Assets.Scripts.Objects.Pipes;
using Networks;
using Objects.Rockets;
using Objects.Rockets.UI.Models;
using static MillersTide.TideRocketControls;

namespace MillersTide;

internal static class TidePlugin { internal const string ModId = "test", WorldId = "MillerTide"; }
internal static class WorldManager { internal static string CurrentWorldId = TidePlugin.WorldId; }

internal static class Program
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private static T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }

    private static RocketNetwork Network()
    {
        var net = Blank<RocketNetwork>();
        net.Rocket = Blank<Rocket>();
        typeof(RocketNetwork).GetField("<Engines>k__BackingField", Private).SetValue(net, new List<IRocketEngine>());
        typeof(RocketNetwork).GetField("<Internals>k__BackingField", Private).SetValue(net, new List<IRocketInternals>());
        return net;
    }

    private static void Main()
    {
        var a = Network();
        var b = Network();
        var avA = Blank<RocketAvionicsDevice>();
        var avB = Blank<RocketAvionicsDevice>();
        avA.RocketNetwork = a;
        avB.RocketNetwork = b;
        var linkA = Blank<RocketDataDownLink>();
        var linkB = Blank<RocketDataDownLink>();
        linkA.RocketNetwork = a;
        linkB.RocketNetwork = b;
        var first = new ConnectedRocketInfo(avA, linkA, avA);
        var second = new ConnectedRocketInfo(avB, linkB, avB);
        var engineA = Blank<RocketEngineBase>();
        var engineB = Blank<RocketEngineBase>();
        engineA.RocketNetwork = a;
        engineB.RocketNetwork = b;
        List<Device> cable = [engineA, linkB, avA, avB, engineB, linkA];
        var board = Blank<RocketMotherboard>();
        var stockSearch = typeof(RocketMotherboard).GetMethod("TryGetDevice", Private)
            .MakeGenericMethod(typeof(RocketAvionicsDevice));
        object[] search = [cable, null];
        Check((bool)stockSearch.Invoke(board, search) && ReferenceEquals(search[1], avA) &&
            ReferenceEquals(FindAvionics(linkB.RocketNetwork, cable), avB),
            "Reproduced native first-match ambiguity on link B and selected B instead");
        foreach (var order in new[] { cable, cable.AsEnumerable().Reverse().ToList() })
        {
            Check(ReferenceEquals(FindAvionics(a, order), avA) && ReferenceEquals(FindAvionics(b, order), avB),
                "Each downlink selects its own navigation device regardless of shared cable order");
        }
        Check(FindAvionics(b, [avA, linkB]) is null && FindAvionics(null, cable) is null,
            "Missing local avionics never select another ship");
        Check(LinkIndex([first, second], linkB, 0) == 1 && LinkIndex([second, first], linkB, 1) == 0,
            "Preserve the selected downlink through reordering");
        Check(LinkIndex([second], linkB, 1) == 0 && LinkIndex([first], linkB, 1) == 0 &&
            LinkIndex([], linkB, 1) == 0, "Recover from a stale index on disconnection");
        Check(ForeignControl(a, engineB) && ForeignControl(b, avA) && !ForeignControl(a, avA) &&
            !ForeignControl(b, engineB) && !ForeignControl(b, linkA), "Only foreign flight controls are filtered");
        typeof(RocketMotherboard).GetField("_connectedRockets", Private).SetValue(board, new[] { first, second });
        var model = new RocketUIModel
        {
            LogicControlModel = new LogicControlModel
            {
                Devices = cable.Select(d => new DeviceModel { Device = d }).ToList(),
                LogicValues = [new LogicValueModel()]
            }
        };
        var filter = typeof(TideRocketControls).GetMethod("FilterDevices", BindingFlags.NonPublic | BindingFlags.Static);
        object[] ui = [board, model];
        filter.Invoke(null, ui);
        Check(model.LogicControlModel.Devices.Select(d => d.Device).SequenceEqual([engineA, linkB, avA, linkA]) &&
            model.LogicControlModel.LogicValues.Count == 1 && cable.Count == 6,
            "A sees only its own flight controls and the original cable stays intact");
        first.SelectedLogicable = engineB;
        filter.Invoke(null, ui);
        Check(model.LogicControlModel.LogicValues.Count == 0, "A stale selection cannot retain another ship's logic controls");
        a.Engines.AddRange([engineA, engineB]);
        a.Internals.Add(engineA);
        b.Engines.Add(engineB);
        WorldManager.CurrentWorldId = "Mars";
        b.Internals.Add(engineB);
        CheckEngines(a);
        Check(a.Engines.Count == 2, "Other maps keep native engine handling");
        WorldManager.CurrentWorldId = TidePlugin.WorldId;
        b.Internals.Clear();
        CheckEngines(a);
        Check(a.Engines.Count == 2, "Do not infer ownership from a half-loaded network");
        b.Internals.Add(engineB);
        CheckEngines(a);
        Check(a.Engines.SequenceEqual([engineA]) && b.Engines.SequenceEqual([engineB]) &&
            b.Internals.Contains(engineB), "The flight controller cannot ignite a reattached engine on the other ship");
        Check(typeof(RocketMotherboard).GetMethod("TryGetAvionics", Private, [typeof(RocketDataDownLink),
                  typeof(RocketAvionicsDevice).MakeByRefType()]) != null &&
            typeof(RocketNetwork).GetMethod("RegenerateCollections", Private, Type.EmptyTypes) != null &&
            typeof(RocketUIModelBuilder).GetMethod("BuildRocketModel", BindingFlags.NonPublic | BindingFlags.Static,
                [typeof(RocketModel).MakeByRefType(), typeof(ConnectedRocketInfo)]) != null, "Native hook signatures match");
    }
}
