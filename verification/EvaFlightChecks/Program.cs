// dotnet run --project verification/EvaFlightChecks
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Mono.Cecil;
using UnityEngine;
using static MillersTide.TideEvaFlight;

namespace MillersTide;

internal static class Program
{
    private static void Check(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
    private static bool Near(Vector3 a, Vector3 b) => (a - b).sqrMagnitude < 1e-8f;
    private static T Hook<T>(string name) where T : Delegate =>
        typeof(TideEvaFlight).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic).CreateDelegate<T>();
    private delegate void Descend(ref float value);

    private static void Installed()
    {
        using var game = ModuleDefinition.ReadModule(typeof(Assets.Scripts.CameraController).Assembly.Location);
        MethodDefinition Method(string type, string name, int args = 0) =>
            game.GetType(type).Methods.Single(m => m.Name == name && m.Parameters.Count == args);
        static int Count(MethodDefinition method, string name) =>
            method.Body.Instructions.Count(i => i.Operand is MemberReference m && m.Name == name);
        var orbit = Method("ThirdPersonOrbitCam", "UpdateCamera");
        var view = Method("Assets.Scripts.CameraController", "CacheCameraPosition");
        var motor = Method("Assets.Scripts.MovementController", "HandleJetpack", 2);
        Check(Count(Method("KeyMap", "PollInputs"), "PollForInput") == 1 &&
            Count(Method("InputSystem.KeyWrap", "InvokeEvent", 1), "KeyUp") > 0 &&
            Count(Method("KeyManager", "GetDescend"), "Descend") == 1, "Changed key handling");
        Check(Count(view, "SetMouseLook") == 2 && Count(view, "UpdateCamera") == 1 &&
            Count(Method("Assets.Scripts.CameraController", "SetMouseLook"), "GetAxis") == 2 &&
            Count(orbit, "Euler") == 1 && Count(orbit, "LookAt") == 1 && Count(orbit, "CheckObstacles") == 1 &&
            Count(orbit, "isControlHeld") > 0, "Changed camera hooks");
        Check(Count(motor, "get_CharacterRotationY") == 4 && Count(motor, "get_forward") == 1 &&
            Count(motor, "get_right") == 1 && Count(motor, "get_up") == 2, "Thrust no longer uses suit axes");
        var rewrite = Hook<Func<IEnumerable<CodeInstruction>, IEnumerable<CodeInstruction>>>("OrbitAxes");
        var euler = AccessTools.Method(typeof(Quaternion), "Euler", [typeof(float), typeof(float), typeof(float)]);
        var look = AccessTools.Method(typeof(Transform), "LookAt", [typeof(Vector3)]);
        var calls = rewrite([new CodeInstruction(OpCodes.Call, euler), new CodeInstruction(OpCodes.Callvirt, look)]).ToArray();
        Check(calls.All(i => i.opcode == OpCodes.Call) && ((MethodInfo)calls[0].operand).Name == "OrbitRotation" &&
            ((MethodInfo)calls[1].operand).Name == "LookAt", "Third-person hook failed");
        Console.WriteLine("PASS installed input, first- and third-person hooks, orbit rewrite and native thrust references");
    }

