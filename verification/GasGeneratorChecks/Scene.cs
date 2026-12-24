using System.Reflection;
namespace MillersTide;

// Only world selection and simulation authority need a test host.
internal static class TidePlugin { internal const string ModId = "test", WorldId = "MillerTide"; }
internal static class GameManager
{
    internal static uint GameTickCount = 0;
    internal static bool RunSimulation = true;
    internal static float GameTickSpeedSeconds = 0.5f;
}
internal static class WorldManager { internal static string CurrentWorldId = TidePlugin.WorldId; }
internal sealed record WorldSetting(StartCondition StartConditionData)
{
    internal static WorldSetting Current = new(new StartCondition("MillerTideStandard"));
}
internal sealed record StartCondition(string Id);

// BepInEx's Mono AccessTools initializer cannot run on CoreCLR. Use reflection
// only for lookup, retaining the real Harmony instructions and IL extensions.
internal static class AccessTools
{
    private const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.Static |
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    internal static FieldInfo DeclaredField(Type type, string name) => type.GetField(name, Declared);
    internal static MethodInfo DeclaredMethod(Type type, string name, Type[] args = null) =>
        args == null ? type.GetMethod(name, Declared) : type.GetMethod(name, Declared, null, args, null);
    internal static MethodInfo DeclaredPropertyGetter(Type type, string name) =>
        type.GetProperty(name, Declared)?.GetGetMethod(true);
}
