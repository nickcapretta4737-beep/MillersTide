// dotnet run --project verification/RocketCameraChecks -c Release
using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts;
using HarmonyLib;
using Mono.Cecil;
using Objects.Rockets;
using UnityEngine;

namespace MillersTide;

internal static class TidePlugin
{
    internal const string ModId = "test";
    internal static bool IsWorldSession() => true;
}

// The game's Harmony detour backend requires Mono. Exercise the original IL
// and the real transpiler offline with reflection-only symbol resolution.
internal static class AccessTools
{
    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
        BindingFlags.Static | BindingFlags.DeclaredOnly;
    internal static MethodInfo DeclaredMethod(Type t, string n) => t.GetMethod(n, Flags);
    internal static MethodInfo DeclaredPropertyGetter(Type t, string n) => t.GetProperty(n, Flags).GetMethod;
    internal static MethodInfo PropertyGetter(Type t, string n) => t.GetProperty(n).GetMethod;
    internal static FieldInfo DeclaredField(Type t, string n) => t.GetField(n, Flags);
}

internal static class TideDestinationView
{
    internal static string ActiveId => null;
    internal static bool Travelling => false;
    internal static (float Trail, bool Active) Vertical => default;
    internal static void Aim(out float yaw, out float pitch) => yaw = pitch = 0f;
}

internal static class Program
{
    private static void Check(bool condition, string error)
    {
        if (!condition) throw new InvalidOperationException(error);
    }

