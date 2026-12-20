// dotnet run --project verification/LunarFlightChecks -c Release
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using MillersTide;
using Mono.Cecil;
using Objects.Rockets;
using UnityEngine;
using World = MillersTide.WorldManager;

static void Check(bool valid, string message)
{
    if (!valid) throw new InvalidOperationException(message);
}

using (var game = ModuleDefinition.ReadModule(typeof(Rocket).Assembly.Location))
{
    var movement = game.GetType("Assets.Scripts.MovementController");
    var area = movement.Methods.Single(m => m.Name == "HandleLowOrbitPlayableArea");
    Check(movement.Methods.Single(m => m.Name == "MovementHandler").Body.Instructions.Count(i =>
        i.Operand is MethodReference call && call.Name == area.Name) == 1, "Missing native movement check");
    Check(area.Body.Instructions.Count(i => i.Operand is MethodReference call &&
        call.DeclaringType.FullName == typeof(Rocket).FullName && call.Name == "get_LowOrbitPlayableBounds") == 1,
        "Unexpected native low orbit bounds lookup");
}

var transform = typeof(TideLunarFlight).GetMethod("AdjustFlightBounds", BindingFlags.Static | BindingFlags.NonPublic)
    .CreateDelegate<Func<IEnumerable<CodeInstruction>, IEnumerable<CodeInstruction>>>();
var get = new CodeInstruction(OpCodes.Call, typeof(Rocket).GetProperty(nameof(Rocket.LowOrbitPlayableBounds)).GetMethod);
var store = new CodeInstruction(OpCodes.Stloc_2);
var result = transform([get, store]).ToArray();
Check(result.Length == 3 && result[0] == get && result[2] == store && result[1].opcode == OpCodes.Call &&
    result[1].operand is MethodInfo adjust && adjust.Name == nameof(TideLunarFlight.PlayerBounds),
    "Movement must adjust only the returned bounds");
Console.WriteLine("PASS installed movement check and bounds transformation");

foreach (float top in new[] { 2500f, 3500f, 4000f })
{
    var input = new Bounds();
    input.SetMinMax(new Vector3(-2048, 1500, -2048), new Vector3(2048, top, 2048));
    World.CurrentWorldId = TidePlugin.WorldId;
    var flight = TideLunarFlight.PlayerBounds(input);
    Check(flight.min == input.min && flight.max == new Vector3(2048, Math.Max(top, 3800f), 2048),
        "Changed floor, sides or higher mod ceiling");
    Check(input.max.y == top && TideLunarFlight.PlayerBounds(flight) == flight, "Bounds change stacked");
    var eva = flight;
    eva.Expand(-4f);
    Check(eva.min.y == 1502f && eva.max.y >= 3798f && eva.min.x == -2046f && eva.max.z == 2046f,
        "Shuttle EVA clearance");
    World.CurrentWorldId = "Mars";
    Check(TideLunarFlight.PlayerBounds(input) == input, "Changed another world");
}
Console.WriteLine("PASS native and shuttle bounds, 3800 m ceiling, EVA clearance and other worlds");
LunarRockets.CheckRoutes();

namespace MillersTide
{
    internal static class TidePlugin { internal const string ModId = "test", WorldId = "MillerTide"; }
    // The installed Harmony reflection initializer requires Mono. Resolve the
    // same members on .NET and retain the game's actual instruction types.
    internal static class AccessTools
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
            BindingFlags.Static | BindingFlags.DeclaredOnly;
        internal static MethodInfo DeclaredMethod(Type type, string name, Type[] args = null) =>
            args == null ? type.GetMethod(name, Flags) : type.GetMethod(name, Flags, args);
        internal static PropertyInfo Property(Type type, string name) => type.GetProperty(name, Flags);
        internal static MethodInfo DeclaredPropertyGetter(Type type, string name) => Property(type, name).GetMethod;
    }
    internal static class WorldManager
    {
        internal static string CurrentWorldId;
        internal static bool Creative;
        internal static bool IsCreative() => Creative;
        internal static bool HasGravityAtHeight(float height) => height < 1500;
    }

    // Native LaunchMount's static initializer requires the Unity Animator.
    // Keep the installed map, connections, owner contract and pathfinder.
    internal sealed class LaunchMount : ISpaceMapNodeOwner
    {
        public static implicit operator bool(LaunchMount mount) => mount != null;
        public SpaceMapNode SpaceMapNode { get; set; }
        public bool IsOrbital { get; init; }
        public Vector3 Position;
        public Vector3 RocketTransformPosition => Position + Vector3.up * 2;
        public bool BeingDestroyed { get; set; }
        public bool IsBeingDestroyed => BeingDestroyed;
        public bool IsBroken;
        public List<int> BuildStates = [0, 1, 2];
        public int CurrentBuildStateIndex = 2;
        public bool IsStructureCompleted = true;
        public string DisplayName { get; set; }
        public ushort NetworkUpdateFlags { get; set; }
        public long ReferenceId { get; set; }
        public void PrintDebugInfo(bool verbose) { }
        public void OnAssignedReference() { }
    }

    internal static class TideFirstLanding
    {
        internal static LaunchMount Starter;
        internal static bool IsUnfinishedStarter(LaunchMount mount) => mount == Starter;
    }
}
