using System;
using Assets.Scripts.Inventory;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Util;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

internal static class TideRodPlacement
{
    private static readonly Quaternion[] Poses = CreatePoses();
    private static readonly int RotateSound = Animator.StringToHash("RotateBlueprint");
    private static int lastFrame = -1;
    private static int lastCursor;
    private static Vector3 lastPosition;
    private static Quaternion lastRotation;

    internal static void Patch(Harmony patches)
    {
        // Only grid placement calls the two-argument overloads with an identity offset.
        var signature = new[] { typeof(ISmartRotatable), typeof(Quaternion) };
        void Hook(string name, string prefix)
        {
            var method = AccessTools.DeclaredMethod(typeof(SmartRotate), name, signature)
                ?? throw new MissingMethodException(typeof(SmartRotate).FullName, name);
            patches.Patch(method, prefix: new HarmonyMethod(typeof(TideRodPlacement), prefix));
        }
        Hook(nameof(SmartRotate.GetNext), nameof(Next));
        Hook(nameof(SmartRotate.GetPrevious), nameof(Previous));
    }

    private static bool Next(ISmartRotatable __0, Quaternion __1) => Cycle(__0, __1, 1);
    private static bool Previous(ISmartRotatable __0, Quaternion __1) => Cycle(__0, __1, -1);

    private static bool Cycle(ISmartRotatable target, Quaternion offset, int step)
    {
        if (target is not RadioscopicThermalGenerator rod || !rod || !rod.IsCursor ||
            rod.PrefabName != TideLightningRodBuildable.StructureName ||
            rod != InventoryManager.ConstructionCursor || offset != Quaternion.identity)
            return true;

        Transform pivot = rod.ThingTransform;
        int cursor = rod.GetInstanceID();
        bool sameCell = cursor == lastCursor && pivot.position == lastPosition;
        // Pressing C and scrolling on the same frame can dispatch both actions.
        if (sameCell && lastFrame == Time.frameCount)
            return false;

        Quaternion original = pivot.rotation;
        bool continuing = sameCell && original == lastRotation;
        var chosen = original;
        try
        {
            // Native smart rotation always picks the highest cable count. A
            // single matching cable would win every press, including its own turn.
            bool seekCable = !continuing && target.ConnectedCount() == 0;
            int index = ClosestPose(original);
            bool found = false;
            for (int i = 0; i < Poses.Length; i++)
            {
                index = (index + step + Poses.Length) % Poses.Length;
                pivot.rotation = Poses[index];
                if (!target.CanConstruct().CanConstruct)
                    continue;
                if (!found)
                {
                    chosen = Poses[index];
                    found = true;
                }
                if (!seekCable)
                    break;
                if (target.ConnectedCount() > 0)
                {
                    chosen = Poses[index];
                    break;
                }
            }
        }
        finally
        {
            // Never leave the preview on a trial rotation.
            pivot.rotation = chosen;
        }
        lastCursor = cursor;
        lastPosition = pivot.position;
        lastFrame = Time.frameCount;
        lastRotation = InventoryManager.CurrentRotation = chosen;
        UIAudioManager.Play(RotateSound);
        return false;
    }

    private static int ClosestPose(Quaternion rotation)
    {
        int nearest = 0;
        float best = -1f;
        for (int i = 0; i < Poses.Length; i++)
        {
            float score = Mathf.Abs(Quaternion.Dot(rotation, Poses[i]));
            if (score <= best) continue;
            nearest = i;
            best = score;
        }
        return nearest;
    }

    private static Quaternion[] CreatePoses()
    {
        var result = new Quaternion[24];
        int i = 0;
        // Four cable directions around each of the six possible mast directions.
        foreach (Vector3 axis in new[] { Vector3.up, Vector3.forward, Vector3.down, Vector3.back, Vector3.right, Vector3.left })
        {
            Vector3 forward = axis.y == 0f ? Vector3.down : Vector3.forward;
            for (int turn = 0; turn < 4; turn++)
            {
                result[i++] = Quaternion.LookRotation(forward, axis);
                forward = Vector3.Cross(axis, forward);
            }
        }
        return result;
    }
}
