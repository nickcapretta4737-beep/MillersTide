using System.Reflection;
using Assets.Scripts.Objects.Entities;
using UnityEngine;
using Q = System.Numerics.Quaternion;
using V = System.Numerics.Vector3;

namespace MillersTide
{
    internal static class TidePlugin
    {
        public const string ModId = "local.millerstide", WorldId = "MillerTide";
    }
    internal static class TideWaterMotion
    {
        internal const float MaximumSwimSpeed = 1.8f;
        internal readonly record struct PoseSample(float Depth, bool Grounded)
        {
            internal float Swim => Grounded ? 0f : Depth;
            internal float Wade => Grounded ? Depth : 0f;
        }
        internal static PoseSample ReadPose(Human h) => new(h.Weight, h.Grounded);
        internal static Vector3 SwimDrift(Human h) => h.Drift;
    }
}

namespace HarmonyLib
{
    public sealed class HarmonyMethod(Type type, string name)
    {
        public readonly Action<Human> Invoke = type.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate<Action<Human>>();
    }
    public sealed class Harmony
    {
        public Harmony(string id) { }
        public static readonly Dictionary<string, Action<Human>> Hooks = new();
        public void Patch(MethodInfo method, HarmonyMethod prefix = null, HarmonyMethod postfix = null) =>
            Hooks.Add(method.Name, (prefix ?? postfix).Invoke);
        public void UnpatchSelf() => Hooks.Clear();
    }
    public static class AccessTools
    {
        public static MethodInfo DeclaredMethod(Type type, string name, Type[] args) => type.GetMethod(name, args);
    }
}

