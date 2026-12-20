// Run after Build.ps1 with dotnet run --project verification/OverflowKitChecks
// An optional first argument selects an isolated build of MillersTide.dll.
using System.Reflection;
using System.Runtime.CompilerServices;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Pipes;
using Assets.Scripts.Util;

static T Blank<T>(string name) where T : Thing
{
    var result = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    result.PrefabName = name;
    return result;
}

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
    Console.WriteLine("PASS " + message);
}

string path = args.Length == 0
    ? Path.Combine(AppContext.BaseDirectory, "../../../../../Mod/MillersTide.dll") : args[0];
var buildable = Assembly.LoadFrom(Path.GetFullPath(path)).GetType("MillersTide.TideOverflowBuildable", true);
const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
var prepare = buildable.GetMethod("PreparePanel", flags).CreateDelegate<Action<MultiConstructor>>();
var build = buildable.GetMethod("PrepareBuild", flags).CreateDelegate<Func<MultiMergeConstructor, int, bool>>();
var drain = Blank<FloorDrain>("StructureMillerTidePipeOverflow");
drain.BuildStates = [new BuildState { Tool = new ToolUse { EntryQuantity = 1 } }];
buildable.GetField("emitter", flags).SetValue(null, drain);
var stock = Enumerable.Range(0, 11).Select(i => Blank<Piping>("Pipe" + i)).ToArray();

MultiMergeConstructor Stack(string name = "ItemKitPipeLiquid")
{
    var result = Blank<MultiMergeConstructor>(name);
    result.Constructables = [.. stock];
    result.LastSelectedIndex = 4;
    return result;
}

// Both stacks predate world choice. Only the client ever opens its panel.
var client = Stack();
var host = Stack();
typeof(WorldSetting).GetProperty(nameof(WorldSetting.Current)).SetValue(null, new WorldSetting { Id = "MillerTide" });
prepare(client);
prepare(client);
Check(client.LastSelectedIndex == 4 && client.Constructables.Count == 12 &&
    stock.Select((s, i) => ReferenceEquals(s, client.Constructables[i])).All(x => x) &&
    ReferenceEquals(client.Constructables[11], drain), "Preserves previous choice and every stock index on re-equip");
Check(build(host, 11) && build(host, 11) && host.Constructables.Count == 12 &&
    ReferenceEquals(host.Constructables[11], drain), "Server resolves the client's overflow index without a UI");
Check(!build(host, -1) && !build(host, 12), "Invalid option indices cannot consume a pipe");
Check(!client.CanBuild(11), "Empty stack cannot build an overflow");
typeof(Stackable).GetField("quantity", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
    .SetValue(client, 1);
Check(client.CanBuild(11), "Native kit accepts one remaining pipe");
var insulated = Stack("ItemKitInsulatedLiquidPipe");
prepare(insulated);
Check(insulated.Constructables.Count == 11 && insulated.LastSelectedIndex == 4, "Insulated kit stays unchanged");

client.LastSelectedIndex = 11;
WorldSetting.Current.Id = "Mars";
prepare(client);
Check(client.LastSelectedIndex == 0 && client.Constructables.Count == 11 &&
    !build(host, 11) && build(host, 10), "Removed choice resets safely and stale host requests are rejected");
WorldSetting.Current.Id = "MillerTide";
prepare(client);
var thirdParty = Blank<Piping>("AnotherMod");
client.Constructables.Add(thirdParty);
client.LastSelectedIndex = 12;
WorldSetting.Current.Id = "Europa";
prepare(client);
Check(client.Constructables.Count == 12 && ReferenceEquals(client.Constructables[client.LastSelectedIndex], thirdParty),
    "Choices added later by other mods survive world changes");

WorldSetting.Current.Id = "MillerTide";
buildable.GetMethod("ConfigurePlacement", flags).CreateDelegate<Action<FloorDrain>>()(drain);
Check(drain.PlacementType == PlacementSnap.Grid && drain.GridSize == SmallGrid.SmallGridSize &&
    drain.GridOffset == SmallGrid.SmallGridOffset && drain.BoundsGridRatio == .5f,
    "Overflow uses the liquid pipe grid and half-cell bounds");
Check(drain.RotationAxis == RotationAxis.All && drain.AllowedRotations == AllowedRotations.All &&
    drain.GetConnectionType() == SmartRotate.ConnectionType.Exhaustive &&
    drain.GetOpenEndsPermutation().SequenceEqual([0, 1, 2, 3, 4, 5]),
    "All axes and six distinct faces are configured for exhaustive smart rotation");
PlacementChecks.Run(buildable, Check);