    private static void Main()
    {
        Installed();
        var identity = Quaternion.Euler(0, 0, 0);
        Check(Near(Steer(identity, 90, 0, 0, 0) * Vector3.forward, Vector3.right), "Yaw right");
        Check(Near(Steer(identity, 0, 90, 0, 0) * Vector3.forward, Vector3.up), "Pitch up");
        Check(Near(Steer(identity, 0, 180, 0, 0) * Vector3.forward, Vector3.back), "Pitch through a pole");
        foreach (int sign in new[] { 1, -1 })
        {
            var turn = identity;
            for (int i = 0; i < 10; ++i) turn = Steer(turn, 0, 0, sign, 0.25f);
            Check(Near(turn * Vector3.up, Vector3.left * sign) && Near(turn * Vector3.right, Vector3.up * sign) &&
                Near(turn * Vector3.forward, Vector3.forward), "Roll direction or 0.1 s cap");
            Check(Near(Steer(turn, 90, 0, 0, 0) * Vector3.forward, Vector3.up * sign), "Suit-relative yaw");
        }
        var pilot = Human.LocalHuman;
        var cam = CameraController.Instance;
        var active = Hook<Func<Human>>("ActivePilot");
        var available = Hook<Func<bool>>("CanFly");
        Check(active() == pilot && available(), "EVA unexpectedly disabled");
        void Guard(Action<bool> block)
        {
            block(true);
            Check(!active() || !available(), "Flight captured a protected input");
            block(false);
            Check(active() && available(), "Failed to restore EVA");
        }
        Guard(b => WorldManager.CurrentWorldId = b ? "Other" : TidePlugin.WorldId);
        Guard(b => cam.TrackedEntity = b ? new Human() : pilot);
        Guard(b => pilot.Position.y = b ? 22 : 2000);
        Guard(b => pilot.Position.x = b ? 350 : 0);
        Guard(b => pilot.Cell = b ? new() : null);
        Guard(b => pilot.Room = b ? new() : null);
        Guard(b => pilot.ParentSlot = b ? new() : null);
        Guard(b => pilot.TargetLadder = b ? new() : null);
        Guard(b => pilot.HasAuthority = !b);
        Guard(b => pilot.MovementController.ControlMode = b ? MovementController.Mode.Animation : MovementController.Mode.Jetpack);
        Guard(b => pilot.MovementController.SideGrabLock = b);
        Guard(b => pilot.IsBeingDestroyed = b);
        Guard(b => pilot.IsRagdoll = b);
        Guard(b => pilot.Unconscious = b);
        Guard(b => pilot.Dead = b);
        Guard(b => CameraController.IsHoldedCamera = b);
        Guard(b => CameraController.CinematicMode = b);
        Guard(b => InventoryManager.CurrentMode = b ? InventoryManager.Mode.Placement : InventoryManager.Mode.Normal);
        Guard(b => WorldManager.IsGamePaused = b);
        Guard(b => Application.isFocused = !b);
        Guard(b => Cursor.visible = b);
        Guard(b => ConsoleWindow.IsOpen = b);
        Guard(b => InputWindowBase.IsInputWindow = b);
        Guard(b => Stationpedia.IsOpenAndLocked = b);
        Guard(b => CharacterCustomisation.CharacterCustomisationManager.IsSceneLoaded = b);
        Check(RollLeft == KeyCode.Q && RollRight == KeyCode.E && DescendKey == KeyCode.C, "Default EVA bindings");
        Console.WriteLine("PASS local pitch, yaw, Q/E roll, frame cap, authority, gravity, inventory and UI guards");

        var poll = Hook<Action>("Poll");
        var allow = Hook<Func<KeyWrap, bool>>("AllowAction");
        var descend = Hook<Descend>("Descend");
        var begin = Hook<Action<CameraController>>("BeginView");
        var look = Hook<Action<CameraController>>("BeginLook");
        var end = Hook<Action<CameraController>>("EndLook");
        var finish = Hook<Action<CameraController>>("FinishView");
        Input.Down.Add(KeyCode.E);
        Input.Held.UnionWith([KeyCode.E, KeyCode.LeftAlt]);
        poll();
        Check(allow(KeyMap._SwapHands), "Alt+E should pass through");
        Input.Held.Remove(KeyCode.LeftAlt);
        Input.Down.Clear();
        poll();
        Check(allow(KeyMap._SwapHands), "A previously held E was stolen");
        Input.Down.Add(KeyCode.E);
        poll();
        Check(!allow(KeyMap._SwapHands) && allow(KeyMap._Drop), "E swapped hands during roll");
        Input.Down.Clear();
        Input.Held.Clear();
        Input.Held.UnionWith([KeyCode.Q, KeyCode.C]);
        Input.Down.UnionWith(Input.Held);
        poll();
        Input.Down.Clear();
        Check(!allow(KeyMap._Drop) && allow(KeyMap._SwapHands) && allow(new KeyWrap(KeyCode.Q)), "Blocked wrong binding");
        float value = 0;
        Input.Held.Add(KeyCode.Mouse0);
        descend(ref value);
        Check(value == 0, "Tool conflict");
        Input.Held.Remove(KeyCode.Mouse0);
        descend(ref value);
        Check(value == 1, "C descent");
        for (int tick = 0; tick < 10; ++tick)
        {
            Time.frameCount++;
            poll();
            begin(cam);
            look(cam);
            end(cam);
            look(cam);
            end(cam);
            finish(cam);
        }
        Check(Near(cam.MainCameraTransform.rotation * Vector3.up, Vector3.left) &&
            Near(pilot.CharacterRotationY.rotation * Vector3.right, Vector3.up), "Camera or thrust lost roll");
        CameraController.IsThirdPerson = true;
        Hook<Action<ThirdPersonOrbitCam, bool>>("BeginOrbit")(cam.ThirdController, false);
        Hook<Action<Transform, Vector3>>("LookAt")(cam.MainCameraTransform, Vector3.forward);
        Hook<Action<ThirdPersonOrbitCam>>("EndOrbit")(cam.ThirdController);
        Check(Near(cam.MainCameraTransform.cameraUp, Vector3.left), "Third-person camera lost roll");
        pilot.Position.x = 350;
        Input.Up.UnionWith(Input.Held);
        Input.Held.Clear();
        poll();
        begin(cam);
        Check(!allow(KeyMap._Drop) && Near(pilot.CharacterRotationY.rotation * Vector3.up, Vector3.up),
            "Returning to gravity retained roll or dropped held tool");
        Input.Up.Clear();
        poll();
        Check(allow(KeyMap._Drop), "Drop stayed suppressed");
        cam.ThirdController.enabled = true;
        TideEvaFlight.FaceDestination(cam, 42f, 17f);
        Check(cam.RotationX == -17f && cam.RotationY == 42f &&
            cam.ThirdController.Horizontal == 42f && cam.ThirdController.Vertical == 17f,
            "Rocket exit must face the destination in first and third person");
        CameraController.CinematicMode = true;
        TideEvaFlight.FaceDestination(cam, 10f, 2f);
        Check(cam.RotationY == 42f, "Rocket exit stole cinematic camera");
        CameraController.CinematicMode = false;
        Console.WriteLine("PASS C descent, tool conflict, one rotation per frame, suit camera, orbit up and key-up across landing");

        pilot.Position.x = 0;
        CameraController.IsThirdPerson = false;
        cam.RotationX = cam.RotationY = 0;
        RollLeft = KeyCode.J;
        RollRight = KeyCode.L;
        DescendKey = KeyCode.I;
        Input.Down.UnionWith([KeyCode.Q, KeyCode.E, KeyCode.C]);
        Input.Held.UnionWith(Input.Down);
        poll();
        value = 0;
        descend(ref value);
        Check(allow(KeyMap._Drop) && allow(KeyMap._SwapHands) && value == 0, "Former shortcuts still captured");
        Input.Held.Clear();
        Input.Down.Clear();
        Input.Down.UnionWith([KeyCode.I, KeyCode.L]);
        Input.Held.UnionWith(Input.Down);
        for (int tick = 0; tick < 10; tick++)
        {
            Time.frameCount++;
            poll();
            Input.Down.Clear();
            begin(cam);
            look(cam);
            end(cam);
            finish(cam);
        }
        descend(ref value);
        Check(Near(cam.MainCameraTransform.rotation * Vector3.up, Vector3.right) && value == 1, "Custom roll and descent");
        Input.Held.Clear();
        poll();
        DescendKey = KeyCode.Q;
        Input.Down.Add(KeyCode.Q);
        Input.Held.UnionWith([KeyCode.Q, KeyCode.RightAlt]);
        poll();
        Check(allow(KeyMap._Drop), "Custom descent ignored Alt");
        Input.Down.Clear();
        Input.Held.Remove(KeyCode.RightAlt);
        poll();
        Check(allow(KeyMap._Drop), "Releasing Alt captured an existing hold");
        Input.Down.Add(KeyCode.Q);
        poll();
        Check(!allow(KeyMap._Drop), "Custom descent dropped the held tool");
        DescendKey = KeyCode.I;
        Input.Down.Clear();
        Input.Held.Add(KeyCode.I);
        poll();
        value = 0;
        descend(ref value);
        Check(!allow(KeyMap._Drop) && value == 0, "Rebinding transferred a held key or dropped the tool");
        Input.Held.Clear();
        Input.Up.Add(KeyCode.Q);
        poll();
        Check(!allow(KeyMap._Drop), "Rebinding leaked key-up");
        Input.Up.Clear();
        poll();
        Check(allow(KeyMap._Drop), "Rebinding left hand action suppressed");
        Console.WriteLine("PASS remapped roll, descent, Alt bypass, hand controls and rebinding mid-hold");

        TideRocketEva.EvaKey = KeyCode.Q;
        Input.Down.Add(KeyCode.Q);
        Input.Held.Add(KeyCode.Q);
        poll();
        Check(allow(KeyMap._Drop), "Rebound rocket key blocked a normal hand action away from the rocket");
        TideRocketEva.HasPrompt = true;
        Input.Held.Add(KeyCode.LeftAlt);
        poll();
        Check(allow(KeyMap._Drop), "Rebound rocket key ignored Alt");
        Input.Held.Remove(KeyCode.LeftAlt);
        poll();
        Check(!allow(KeyMap._Drop), "Rebound rocket key dropped a tool while boarding");
        TideRocketEva.HasPrompt = false;
        Input.Down.Clear();
        Input.Held.Clear();
        Input.Up.Add(KeyCode.Q);
        poll();
        Check(!allow(KeyMap._Drop), "Boarding key release dropped a tool");
        Input.Up.Clear();
        poll();
        Check(allow(KeyMap._Drop), "Boarding key stayed suppressed");
        Console.WriteLine("PASS rocket key swapped with hand action, Alt bypass and release after boarding");
    }
}