namespace Assets.Scripts.GridSystem
{
    public enum GameState { Running, Loading }
}
namespace Assets.Scripts
{
    public static class WorldManager { public static string CurrentWorldId = "MillerTide"; }
    public class CameraController : UnityEngine.Object
    {
        public static Camera CurrentCamera = new();
        public static CameraController Instance = new();
        public static bool IsThirdPerson;
        public Human TrackedEntity;
    }
    public class MovementController : UnityEngine.Object
    {
        public const int CastingHash = 1, ThrowingHash = 2, HasItemHash = 3;
        public bool SideGrabLock;
    }
    public static class GameManager
    {
        public static bool IsBatchMode;
        public static GridSystem.GameState GameState = GridSystem.GameState.Running;
        public static event Action OnGameStateChange;
        public static void NotifyGameStateChange() => OnGameStateChange?.Invoke();
    }
}
namespace Assets.Scripts.Objects.Entities
{
    public class Slot { public bool Full; public bool IsNotEmpty() => Full; }
    public class Brain { public bool IsOnline = true; }
    public class Body : UnityEngine.Object { public Vector3 velocity; }
    public sealed class Human : UnityEngine.Object
    {
        public bool IsRagdoll, IsLocalPlayer, IsOccluded, HasAuthority, Unconscious, TargetLadder;
        public float Weight = 1f;
        public bool Grounded;
        public Brain OrganBrain = new();
        public Body ActiveRigidbody = new();
        public MovementController MovementController = new();
        public struct Packet { public Vector3 Velocity; }
        public Packet LastPhysicsUpdate;
        public Slot LeftHandSlot = new(), RightHandSlot = new();
        public long ReferenceId;
        public Vector3 Position, Drift;
        public Animator Animator = new();
        public Transform CharacterRotationY => Animator.transform;
        public Transform CameraRig = new();
        public void LateUpdate() => HarmonyLib.Harmony.Hooks[nameof(LateUpdate)](this);
        public void UpdateEachFrame() => HarmonyLib.Harmony.Hooks[nameof(UpdateEachFrame)](this);
        public void OnDestroy() => HarmonyLib.Harmony.Hooks[nameof(OnDestroy)](this);
    }
}
namespace UnityEngine
{
    public class Object { public static implicit operator bool(Object value) => value is not null; }
    public static class Application { public static bool isBatchMode; }
    public static class Time { public static double timeAsDouble; }
    public static class Mathf
    {
        public const float PI = MathF.PI, Deg2Rad = MathF.PI / 180f;
        public static float Max(float a, float b) => MathF.Max(a, b);
        public static float Min(float a, float b) => MathF.Min(a, b);
        public static float Abs(float a) => MathF.Abs(a);
        public static float MoveTowards(float from, float to, float step) => from + Math.Clamp(to - from, -step, step);
        public static float Sin(float a) => MathF.Sin(a);
        public static float Cos(float a) => MathF.Cos(a);
        public static float Exp(float a) => MathF.Exp(a);
        public static float Clamp01(float a) => Math.Clamp(a, 0f, 1f);
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        public static float InverseLerp(float a, float b, float v) => Clamp01((v - a) / (b - a));
    }
    public record struct Vector3(float x, float y, float z)
    {
        public static implicit operator V(Vector3 a) => new(a.x, a.y, a.z);
        public static implicit operator Vector3(V v) => new(v.X, v.Y, v.Z);
        public float sqrMagnitude => ((V)this).LengthSquared();
        public float magnitude => ((V)this).Length();
        public static Vector3 operator +(Vector3 a, Vector3 b) => (V)a + (V)b;
        public static Vector3 operator -(Vector3 a, Vector3 b) => (V)a - (V)b;
        public static Vector3 operator /(Vector3 a, float t) => (V)a / t;
        public static Vector3 ClampMagnitude(Vector3 v, float m) => v.magnitude > m ? V.Normalize(v) * m : v;
        public static Vector3 Lerp(Vector3 a, Vector3 b, float t) => V.Lerp(a, b, Mathf.Clamp01(t));
    }
    public readonly record struct Quaternion(Q Value)
    {
        public static Quaternion identity => new(Q.Identity);
        public static Quaternion operator *(Quaternion a, Quaternion b) => new(Q.Normalize(a.Value * b.Value));
        public static Vector3 operator *(Quaternion q, Vector3 v) => V.Transform(v, q.Value);
        public Quaternion Inverse => new(Q.Inverse(Value));
        public static Quaternion AngleAxis(float angle, Vector3 axis) =>
            new(Q.CreateFromAxisAngle(V.Normalize(axis), angle * Mathf.Deg2Rad));
        public static Quaternion Slerp(Quaternion a, Quaternion b, float t) => new(Q.Slerp(a.Value, b.Value, t));
        public static Quaternion FromToRotation(Vector3 from, Vector3 to)
        {
            V a = V.Normalize(from), b = V.Normalize(to);
            return new(Q.Normalize(new Q(V.Cross(a, b), 1 + V.Dot(a, b))));
        }
    }
    public class Transform(Transform parent = null, Vector3 offset = default) : Object
    {
        public Vector3 position => parent ? parent.position + parent.rotation * offset : offset;
        public Vector3 right => TransformDirection(V.UnitX);
        public Vector3 up => TransformDirection(V.UnitY);
        public Vector3 forward => TransformDirection(V.UnitZ);
        public Vector3 TransformDirection(Vector3 v) => rotation * v;
        public Vector3 InverseTransformDirection(Vector3 v) => rotation.Inverse * v;
        public bool IsChildOf(Transform root) => root == this || parent && parent.IsChildOf(root);
        public Quaternion localRotation = Quaternion.identity;
        public Quaternion rotation
        {
            get => parent ? parent.rotation * localRotation : localRotation;
            set => localRotation = parent ? parent.rotation.Inverse * value : value;
        }
    }
    public sealed class Camera : Object
    {
        public bool isActiveAndEnabled = true;
        public Transform transform = new();
    }
    public enum HumanBodyBones
    {
        Hips, Spine, Neck, Head, LeftUpperArm, LeftLowerArm, LeftHand, RightUpperArm, RightLowerArm, RightHand,
        LeftUpperLeg, LeftLowerLeg, LeftFoot, RightUpperLeg, RightLowerLeg, RightFoot
    }
    public sealed class Avatar : Object { public bool isValid = true; }
    public sealed class Animator : Object
    {
        public bool isActiveAndEnabled = true, isHuman = true;
        public Avatar avatar = new();
        public Transform transform = new();
        public int Action;
        public bool GetBool(int hash) => Action == hash;
        public readonly Transform[] Bones;
        public Transform GetBoneTransform(HumanBodyBones bone) => Bones[(int)bone];
        public Animator()
        {
            var hips = new Transform(transform, new(0, 1, 0));
            var spine = new Transform(hips, new(0, .22f, 0));
            var neck = new Transform(spine, new(0, .4f, 0));
            List<Transform> bones = [hips, spine, neck, new Transform(neck, new(0, .1f, 0))];
            foreach (bool arm in new[] { true, false })
                foreach (int side in new[] { -1, 1 })
                {
                    var upper = new Transform(arm ? spine : hips, new(side * .16f, arm ? .32f : 0, 0));
                    Vector3 segment = new(0, arm ? -.32f : -.41f, 0);
                    var lower = new Transform(upper, segment);
                    bones.AddRange([upper, lower, new Transform(lower, segment)]);
                }
            Bones = bones.ToArray();
        }
    }
}