    private static void Main()
    {
        using var game = ModuleDefinition.ReadModule(typeof(CameraController).Assembly.Location);
        var method = game.GetType(typeof(CameraController).FullName).Methods.Single(m => m.Name == "CacheCameraPosition");
        var opcodes = typeof(OpCodes).GetFields().Select(f => (OpCode)f.GetValue(null)).ToDictionary(c => c.Value);
        object Resolve(object operand) => operand switch
        {
            MethodReference { DeclaringType.Name: "CameraController", Name: "SetThirdPersonCamera" or "get_FixedInSlot" } m =>
                AccessTools.DeclaredMethod(typeof(CameraController), m.Name),
            MethodReference { DeclaringType.Name: "Input", Name: "get_mouseScrollDelta" } => typeof(Input).GetProperty("mouseScrollDelta").GetMethod,
            MethodReference { DeclaringType.Name: "Transform", Name: "get_position" } => typeof(Transform).GetProperty("position").GetMethod,
            MethodReference { DeclaringType.Name: "ThirdPersonOrbitCam", Name: "UpdateCamera" } =>
                AccessTools.DeclaredMethod(typeof(ThirdPersonOrbitCam), "UpdateCamera"),
            FieldReference { DeclaringType.Name: "CameraController" } f => AccessTools.DeclaredField(typeof(CameraController), f.Name),
            _ => operand
        };
        var original = method.Body.Instructions.Select(i => new CodeInstruction(opcodes[i.OpCode.Value], Resolve(i.Operand))).ToList();
        var il = new DynamicMethod("Check", typeof(void), Type.EmptyTypes).GetILGenerator();
        var input = il.DefineLabel();
        original.Single(i => i.operand is MethodInfo { Name: "get_FixedInSlot" }).labels.Add(input);
        var route = typeof(TideRocketCamera).GetMethod("RouteCamera", BindingFlags.NonPublic | BindingFlags.Static)
            .CreateDelegate<Func<IEnumerable<CodeInstruction>, ILGenerator, IEnumerable<CodeInstruction>>>();
        var body = route(original, il).ToList();
        int toggle = body.FindIndex(i => i.Calls(AccessTools.DeclaredMethod(typeof(CameraController), "SetThirdPersonCamera")));
        int hooked = body.FindIndex(i => i.Calls(AccessTools.DeclaredMethod(typeof(TideRocketCamera), "TryOrbit")));
        int resume = body.FindIndex(i => i.labels.Contains((Label)body[hooked + 1].operand));
        int camera = body.FindIndex(i => i.Calls(AccessTools.DeclaredMethod(typeof(ThirdPersonOrbitCam), "UpdateCamera")));
        int wheel = body.FindIndex(i => i.Calls(AccessTools.DeclaredMethod(typeof(TideRocketCamera), "OwnsWheel")));
        Check(wheel > 0 && wheel < toggle && body[wheel + 2].Calls(typeof(Input).GetProperty("mouseScrollDelta").GetMethod) &&
            body[hooked - 1].labels.Contains((Label)body[wheel + 1].operand), "Wheel guard misses orbit route");
        Check(body.Count == original.Count + 6 && toggle >= 0 && toggle < hooked && hooked < camera && camera < resume,
            "Exterior view must preserve native third-person input and skip cabin obstacle correction");
        Check(body[hooked - 1].labels.Contains(input) && body[hooked + 1].opcode == OpCodes.Brtrue && body[hooked + 2].Calls(
            AccessTools.DeclaredPropertyGetter(typeof(CameraController), "FixedInSlot")), "Default camera path lost");
        Check(body[resume + 5].StoresField(AccessTools.DeclaredField(typeof(CameraController), "EffectiveCameraPosition")) &&
            body.Skip(resume + 6).Any(i => i.operand is MethodReference { Name: "OnCameraUpdate" }), "Skipped camera caches or callback");
        Console.WriteLine("PASS installed camera input, orbit, seat fallback and cache path");

        var zoom = new RocketZoom();
        zoom.Begin(1);
        Check(!zoom.Scroll(1,-1,true) && zoom.Target == 10, "Activation notch counted twice");
        for (int n = 1; n <= 12; n++)
        {
            Check(!zoom.Scroll(1+n,-1,n%2==0) && zoom.Target == Math.Min(30,10+2*n), "Scroll-out");
            Check(!zoom.Scroll(1+n,1,true) && zoom.Target == Math.Min(30,10+2*n), "Double input");
            float d = zoom.Advance(1+n,0.02f);
            Check(d >= 10 && d <= zoom.Target && zoom.Advance(1+n,0.02f) == d, "Inconsistent smooth zoom");
        }
        Check(zoom.Advance(14,1f)==30 && !zoom.Scroll(15,12,true) && zoom.Target==10, "Zoom limits");
        Check(!zoom.Scroll(16,1,false) && zoom.Scroll(17,1,true), "Exit at 10 with modifier");
        zoom.Begin(18);
        Check(zoom.Target==10 && zoom.Advance(18,.5f)==10, "Seat change");
        Console.WriteLine("PASS wheel steps, input deduplication, smoothing, first person and re-entry");

        foreach (float distance in new[] {10f, 20f, 30f})
        foreach (float radius in new[] {3f, 8f})
        foreach (var center in new[] { Vector3.zero, new Vector3(1024f, 3600f, -850f) })
        for (int yaw = 0; yaw < 360; yaw += 15)
        for (int pitch = -60; pitch <= 60; pitch += 10)
        {
            float limit = TideRocketCamera.PitchLimit(radius, distance);
            var a = System.Numerics.Quaternion.CreateFromYawPitchRoll(yaw * Mathf.Deg2Rad, Math.Clamp(pitch,-limit,limit) * Mathf.Deg2Rad, 0f);
            var rotation = new Quaternion(a.X, a.Y, a.Z, a.W);
            var sight = center - TideRocketCamera.OrbitPosition(center, rotation, distance);
            Check(MathF.Abs(sight.magnitude - distance) < 0.001f &&
                Vector3.Dot(sight.normalized, rotation * Vector3.forward) > 0.99999f, "Orbit drift");
            Check(sight.x * sight.x + sight.z * sight.z >= radius * radius - .01f, "Camera too close to rocket axis");
        }
        Console.WriteLine("PASS 3,744 narrow and wide hull exterior views around moving crew modules");
    }
}
