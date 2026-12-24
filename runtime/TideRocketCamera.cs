using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.Inventory;
using Thing = Assets.Scripts.Objects.Thing;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using UnityEngine.EventSystems;
using Assets.Scripts.Serialization;
using Assets.Scripts.UI;
using Assets.Scripts.Util;
using HarmonyLib;
using Objects.Rockets;
using UnityEngine;

namespace MillersTide;

// Keep the game's third-person switch, visibility masks, helmet and zoom state.
// Only replace the seated pose, which otherwise fixes the view inside the chair.
internal sealed class TideRocketCamera : IDisposable
{
    private readonly Harmony patches = new(TidePlugin.ModId + ".rocketcamera");
    private static int activeSeatId;
    private static int lastLookFrame = -1;
    private static float yaw, pitch;
    private static int exitFrame = -1;
    private static RocketZoom zoom;
    private static int partCount = -1;
    private static float clearance;
    private static string lastStop;
    private static bool manualLook;

    internal TideRocketCamera()
    {
        try
        {
            patches.Patch(AccessTools.DeclaredMethod(typeof(CameraController), "CacheCameraPosition"),
                transpiler: new HarmonyMethod(typeof(TideRocketCamera), nameof(RouteCamera)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // Insert after stock mouse-wheel handling. Rejoin the seat's normal position
    // cache before Entity.OnCameraUpdate, camera smoothing and MainCameraPosition.
    private static IEnumerable<CodeInstruction> RouteCamera(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var body = new List<CodeInstruction>(instructions);
        var seated = AccessTools.DeclaredPropertyGetter(typeof(CameraController), "FixedInSlot");
        var main = AccessTools.DeclaredField(typeof(CameraController), nameof(CameraController.MainCameraTransform));
        var effective = AccessTools.DeclaredField(typeof(CameraController), nameof(CameraController.EffectiveCameraPosition));
        int wheel = body.FindIndex(i => i.Calls(AccessTools.PropertyGetter(typeof(Input), nameof(Input.mouseScrollDelta))));
        int entry = body.FindIndex(i => i.Calls(seated));
        var position = AccessTools.DeclaredField(typeof(CameraController), nameof(CameraController.CameraPosition));
        int cache = body.FindLastIndex(i => i.StoresField(effective)) - 5;
        if (wheel < 0 || wheel >= entry || cache <= entry || body[cache].opcode != OpCodes.Ldarg_0 || !body[cache + 1].LoadsField(main) ||
            !body[cache + 2].Calls(AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.position))) ||
            !body[cache + 3].StoresField(position) || !body[cache + 4].LoadsField(position))
            throw new InvalidOperationException("Unrecognized seated camera layout.");

        // While already outside, don't let stock also decrement its short
        // third-person offset. It would snap us back into the chair.
        Label orbit = generator.DefineLabel();
        body[entry].labels.Add(orbit);
        Label resume = generator.DefineLabel();
        body[cache].labels.Add(resume);
        body.InsertRange(entry, new[]
        {
            new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(body[entry]),
            new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(TideRocketCamera), nameof(TryOrbit))),
            new CodeInstruction(OpCodes.Brtrue, resume)
        });
        body.InsertRange(wheel, new[]
        {
            new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(body[wheel]),
            new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(TideRocketCamera), nameof(OwnsWheel))),
            new CodeInstruction(OpCodes.Brtrue, orbit)
        });
        return body;
    }

    private static CrewModuleChair LocalSeat(CameraController camera)
    {
        if (camera != CameraController.Instance || !camera.ThirdController || !camera.ThirdController.enabled ||
            !TidePlugin.IsWorldSession() || CameraController.CinematicMode || !camera.MainCameraTransform ||
            camera.TrackedEntity is not Human local || !local || local != Human.LocalHuman ||
            local.IsBeingDestroyed || local.Dead || local.Unconscious || local.IsRagdoll ||
            local.ParentSlot?.Parent is not CrewModuleChair seat || !seat || seat.IsBeingDestroyed ||
            seat.RocketNetwork?.Rocket is { BeingDestroyed: true }) return null;
        return seat;
    }

    private static bool OwnsWheel(CameraController camera) =>
        exitFrame == Time.frameCount || LocalSeat(camera);

    // Keep the sightline off the long axis even for a very tall stack. Compute
    // the padded horizontal envelope only when boarding or changing the hull.
    private static float HullRadius(CrewModuleChair seat, Vector3 center)
    {
        var network = seat.RocketNetwork;
        if (network == null) return 3f;
        float radius = 3f;
        foreach (var part in network.StructureList)
        {
            if (part is not Thing section || !section || section.IsBeingDestroyed) continue;
            Bounds bounds = section.Bounds;
            var matrix = section.transform.localToWorldMatrix;
            Vector3 d = matrix.MultiplyPoint3x4(bounds.center) - center;
            Vector3 e = bounds.extents;
            float x = Mathf.Abs(d.x) + Mathf.Abs(matrix.m00 * e.x) + Mathf.Abs(matrix.m01 * e.y) + Mathf.Abs(matrix.m02 * e.z);
            float z = Mathf.Abs(d.z) + Mathf.Abs(matrix.m20 * e.x) + Mathf.Abs(matrix.m21 * e.y) + Mathf.Abs(matrix.m22 * e.z);
            radius = Mathf.Max(radius, Mathf.Sqrt(x * x + z * z) + 0.65f);
        }
        return Mathf.Min(radius, RocketZoom.Max);
    }

    internal static Vector3 OrbitPosition(Vector3 center, Quaternion rotation, float distance) =>
        center - rotation * Vector3.forward * distance;

    internal static float PitchLimit(float radius, float distance) =>
        radius <= distance * 0.5f ? 60f : Mathf.Acos(Mathf.Clamp01(radius / distance)) * Mathf.Rad2Deg;

    private static bool TryOrbit(CameraController camera)
    {
        if (camera != CameraController.Instance) return false;
        var seat = LocalSeat(camera);
        if (!seat)
        {
            // Stock third person interpolates from a cached avatar position
            // which can still be back at the launchpad after a flight.
            if (activeSeatId != 0 && camera.ThirdController && camera.ThirdController.enabled &&
                camera.TrackedEntity is Human actor && actor && actor == Human.LocalHuman &&
                !actor.IsBeingDestroyed && actor.ParentSlot == null && InventoryManager.Parent == actor)
            {
                camera.ThirdController.ResetAll();
                if (TideDestinationView.ActiveId != null)
                    TideDestinationView.Aim(out camera.ThirdController.Horizontal, out camera.ThirdController.Vertical);
            }
            activeSeatId = 0;
            lastStop = null;
            return false;
        }

        // Follow the actual crew module, never the simulated chart position.
        var cabin = seat.RocketNetwork?.CrewModule;
        if (!cabin) cabin = seat.CrewModule;
        Vector3 center = cabin ? cabin.transform.position : seat.transform.position;
        int seatId = seat.GetInstanceID();
        bool entering = activeSeatId != seatId;
        if (entering)
        {
            activeSeatId = seatId;
            yaw = camera.ThirdController.Horizontal;
            pitch = Mathf.Clamp(camera.ThirdController.Vertical, -60f, 60f);
            zoom.Begin(Time.frameCount);
        }
        int count = seat.RocketNetwork?.StructureList.Count ?? 0;
        if (entering || count != partCount)
        {
            partCount = count;
            clearance = HullRadius(seat, center);
        }
        bool travelling = TideDestinationView.Travelling;
        string stop = travelling ? "Flight" : TideDestinationView.ActiveId;
        if (entering || stop != lastStop)
        {
            lastStop = stop;
            if (entering || !travelling)
            {
                manualLook = false;
                if (stop != null) TideDestinationView.Aim(out yaw, out pitch);
            }
        }

        // CacheCameraPosition can run several times per frame. Apply look once,
        // but always follow the current hull transform, even with a UI open.
        bool advance = lastLookFrame != Time.frameCount && !WorldManager.IsGamePaused && Application.isFocused;
        if (advance) lastLookFrame = Time.frameCount;
        if (advance && KeyManager.InputState == KeyInputState.Game && !Cursor.visible &&
            !ConsoleWindow.IsOpen && !InputWindowBase.IsInputWindow && !Stationpedia.IsOpenAndLocked)
        {
            if (Settings.CurrentData.MouseWheelZoom && (!EventSystem.current || !EventSystem.current.IsPointerOverGameObject()) &&
                !InventoryManager.Instance.ActiveHand.Slot.Contains<Tablet>() &&
                zoom.Scroll(Time.frameCount, Input.mouseScrollDelta.y, KeyManager.GetButton(KeyMap.ThirdPersonControl)))
            {
                exitFrame = Time.frameCount;
                activeSeatId = 0;
                lastStop = null;
                ThirdPersonOrbitCam.zoomOffset.z = camera.TPCMinZoom;
                camera.SetThirdPersonCamera(false);
                return false;
            }
            var input = Singleton<InputManager>.Instance;
            float x = input.GetAxis("LookX"), y = input.GetAxis("LookY");
            if (KeyManager.HasAxis(ControllerMap.HorizontalLook))
                x = Mathf.Clamp(x + ControllerMap.HorizontalLook.Output, -1f, 1f);
            if (KeyManager.HasAxis(ControllerMap.VerticalLook))
                y = Mathf.Clamp(y + ControllerMap.VerticalLook.Output, -1f, 1f);
            if (Mathf.Abs(x) + Mathf.Abs(y) > .01f) manualLook = true;
            yaw = Mathf.Repeat(yaw + x * CameraController.CameraSensitivity, 360f);
            pitch = Mathf.Clamp(pitch + (Settings.CurrentData.InvertMouse ? y : -y) *
                CameraController.CameraSensitivity, -60f, 60f);
        }
        if (advance && travelling && !manualLook)
        {
            TideDestinationView.Aim(out float targetYaw, out float targetPitch);
            float step = 65f * Mathf.Min(.05f, Time.unscaledDeltaTime);
            yaw = Mathf.MoveTowardsAngle(yaw, targetYaw, step);
            pitch = Mathf.MoveTowards(pitch, targetPitch, step);
        }

        float distance = Mathf.Max(clearance, zoom.Advance(Time.frameCount, Time.unscaledDeltaTime));
        float limit = PitchLimit(clearance, distance);
        Quaternion rotation = Quaternion.Euler(Mathf.Clamp(pitch, -limit, limit), yaw, 0f);
        Vector3 eye = OrbitPosition(center, rotation, distance);
        // Lag the framing a few degrees behind vertical motion, without
        // changing the camera's distance from the hull or its clearance.
        if (!manualLook && TideDestinationView.Vertical.Active)
            rotation *= Quaternion.Euler(4f * TideDestinationView.Vertical.Trail, 0f, 0f);
        camera.MainCameraTransform.SetPositionAndRotation(eye, rotation);
        CameraController.CameraRotation = rotation;
        return true;
    }

    internal static void ResetSession()
    {
        activeSeatId = 0;
        partCount = lastLookFrame = exitFrame = -1;
        lastStop = null;
        zoom = default;
    }

    public void Dispose()
    {
        ResetSession();
        patches.UnpatchSelf();
    }
}

internal struct RocketZoom
{
    internal const float Min = 10f, Max = 30f;
    internal float Target { get; private set; }
    private float distance;
    private int inputFrame, animationFrame;

    internal void Begin(int frame)
    {
        Target = distance = Min;
        inputFrame = animationFrame = frame;
    }

    // The entry notch belongs to Stationeers. At minimum, require the normal
    // third-person modifier for the extra inward notch to return to the seat.
    internal bool Scroll(int frame, float delta, bool modifier)
    {
        if (frame == inputFrame || delta == 0f || !float.IsFinite(delta)) return false;
        inputFrame = frame;
        if (delta > 0f && Target <= Min && modifier) return true;
        Target = Mathf.Clamp(Target - 2f * delta, Min, Max);
        return false;
    }

    internal float Advance(int frame, float dt)
    {
        if (frame == animationFrame || distance == Target) return distance;
        animationFrame = frame;
        distance += (Target - distance) * (1f - Mathf.Exp(-16f * dt));
        if (Mathf.Abs(Target - distance) < 0.01f) distance = Target;
        return distance;
    }
}
