using System.Reflection;
using Assets.Scripts.GridSystem;
using UnityEngine;
using Rotation = System.Numerics.Quaternion;

namespace MillersTide;

// Euler requires a running Unity engine. System.Numerics uses the same Y-X-Z
// composition as Unity. Keep Unity's managed vector math for the assertions.
internal readonly record struct Quaternion(Rotation Value)
{
    internal static Quaternion Euler(float x, float y, float z) => new(Rotation.CreateFromYawPitchRoll(
        y * Mathf.Deg2Rad, x * Mathf.Deg2Rad, z * Mathf.Deg2Rad));
    internal Quaternion normalized => new(Rotation.Normalize(Value));
    public static Quaternion operator *(Quaternion a, Quaternion b) => new(a.Value * b.Value);
    public static Vector3 operator *(Quaternion rotation, Vector3 vector)
    {
        var v = System.Numerics.Vector3.Transform(new System.Numerics.Vector3(vector.x, vector.y, vector.z), rotation.Value);
        return new Vector3(v.X, v.Y, v.Z);
    }
}
internal class SceneObject
{
    public static implicit operator bool(SceneObject value) => value != null;
}
internal class Transform : SceneObject
{
    internal Quaternion rotation = Quaternion.Euler(0, 0, 0);
    internal Vector3 cameraUp = Vector3.up;
    internal void LookAt(Vector3 target) => cameraUp = Vector3.up;
    internal void LookAt(Vector3 target, Vector3 up) => cameraUp = up;
}
internal static class TidePlugin { internal const string WorldId = "MillerTide", ModId = "test"; }
internal static class TideRocketEva { internal static KeyCode EvaKey = KeyCode.K; internal static bool HasPrompt; }
internal static class GameManager { internal static GameState GameState = GameState.Running; }
internal static class WorldManager
{
    internal static bool IsGamePaused;
    internal static string CurrentWorldId = TidePlugin.WorldId;
    internal static bool HasGravityAtHeight(float y) => y < 1000f;
}
internal static class TideAsteroidGravity { internal static bool InGravity(Vector3 position) => position.x > 300f; }
internal static class Cell
{
    internal static bool IsInCrewModule(object cell, out object module) { module = cell; return cell != null; }
}
internal class Human : SceneObject
{
    internal static readonly Human LocalHuman = new();
    internal bool HasAuthority = true;
    internal bool IsBeingDestroyed, Dead, Unconscious, IsRagdoll;
    internal object ParentSlot, Cell, Room;
    internal Transform TargetLadder;
    internal Vector3 Position = new(0f, 2000f, 0f);
    internal readonly Transform CharacterRotationY = new();
    internal readonly MovementController MovementController = new();
}
internal class MovementController : SceneObject
{
    internal enum Mode { Jetpack, Animation, JetpackGravity, Seated }
    internal Mode ControlMode = Mode.Jetpack;
    internal bool SideGrabLock;
}
internal class CameraController : SceneObject
{
    internal static readonly CameraController Instance = new();
    internal static bool CinematicMode, IsHoldedCamera, IsThirdPerson;
    internal static Quaternion CameraRotation;
    internal readonly Transform MainCameraTransform = new();
    internal readonly ThirdPersonOrbitCam ThirdController = new();
    internal Human TrackedEntity = Human.LocalHuman;
    internal float RotationX, RotationY;
}
internal class ThirdPersonOrbitCam : SceneObject
{
    internal bool enabled;
    internal float Horizontal, Vertical;
    internal Transform Target => InventoryManager.Parent?.CharacterRotationY;
}
internal static class InventoryManager
{
    internal enum Mode { Normal, Placement }
    internal static Mode CurrentMode = Mode.Normal;
    internal static Human Parent => Human.LocalHuman;
}
internal static class Time { internal static int frameCount; internal static float deltaTime = 0.1f; }
internal static class Input
{
    internal static readonly HashSet<KeyCode> Down = new(), Held = new(), Up = new();
    internal static bool GetKeyDown(KeyCode key) => Down.Contains(key);
    internal static bool GetKey(KeyCode key) => Held.Contains(key);
    internal static bool GetKeyUp(KeyCode key) => Up.Contains(key);
}
internal sealed class KeyWrap(KeyCode key) { internal KeyCode Key = key; }
internal static class KeyMap
{
    internal static readonly KeyWrap _Drop = new(KeyCode.Q), _SwapHands = new(KeyCode.E);
    internal const KeyCode PrimaryAction = KeyCode.Mouse0, SecondaryAction = KeyCode.Mouse1;
}
internal static class KeyManager
{
    internal static KeyInputState InputState = KeyInputState.Game;
    internal static bool GetButton(KeyCode key) => Input.GetKey(key);
    internal static float GetDescend() => 0f;
}
internal static class Application { internal static bool isFocused = true; }
internal static class Cursor { internal static bool visible; }
internal static class ConsoleWindow { internal static bool IsOpen; }
internal static class InputWindowBase { internal static bool IsInputWindow; }
internal static class Stationpedia { internal static bool IsOpenAndLocked; }
internal static class CharacterCustomisation
{
    internal static class CharacterCustomisationManager { internal static bool IsSceneLoaded; }
}
// The supplied Harmony targets Unity Mono. Use CLR reflection in the offline test.
internal static class AccessTools
{
    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    internal static MethodInfo DeclaredMethod(Type type, string name) => type.GetMethod(name, Flags);
    internal static MethodInfo Method(Type type, string name, Type[] args) => type.GetMethod(name, Flags, args);
}
