using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Inventory;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.UI;
using HarmonyLib;
using InputSystem;
using UnityEngine;

namespace MillersTide;

// Keep the jetpack's native thrust, propellant, stabilization and velocity limits.
// All six directions in HandleJetpack are read from the owner's CharacterRotationY.
internal sealed class TideEvaFlight : IDisposable
{
    private readonly Harmony patches = new(TidePlugin.ModId + ".evaflight");
    private static Human pilot;
    private static Quaternion attitude;
    private static int lastTurn = -1;
    internal static KeyCode RollLeft = KeyCode.Q, RollRight = KeyCode.E, DescendKey = KeyCode.C;
    private static KeyCode left, right, down, rocket;
    private static bool readingLook, readingOrbit, orbitActive;

    internal TideEvaFlight()
    {
        try
        {
            HarmonyMethod Hook(string name) => new(typeof(TideEvaFlight), name);
            patches.Patch(AccessTools.DeclaredMethod(typeof(KeyMap), "PollInputs"), prefix: Hook(nameof(Poll)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(KeyWrap), "InvokeEvent"), prefix: Hook(nameof(AllowAction)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(KeyManager), nameof(KeyManager.GetDescend)),
                postfix: Hook(nameof(Descend)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(CameraController), "CacheCameraPosition"),
                prefix: Hook(nameof(BeginView)), postfix: Hook(nameof(FinishView)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(CameraController), "SetMouseLook"),
                prefix: Hook(nameof(BeginLook)), postfix: Hook(nameof(EndLook)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(ThirdPersonOrbitCam), "UpdateCamera"),
                prefix: Hook(nameof(BeginOrbit)), transpiler: Hook(nameof(OrbitAxes)), postfix: Hook(nameof(EndOrbit)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static Human ActivePilot()
    {
        if (GameManager.GameState != GameState.Running || WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            CameraController.CinematicMode || !CameraController.Instance) return null;
        Human player = Human.LocalHuman;
        if (!player || CameraController.Instance.TrackedEntity != player || !player.HasAuthority ||
            player.IsBeingDestroyed || player.Dead || player.Unconscious || player.IsRagdoll ||
            player.ParentSlot != null || player.TargetLadder || player.Room != null ||
            !player.CharacterRotationY || !player.MovementController ||
            player.MovementController.ControlMode != MovementController.Mode.Jetpack ||
            player.MovementController.SideGrabLock || WorldManager.HasGravityAtHeight(player.Position.y) ||
            Cell.IsInCrewModule(player.Cell, out _) || TideAsteroidGravity.InGravity(player.Position))
            return null;
        return player;
    }

    private static bool CanLook() =>
        Application.isFocused && !WorldManager.IsGamePaused && KeyManager.InputState == KeyInputState.Game &&
        !Cursor.visible && !ConsoleWindow.IsOpen && !InputWindowBase.IsInputWindow &&
        !Stationpedia.IsOpenAndLocked && !CameraController.IsHoldedCamera &&
        !CharacterCustomisation.CharacterCustomisationManager.IsSceneLoaded;

    private static bool CanFly() => CanLook() && InventoryManager.CurrentMode == InventoryManager.Mode.Normal &&
        !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt);

    // Ownership lasts through key-up, even after a rebind or a return to gravity.
    // Releasing a roll must never throw the item in the active hand.
    private static KeyCode Capture(KeyCode captured, KeyCode binding, bool pressed, bool allowed)
    {
        if (captured != KeyCode.None && (captured != binding || !pressed) &&
            (Input.GetKey(captured) || Input.GetKeyUp(captured))) return captured;
        return pressed && allowed ? binding : KeyCode.None;
    }

    private static void Poll()
    {
        bool pressLeft = Input.GetKeyDown(RollLeft), pressRight = Input.GetKeyDown(RollRight),
            pressDown = Input.GetKeyDown(DescendKey);
        bool allowed = (pressLeft || pressRight || pressDown) && ActivePilot() && CanFly();
        left = Capture(left, RollLeft, pressLeft, allowed);
        right = Capture(right, RollRight, pressRight, allowed);
        down = Capture(down, DescendKey, pressDown, allowed);
        // Swapping the rocket key with a roll key must not drop a tool while boarding.
        KeyCode eva = TideRocketEva.EvaKey;
        if (rocket != KeyCode.None || eva == KeyMap._Drop?.Key || eva == KeyMap._SwapHands?.Key)
        {
            bool pressed = Input.GetKeyDown(eva);
            rocket = Capture(rocket, eva, pressed, pressed && TideRocketEva.HasPrompt && CanLook() &&
                !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt));
        }
    }

    private static bool AllowAction(KeyWrap __instance)
    {
        if (__instance != KeyMap._Drop && __instance != KeyMap._SwapHands) return true;
        KeyCode key = __instance.Key;
        return key == KeyCode.None || key != left && key != right && key != down && key != rocket;
    }

    private static void Descend(ref float __result)
    {
        if (down == DescendKey && Input.GetKey(down) && __result < 1f && ActivePilot() && CanFly() &&
            !KeyManager.GetButton(KeyMap.PrimaryAction) && !KeyManager.GetButton(KeyMap.SecondaryAction))
            __result = 1f;
    }

    internal static Quaternion Steer(Quaternion current, float yaw, float pitch, int roll, float dt) =>
        (current * Quaternion.Euler(-pitch, yaw, roll * 90f * Mathf.Clamp(dt, 0f, .1f))).normalized;

    private static void Turn(float yaw, float pitch)
    {
        if (lastTurn == Time.frameCount) return;
        lastTurn = Time.frameCount;
        int roll = CanFly() ? (left == RollLeft && Input.GetKey(left) ? 1 : 0) -
                              (right == RollRight && Input.GetKey(right) ? 1 : 0) : 0;
        attitude = Steer(attitude, yaw, pitch, roll, Time.deltaTime);
    }

    // These angles keep the stock camera pivot, aim data and return to gravity
    // aligned with the view. The quaternion remains authoritative through poles.
    private static void Sync(CameraController camera)
    {
        Vector3 forward = attitude * Vector3.forward;
        camera.RotationX = Mathf.Asin(Mathf.Clamp(forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        if (forward.x * forward.x + forward.z * forward.z > .000001f)
            camera.RotationY = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        pilot.CharacterRotationY.rotation = attitude;
    }

    internal static void FaceDestination(CameraController camera, float yaw, float pitch)
    {
        if (CameraController.CinematicMode) return;
        camera.RotationX = -pitch;
        camera.RotationY = yaw;
        if (camera.ThirdController && camera.ThirdController.enabled)
        {
            camera.ThirdController.Horizontal = yaw;
            camera.ThirdController.Vertical = pitch;
        }
        if (pilot) attitude = Quaternion.Euler(pitch, yaw, 0f);
    }

    private static void BeginView(CameraController __instance)
    {
        if (__instance != CameraController.Instance) return;
        Human next = ActivePilot();
        if (next != pilot)
        {
            Release();
            if (!next) return;
            pilot = next;
            attitude = Quaternion.Euler(-__instance.RotationX, __instance.RotationY, 0f);
        }
        if (pilot) Sync(__instance);
    }

    private static void FinishView(CameraController __instance)
    {
        if (!pilot || __instance != CameraController.Instance) return;
        Sync(__instance);
        if (CameraController.IsThirdPerson) return;
        CameraController.CameraRotation = attitude;
        __instance.MainCameraTransform.rotation = attitude;
    }

    // Read the game's sensitivity, controller and inversion-adjusted deltas from
    // zero each frame. The ordinary ground tilt clamp cannot lock us at a pole.
    private static void BeginLook(CameraController __instance)
    {
        readingLook = pilot && __instance == CameraController.Instance;
        if (readingLook) __instance.RotationX = __instance.RotationY = 0f;
    }

    private static void EndLook(CameraController __instance)
    {
        if (!readingLook) return;
        readingLook = false;
        if (CanLook()) Turn(__instance.RotationY, __instance.RotationX);
        Sync(__instance);
    }

    private static void BeginOrbit(ThirdPersonOrbitCam __instance, bool ___isControlHeld)
    {
        orbitActive = pilot && __instance == CameraController.Instance.ThirdController && !CameraController.IsHoldedCamera;
        readingOrbit = orbitActive && !___isControlHeld && CanLook();
        if (readingOrbit) __instance.Horizontal = __instance.Vertical = 0f;
    }

    // Retain the native collision sweep, shoulder toggle and zoom, with the
    // orbit offset and camera up vector expressed in the suit's frame.
    private static IEnumerable<CodeInstruction> OrbitAxes(IEnumerable<CodeInstruction> code)
    {
        var euler = AccessTools.Method(typeof(Quaternion), nameof(Quaternion.Euler),
            new[] { typeof(float), typeof(float), typeof(float) });
        var look = AccessTools.Method(typeof(Transform), nameof(Transform.LookAt), new[] { typeof(Vector3) });
        int rotations = 0, targets = 0;
        foreach (var ins in code)
        {
            if (ins.Calls(euler))
            {
                rotations++;
                ins.operand = AccessTools.DeclaredMethod(typeof(TideEvaFlight), nameof(OrbitRotation));
            }
            else if (ins.Calls(look))
            {
                targets++;
                ins.opcode = OpCodes.Call;
                ins.operand = AccessTools.DeclaredMethod(typeof(TideEvaFlight), nameof(LookAt));
            }
            yield return ins;
        }
        if (rotations != 1 || targets != 1) throw new InvalidOperationException("Unexpected third-person camera layout.");
    }

    private static Quaternion OrbitRotation(float x, float y, float z)
    {
        if (!orbitActive) return Quaternion.Euler(x,y,z);
        if (readingOrbit) Turn(y,-x);
        return attitude;
    }

    private static void LookAt(Transform camera, Vector3 target)
    {
        if (orbitActive) camera.LookAt(target, attitude * Vector3.up);
        else camera.LookAt(target);
    }

    private static void EndOrbit(ThirdPersonOrbitCam __instance)
    {
        if (!orbitActive) return;
        orbitActive = readingOrbit = false;
        var camera = CameraController.Instance;
        Sync(camera);
        __instance.Horizontal = camera.RotationY;
        __instance.Vertical = -camera.RotationX;
    }

    internal static void Release()
    {
        if (pilot && pilot.CharacterRotationY && CameraController.Instance &&
            CameraController.Instance.TrackedEntity == pilot && pilot.ParentSlot == null && !pilot.IsRagdoll)
            pilot.CharacterRotationY.rotation = Quaternion.Euler(0f, CameraController.Instance.RotationY, 0f);
        pilot = null;
        readingLook = readingOrbit = orbitActive = false;
        lastTurn = -1;
    }

    public void Dispose()
    {
        Release();
        left = right = down = rocket = KeyCode.None;
        patches.UnpatchSelf();
    }
}
