using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using HarmonyLib;
using MillersTide;
using Mono.Cecil;
using Objects.Structures;

static void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
}

void Inspect(MethodInfo method)
{
    using var mod = ModuleDefinition.ReadModule(method.Module.FullyQualifiedName);
    var instructions = mod.GetType(method.DeclaringType.FullName).Methods.Single(m => m.Name == method.Name).Body.Instructions;
    var opcodes = typeof(OpCodes).GetFields().Select(f => (OpCode)f.GetValue(null)).ToDictionary(op => op.Value);
    var locals = method.GetMethodBody().LocalVariables;
    var original = instructions.Select(i => new CodeInstruction(opcodes[i.OpCode.Value], i.Operand switch
    {
        MethodReference m when m.Name is "SampleGlobalAtmosphere" or "Damage" or ".ctor" => method.Module.ResolveMethod(m.MetadataToken.ToInt32()),
        Mono.Cecil.Cil.VariableDefinition v => locals[v.Index],
        _ => i.Operand
    })).ToList();
    var modified = TideWavePressureGuard.Redirect(original, method).ToList();
    int index = modified.FindIndex(i => i.operand is MethodInfo m && m.Name == "Apply");
    int count = method.IsStatic ? 3 : 2;
    Check(index > count && modified.Count == original.Count + count && modified[index - count].opcode == OpCodes.Ldarg_0 &&
        !modified.Any(i => i.operand is MethodInfo m && m.Name == "Damage"), "redirect " + method.Name);
    Console.WriteLine($"PASS {method.DeclaringType.FullName}.{method.Name} pressure IL");
}

Inspect(typeof(Atmosphere).GetMethod(nameof(Atmosphere.ReactWithStructures)));
var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Stationeers", "mods", "AdvancedAirtightFrames", "AdvancedAirtightFrames.dll");
if (File.Exists(path))
    Inspect(Assembly.LoadFrom(path).GetType("AdvancedAirtightFrames.PressureWholeCell").GetMethod("Evaluate", BindingFlags.NonPublic | BindingFlags.Static));
else Console.WriteLine("Optional AAF assembly absent. Skipping its IL check.");

var air = (Atmosphere)RuntimeHelpers.GetUninitializedObject(typeof(Atmosphere));
var far = new WorldGrid(20,0,0);
var steel = (Frame)RuntimeHelpers.GetUninitializedObject(typeof(Frame));
var state = (Recorder)RuntimeHelpers.GetUninitializedObject(typeof(Recorder));
state.Parent = steel;
void Hit(bool immune, ChangeDamageType change = ChangeDamageType.Increment, DamageUpdateType kind = DamageUpdateType.Brute)
{
    state.Calls = 0;
    TideWavePressureGuard.Apply(state,change,1,kind,air,far);
    Check(state.Calls == (immune ? 0 : 1), steel.PrefabName + " pressure");
}
foreach (var name in new[] { "StructureFrame", "StructureAAFSteel26", "StructureAAFLit01", "StructureAAFUnlit51", "StructureAAFSteel54" })
{
    steel.PrefabName = name;
    TideRoomWater.Wet = air.WorldGrid;
    Hit(true);
    TideRoomWater.Wet = far;
    Hit(true);
    Hit(false,ChangeDamageType.Decrement);
    Hit(false,ChangeDamageType.Set);
    Hit(false,kind: DamageUpdateType.Burn);
    TideSchedule.OceanFrame = null;
    Hit(false);
    TideSchedule.OceanFrame = new();
    TideRoomWater.Wet = new WorldGrid(0,20,0);
    Hit(false);
    TideRoomWater.Wet = far;
    MillersTide.WorldManager.CurrentWorldId = "Mars";
    Hit(false);
    MillersTide.WorldManager.CurrentWorldId = TidePlugin.WorldId;
}
steel.PrefabName = "StructureAAFIron26";
Hit(false);
Console.WriteLine("PASS pressure pair, unrelated water, iron, repairs, burn, dry, off-map and post-wave checks");

sealed class Recorder : IndestructableDamageState
{
    private Recorder() : base(null) { }
    public int Calls;
    public override void Damage(ChangeDamageType c,float v,DamageUpdateType t) => Calls++;
}

namespace MillersTide
{
    static class TidePlugin { internal const string ModId="test", WorldId="MillerTide"; }
    static class WorldManager { internal static string CurrentWorldId = TidePlugin.WorldId; }
    static class TideSchedule
    {
        internal sealed class Wave { internal bool Active = true; }
        internal static Wave OceanFrame = new();
    }
    static class TideRoomWater
    {
        internal static WorldGrid Wet;
        internal static bool WaveWaterAt(GridController world, WorldGrid grid) => grid.Equals(Wet);
    }
    sealed partial class WaveImpact
    {
        static bool CanAffectStructure(Structure s) => throw new NotImplementedException();
    }
}
