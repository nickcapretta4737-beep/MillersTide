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
    private const double StrokeCyclesPerSecond = 1.6d;
    private static TideSwimPose instance;
    private readonly Harmony patches = new(TidePlugin.ModId + ".swimpose");
    private readonly Func<Human, float> getWeight;
    private readonly Dictionary<Human, Rig> rigs = new();

    internal TideSwimPose(Func<Human, float> getWeight)
    {
        this.getWeight = getWeight ?? throw new ArgumentNullException(nameof(getWeight));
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
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId || GameManager.GameState != GameState.Running ||
            !human || human.IsRagdoll || !IsNearViewer(human))
            return;

        float weight = getWeight(human);
        if (!(weight > 0.001f) || !float.IsFinite(weight))
            return;

        Animator animator = human.Animator;
        if (!animator || !animator.isActiveAndEnabled || !human.CharacterRotationY)
            return;

        Avatar avatar = animator.avatar;
        if (!avatar || !avatar.isValid || !animator.isHuman)
            return;
        if (rig == null || rig.Animator != animator || rig.Avatar != avatar)
        {
            rig = new Rig(animator, avatar);
            rigs[human] = rig;
        }

        double cycle = Time.timeAsDouble * StrokeCyclesPerSecond + (human.ReferenceId & 63L) / 64d;
        float phase = (float)(cycle % 1d) * (2f * Mathf.PI);
        rig.Apply(human.CharacterRotationY.right, phase, Mathf.Min(weight, 1f));
    }

    private static bool IsNearViewer(Human human)
    {
        if (human.IsLocalPlayer)
            return true;

        Camera camera = CameraController.CurrentCamera;
        return !human.IsOccluded && camera && camera.isActiveAndEnabled &&
            (human.Position - camera.transform.position).sqrMagnitude <= OtherSwimmerRange * OtherSwimmerRange;
    }

    internal static Vector3 KickAngles(float phase, float weight)
    {
        // Hips lead each flutter kick, followed by knee bend and a smaller ankle stroke.
        float kick = Mathf.Sin(phase);
        float kneeFlex = Mathf.Max(0f, Mathf.Sin(phase + 0.83f));
        float ankleFlex = Mathf.Sin(phase - 0.57f);
        return new Vector3(-10f - 22f * kick, 10f + 25f * kneeFlex, -5f - 10f * ankleFlex) * weight;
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
        private readonly Leg left;
        private readonly Leg right;

        internal Rig(Animator animator, Avatar avatar)
        {
            Animator = animator;
            Avatar = avatar;
            left = new Leg(animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg),
                animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg), animator.GetBoneTransform(HumanBodyBones.LeftFoot));
            right = new Leg(animator.GetBoneTransform(HumanBodyBones.RightUpperLeg),
                animator.GetBoneTransform(HumanBodyBones.RightLowerLeg), animator.GetBoneTransform(HumanBodyBones.RightFoot));
        }

        internal void Apply(Vector3 axis, float phase, float weight)
        {
            left.Apply(axis, KickAngles(phase, weight));
            right.Apply(axis, KickAngles(phase + Mathf.PI, weight));
        }

        internal void Restore()
        {
            left.Restore();
            right.Restore();
        }
    }

    private sealed class Leg
    {
        private BoneOffset hip;
        private BoneOffset knee;
        private BoneOffset foot;

        internal Leg(Transform hip, Transform knee, Transform foot)
        {
            this.hip = new BoneOffset(hip);
            this.knee = new BoneOffset(knee);
            this.foot = new BoneOffset(foot);
        }

        internal void Apply(Vector3 axis, Vector3 angles)
        {
            hip.Apply(axis, angles.x);
            knee.Apply(axis, angles.y);
            foot.Apply(axis, angles.z);
        }

        internal void Restore()
        {
            hip.Restore();
            knee.Restore();
            foot.Restore();
        }
    }

    private struct BoneOffset
    {
        private readonly Transform bone;
        private Quaternion original;
        private Quaternion applied;
        private bool pending;

        internal BoneOffset(Transform bone) => this.bone = bone;

        internal void Apply(Vector3 axis, float degrees)
        {
            if (!bone)
                return;

            original = bone.localRotation;
            bone.rotation = Quaternion.AngleAxis(degrees, axis) * bone.rotation;
            applied = bone.localRotation;
            pending = true;
        }

        internal void Restore()
        {
            if (!pending)
                return;

            if (bone && bone.localRotation.Equals(applied))
                bone.localRotation = original;
            pending = false;
        }
    }
}
