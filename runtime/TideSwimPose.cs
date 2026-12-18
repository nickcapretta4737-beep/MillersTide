using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Entities;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

internal sealed class TideSwimPose : IDisposable
{
    private const float OtherSwimmerRange = 32f;
    private static TideSwimPose instance;
    private readonly Harmony patches = new(TidePlugin.ModId + ".swimpose");
    private readonly Dictionary<Human, Rig> rigs = new();

    internal TideSwimPose()
    {
        if (Application.isBatchMode || GameManager.IsBatchMode)
            return;

        try
        {
            var type = typeof(Human);
            var late = AccessTools.DeclaredMethod(type, nameof(Human.LateUpdate), Type.EmptyTypes);
            var update = AccessTools.DeclaredMethod(type, nameof(Human.UpdateEachFrame), Type.EmptyTypes);
            var destroy = AccessTools.DeclaredMethod(type, nameof(Human.OnDestroy), Type.EmptyTypes);
            if (late == null || update == null || destroy == null)
                throw new MissingMethodException("Stationeers' human animation hooks could not be found.");

            patches.Patch(late, postfix: new HarmonyMethod(typeof(TideSwimPose), nameof(AfterAnimator)));
            patches.Patch(update, prefix: new HarmonyMethod(typeof(TideSwimPose), nameof(BeforeNativeUpdate)));
            patches.Patch(destroy, prefix: new HarmonyMethod(typeof(TideSwimPose), nameof(ReleaseHuman)));
            GameManager.OnGameStateChange += ResetSession;
            instance = this;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static void AfterAnimator(Human __instance) => instance?.Apply(__instance);

    private static void BeforeNativeUpdate(Human __instance)
    {
        // The next native animation and foley pass should only see its own bone rotations.
        if (instance != null && instance.rigs.TryGetValue(__instance, out Rig rig))
            rig.Restore();
    }

    private static void ReleaseHuman(Human __instance)
    {
        if (instance != null && instance.rigs.Remove(__instance, out Rig rig))
            rig.Restore();
    }

    private void Apply(Human human)
    {
        rigs.TryGetValue(human, out Rig rig);
        // Also absorb native renders which skipped UpdateEachFrame, such as an Animator
        // culling transition. A new stock pose takes precedence over the stored rotation.
        rig?.Restore();
        // The movement layer owns water, grounding and jetpack/ladder checks,
        // including the replicated mode and ground probe for remote bodies.
        var sample = WorldManager.CurrentWorldId == TidePlugin.WorldId && GameManager.GameState == GameState.Running &&
            human && !human.IsRagdoll && !human.Unconscious && !human.TargetLadder &&
            !(human.MovementController && human.MovementController.SideGrabLock) &&
            human.OrganBrain?.IsOnline != false && IsNearViewer(human) ? TideWaterMotion.ReadPose(human) : default;
        if (!(sample.Depth > .01f) || !float.IsFinite(sample.Depth) || !human.CharacterRotationY ||
            !human.Animator || !human.Animator.isActiveAndEnabled)
        {
            rig?.Stop();
            return;
        }

        Animator animator = human.Animator;
        Avatar avatar = animator.avatar;
        if (!avatar || !avatar.isValid || !animator.isHuman)
        {
            rig?.Stop();
            return;
        }
        if (rig == null || rig.Animator != animator || rig.Avatar != avatar)
        {
            rig = new Rig(animator, avatar);
            rigs[human] = rig;
        }

        // Replicas may be kinematic. Use the owner's network velocity instead
        // of differentiating noisy interpolated positions between packets.
        Vector3 velocity = human.HasAuthority && human.ActiveRigidbody
            ? human.ActiveRigidbody.velocity : human.LastPhysicsUpdate.Velocity;
        if (!sample.Grounded) velocity -= TideWaterMotion.SwimDrift(human);
        rig.Apply(human, human.CharacterRotationY.InverseTransformDirection(velocity), sample);
    }

    private static bool IsNearViewer(Human human)
    {
        if (human.IsLocalPlayer)
            return true;

        Camera camera = CameraController.CurrentCamera;
        return !human.IsOccluded && camera && camera.isActiveAndEnabled &&
            (human.Position - camera.transform.position).sqrMagnitude <= OtherSwimmerRange * OtherSwimmerRange;
    }

    private static bool CanStroke(Human human)
    {
        if (!CameraController.IsThirdPerson && (human.IsLocalPlayer ||
            CameraController.Instance && CameraController.Instance.TrackedEntity == human))
            return false;
        // A single tool can use both hands and the entire spine for precision IK.
        return human.LeftHandSlot?.IsNotEmpty() == false && human.RightHandSlot?.IsNotEmpty() == false &&
            !human.Animator.GetBool(MovementController.HasItemHash) &&
            !human.Animator.GetBool(MovementController.CastingHash) &&
            !human.Animator.GetBool(MovementController.ThrowingHash);
    }

    private void ResetSession()
    {
        foreach (Rig rig in rigs.Values)
            rig.Restore();
        rigs.Clear();
    }

    public void Dispose()
    {
        if (instance == this)
            instance = null;
        GameManager.OnGameStateChange -= ResetSession;
        ResetSession();
        patches.UnpatchSelf();
    }

    private sealed class Rig
    {
        internal readonly Animator Animator;
        internal readonly Avatar Avatar;
        private TideSwimStroke stroke;
        private BoneOffset hips, spine, neck;
        private readonly Limb leftArm, rightArm, leftLeg, rightLeg;

        internal Rig(Animator animator, Avatar avatar)
        {
            Animator = animator;
            Avatar = avatar;
            hips = new BoneOffset(animator.GetBoneTransform(HumanBodyBones.Hips));
            spine = new BoneOffset(animator.GetBoneTransform(HumanBodyBones.Spine));
            neck = new BoneOffset(animator.GetBoneTransform(HumanBodyBones.Neck) ??
                animator.GetBoneTransform(HumanBodyBones.Head));
            leftLeg = new Limb(animator, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot);
            rightLeg = new Limb(animator, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot);
            leftArm = new Limb(animator, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand);
            rightArm = new Limb(animator, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand);
        }

        internal void Stop() => stroke = default;

        internal void Apply(Human human, Vector3 velocity, TideWaterMotion.PoseSample sample)
        {
            stroke.Step(Time.timeAsDouble, human.ReferenceId, sample.Swim, velocity, CanStroke(human), sample.Wade);
            Transform facing = human.CharacterRotationY;
            // Use the native walk cycle as the clock. Lift only the swinging
            // boot, leaving the planted foot, camera and tool IK untouched.
            if (stroke.Wade > 0f && leftLeg.Foot && rightLeg.Foot)
            {
                float height = leftLeg.Foot.position.y - rightLeg.Foot.position.y;
                float lift = Mathf.InverseLerp(.006f, .115f, Mathf.Abs(height));
                (height > 0f ? leftLeg : rightLeg).Wade(facing.right, lift * stroke.Wade);
            }
            if (stroke.Weight <= 0f) return;
            // Keep the kick within hip range when a tool or camera holds the
            // torso upright. Otherwise the legs trail the leaning body.
            float legLean = Mathf.Min(stroke.Lean, 12f);
            if (stroke.Arms > 0f)
            {
                // Only rotate the visual skeleton. A custom avatar can mount
                // the camera under the hips, in which case leave its trunk alone.
                if (hips.Bone && spine.Bone && neck.Bone && hips.Bone != Animator.transform &&
                    (!human.CameraRig || !human.CameraRig.IsChildOf(hips.Bone)))
                {
                    Quaternion look = neck.Bone.rotation;
                    Quaternion lean = Quaternion.AngleAxis(stroke.Bank * stroke.Arms, facing.forward) *
                        Quaternion.AngleAxis(stroke.Lean * stroke.Arms, facing.right);
                    hips.Set(lean * hips.Bone.rotation);
                    spine.Set(Quaternion.AngleAxis(stroke.Roll * stroke.Arms, lean * facing.up) * spine.Bone.rotation);
                    neck.Set(look);
                    legLean = Mathf.Lerp(legLean, stroke.Lean, stroke.Arms);
                }
                stroke.Arm(-1f, out Vector3 upper, out Vector3 forearm, out float wrist);
                leftArm.Apply(facing, upper, forearm, wrist, stroke.Arms);
                stroke.Arm(1f, out upper, out forearm, out wrist);
                rightArm.Apply(facing, upper, forearm, wrist, stroke.Arms);
            }
            stroke.Leg(-1f, legLean, out Vector3 thigh, out Vector3 shin, out float boot);
            leftLeg.Apply(facing, thigh, shin, boot, stroke.Weight);
            stroke.Leg(1f, legLean, out thigh, out shin, out boot);
            rightLeg.Apply(facing, thigh, shin, boot, stroke.Weight);
        }

        internal void Restore()
        {
            hips.Restore();
            spine.Restore();
            neck.Restore();
            leftArm.Restore();
            rightArm.Restore();
            leftLeg.Restore();
            rightLeg.Restore();
        }
    }

    private sealed class Limb
    {
        private BoneOffset upper, lower, end;
        internal Transform Foot => end.Bone;

        internal Limb(Animator animator, HumanBodyBones proximal, HumanBodyBones middle, HumanBodyBones distal)
        {
            upper = new BoneOffset(animator.GetBoneTransform(proximal));
            lower = new BoneOffset(animator.GetBoneTransform(middle));
            end = new BoneOffset(animator.GetBoneTransform(distal));
        }

        internal void Wade(Vector3 axis, float lift)
        {
            if (lift <= 0f || !upper.Bone || !lower.Bone || !end.Bone) return;
            // Equal and opposite leg swings increase knee clearance without
            // pointing the toe downward or shortening the trailing stride.
            Quaternion foot = end.Bone.rotation;
            upper.Set(Quaternion.AngleAxis(-17f * lift, axis) * upper.Bone.rotation);
            lower.Set(Quaternion.AngleAxis(34f * lift, axis) * lower.Bone.rotation);
            end.Set(foot);
        }

        internal void Apply(Transform facing, Vector3 first, Vector3 second, float bend, float weight)
        {
            if (!upper.Bone || !lower.Bone || !end.Bone)
                return;
            // Swing each live segment into place after its parent. This keeps
            // rig lengths and native twist regardless of the stock jump pose.
            upper.Aim(lower.Bone, facing.TransformDirection(first), weight);
            lower.Aim(end.Bone, facing.TransformDirection(second), weight);
            end.Set(Quaternion.AngleAxis(bend * weight, facing.right) * end.Bone.rotation);
        }

        internal void Restore()
        {
            upper.Restore();
            lower.Restore();
            end.Restore();
        }
    }

    private struct BoneOffset
    {
        internal readonly Transform Bone;
        private Quaternion original;
        private Quaternion applied;
        private bool pending;

        internal BoneOffset(Transform bone) => Bone = bone;

        internal void Aim(Transform child, Vector3 target, float weight)
        {
            Vector3 direction = child.position - Bone.position;
            if (!(direction.sqrMagnitude > 0.000001f))
                return;
            Quaternion swing = Quaternion.FromToRotation(direction, target);
            Set(Quaternion.Slerp(Quaternion.identity, swing, weight) * Bone.rotation);
        }

        internal void Set(Quaternion rotation)
        {
            // Both layers can touch a leg during the wade/swim transition.
            if (!pending) original = Bone.localRotation;
            Bone.rotation = rotation;
            applied = Bone.localRotation;
            pending = true;
        }

        internal void Restore()
        {
            if (!pending)
                return;

            if (Bone && Bone.localRotation.Equals(applied))
                Bone.localRotation = original;
            pending = false;
        }
    }
}
