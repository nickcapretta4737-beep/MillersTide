using Assets.Scripts;
using Assets.Scripts.Objects.Entities;
using MillersTide;
using UnityEngine;
using static UnityEngine.HumanBodyBones;
using V = System.Numerics.Vector3;

static void Check(bool result, string message)
{
    if (!result) throw new Exception(message);
    Console.WriteLine("PASS " + message);
}

static TideSwimStroke Advance(Vector3 velocity, int hz = 60)
{
    TideSwimStroke stroke = default;
    for (int i = 0; i <= hz * 2; i++)
        stroke.Step(i / (double)hz, 17, 1f, velocity, true);
    return stroke;
}
var forward = new Vector3(0, 0, 1.8f);
var idle = Advance(new(0, 1.47f, 0));
var swim = Advance(forward);
var reverse = Advance(new(0, 0, -1.8f));
Check(idle.Effort == 0f && swim.Effort > .99f && idle.Lean < 10f && swim.Lean > 40f && reverse.Lean < 0f,
    "passive buoyancy treads, forward swimmers lean and backpedalling reverses the lean");
Check(Advance(new(1.8f, 0, 0)).Bank < -14f && Advance(new(-1.8f, 0, 0)).Bank > 14f &&
    Advance(new(0, -3, 0)).Lean > Advance(new(0, 4, 0)).Lean, "lateral banks and depth changes follow movement");
Check(Math.Abs(Advance(forward, 30).Roll - Advance(forward, 144).Roll) < .1f &&
    Advance(new(0, 0, float.NaN)).Effort == 0f, "cadence is frame-rate independent and rejects malformed velocity");

// Sample one full cycle, including its wrap. Check both direction paths, joint
// limits, opposite reaches, two kicks per leg, and smooth speed changes.
int beats = 0;
float previous = 0f, minReach = 1f, maxReach = -1f, largestStep = 0f;
Vector3 lastHand = default;
bool safe = true;
for (int i = 0; i <= 240; i++)
{
    swim.Step(2d + i / (240d * .86d), 17, 1f, forward, true);
    swim.Arm(-1, out var arm, out var hand, out _);
    swim.Arm(1, out var other, out _, out _);
    swim.Leg(-1, swim.Lean, out var thigh, out var shin, out float ankle);
    swim.Leg(1, swim.Lean, out var opposite, out _, out _);
    float delta = thigh.z - opposite.z;
    if (i > 0 && previous < 0 && delta >= 0) beats++;
    previous = delta;
    float reach = arm.z - other.z;
    minReach = Math.Min(minReach, reach);
    maxReach = Math.Max(maxReach, reach);
    if (i > 0) largestStep = Math.Max(largestStep, V.Distance(V.Normalize(lastHand), V.Normalize(hand)));
    lastHand = hand;
    safe &= arm.x < 0 && other.x > 0 && V.Dot(V.Normalize(arm), V.Normalize(hand)) > 0 &&
        V.Dot(V.Normalize(thigh), V.Normalize(shin)) > .8f && ankle is >= 17f and <= 33f;
}
Check(safe && beats == 2 && minReach < -1.7f && maxReach > 1.7f && largestStep < .1f,
    "smooth reach, catch, pull and recovery with four alternating kicks and bounded joint flex");
swim.Step(2d + 1d / .86d + 1d / 60d, 17, 1f, new(0, 0, -1.8f), true);
Check(swim.Lean > 30f && swim.Effort > .7f, "reversing never flips the pose in a single frame");

GameManager.IsBatchMode = true;
using (var server = new TideSwimPose())
    Check(HarmonyLib.Harmony.Hooks.Count == 0, "no server animation hooks");
GameManager.IsBatchMode = false;
using var pose = new TideSwimPose();
var local = new Human { IsLocalPlayer = true, HasAuthority = true };
var rig = local.Animator;
Transform Bone(HumanBodyBones id) => rig.GetBoneTransform(id);
Quaternion[] Snapshot() => rig.Bones.Select(b => b.localRotation).ToArray();
void Run(Human h, int frames = 1)
{
    for (int i = 0; i < frames; i++)
    {
        h.UpdateEachFrame();
        Time.timeAsDouble += 1d / 60d;
        h.LateUpdate();
    }
}
rig.transform.rotation = Quaternion.AngleAxis(90f, V.UnitY);
Bone(LeftUpperArm).localRotation = Quaternion.AngleAxis(31, V.UnitZ);
Bone(LeftLowerLeg).localRotation = Quaternion.AngleAxis(36, V.UnitX);
Bone(Head).localRotation = Quaternion.AngleAxis(12, V.UnitX);
var native = Snapshot();
var look = Bone(Head).forward;
local.ActiveRigidbody.velocity = new(1.8f, 0, 0);
bool LegsOnly() => Snapshot().Take((int)LeftUpperLeg).SequenceEqual(native.Take((int)LeftUpperLeg)) &&
    Bone(LeftUpperLeg).localRotation != Quaternion.identity;
Run(local, 90);
Check(LegsOnly(), "first person keeps camera, native IK, hands and head untouched");
local.Grounded = local.RightHandSlot.Full = true;
local.UpdateEachFrame();
float nativeBootY = Bone(LeftFoot).position.y;
Vector3 planted = Bone(RightFoot).position;
var bootAim = Bone(LeftFoot).forward;
Run(local, 60);
Check(LegsOnly() && Bone(LeftFoot).position.y > nativeBootY + .02f &&
    Bone(RightFoot).position == planted && (Bone(LeftFoot).forward - bootAim).magnitude < .0001f,
    "wading raises the swinging knee while the planted foot, boot aim and first-person tool pose stay fixed");
local.UpdateEachFrame();
Check(Snapshot().SequenceEqual(native), "wading offsets restore before the next native step");
local.Grounded = false;
Run(local);
var transition = Snapshot();
for (int i = 0; i < 120; i++) local.LateUpdate();
Check(Snapshot().SequenceEqual(transition), "overlapping wading and swimming poses do not accumulate");
local.UpdateEachFrame();
Check(Snapshot().SequenceEqual(native), "transition restores the original walking rig");
local.Grounded = true;
local.ActiveRigidbody.velocity = default;
local.Drift = forward;
Run(local, 120);
Check(Snapshot().SequenceEqual(native), "a current flowing past planted boots cannot animate a step");
local.Grounded = local.RightHandSlot.Full = false;
local.Drift = default;
local.ActiveRigidbody.velocity = new(1.8f, 0, 0);
Run(local, 60);
CameraController.IsThirdPerson = true;
Run(local);
Check(Bone(Hips).up.x is > 0f and < .1f, "camera switch eases into the third-person stroke");
Run(local, 90);
Check(Bone(Hips).up.x > .67f && (Bone(Head).forward - look).magnitude < .00001f &&
    Math.Abs((Bone(LeftHand).position - Bone(LeftLowerArm).position).magnitude - .32f) < .0001f,
    "yaw-relative torso lean preserves native head aim and limb length");
float largestMove = 0f;
foreach (var speed in new[] { 1.8f, -1.8f, 0f, 1.8f })
{
    local.ActiveRigidbody.velocity = new(speed, 0, 0);
    for (int i = 0; i < 90; i++)
    {
        var before = Bone(LeftHand).position;
        Run(local);
        largestMove = Math.Max(largestMove, (Bone(LeftHand).position - before).magnitude);
    }
}
Check(largestMove < .14f, $"the wrist path is continuous through two reversals ({largestMove:F3} m maximum at 60 Hz)");
var drawn = Snapshot();
for (int i = 0; i < 450; i++) local.LateUpdate();
Check(Snapshot().SequenceEqual(drawn), "repeated draws with no native update cannot accumulate offsets");
local.UpdateEachFrame();
Check(Snapshot().SequenceEqual(native), "exact native rotations restored before foley and animation");
local.LeftHandSlot.Full = true;
Run(local);
Check(LegsOnly(), "held tools immediately regain both hands and the torso");
local.LeftHandSlot.Full = false;
foreach (var (action, name) in new[] { (MovementController.ThrowingHash, "throwing"),
    (MovementController.CastingHash, "casting"), (MovementController.HasItemHash, "equipping") })
{
    rig.Action = action;
    Run(local);
    Check(LegsOnly(), "native hand animation protected while " + name);
}
rig.Action = 0;
local.Drift = local.ActiveRigidbody.velocity;
Run(local, 90);
Check(Bone(Hips).up.x is > .09f and < .12f, "floating with the current returns to a quiet tread");
local.CameraRig = new Transform(Bone(Head));
Run(local);
Check(Bone(Hips).localRotation == Quaternion.identity && Bone(Spine).localRotation == Quaternion.identity,
    "a camera mounted on the skeleton never inherits lean or shoulder roll");
local.CameraRig = new Transform();
bool restored = true;
foreach (var toggle in new Action<bool>[] { on => local.IsRagdoll = on, on => local.TargetLadder = on,
    on => local.MovementController.SideGrabLock = on, on => local.Weight = on ? 0 : 1, on => rig.isHuman = !on,
    on => local.Unconscious = on, on => WorldManager.CurrentWorldId = on ? "Earth" : TidePlugin.WorldId })
{
    Run(local, 20);
    toggle(true);
    local.LateUpdate();
    restored &= Snapshot().SequenceEqual(native);
    toggle(false);
}
Check(restored, "ground/dry, ladder, grab, ragdoll, incapacitation, invalid rig and world changes restore all bones");
Run(local);
var external = Quaternion.AngleAxis(22, V.UnitZ);
Bone(LeftLowerLeg).localRotation = external;
local.UpdateEachFrame();
native[(int)LeftLowerLeg] = external;
Check(Snapshot().SequenceEqual(native), "native or external replacement wins over cached rotations");

var remote = new Human { Position = new(10, 0, 0), ReferenceId = 39 };
remote.LastPhysicsUpdate.Velocity = forward;
var pelvis = remote.Animator.GetBoneTransform(Hips);
Run(remote, 90);
Check(pelvis.up.z > .67f, "nearby replica follows its network velocity even with a stationary rigidbody");
remote.IsOccluded = true;
remote.LateUpdate();
Check(pelvis.localRotation == Quaternion.identity, "occluded swimmers release the animation layer");
remote.IsOccluded = false;
Run(remote);
remote.Position = new(40, 0, 0);
remote.LateUpdate();
Check(pelvis.localRotation == Quaternion.identity, "leaving range restores the remote rig");
remote.Position = default;
Run(remote);
remote.Animator = new Animator();
remote.Animator.Bones[(int)Neck] = null;
remote.Animator.Bones[(int)LeftLowerArm] = null;
Run(remote, 90);
Check(pelvis.localRotation == Quaternion.identity && remote.Animator.GetBoneTransform(LeftUpperArm).localRotation == Quaternion.identity &&
    remote.Animator.GetBoneTransform(RightUpperArm).localRotation != Quaternion.identity &&
    (remote.Animator.GetBoneTransform(Head).forward - new Vector3(0, 0, 1)).magnitude < .00001f,
    "rig replacement restores the old avatar, skips a missing arm chain and falls back to the head");
pelvis = remote.Animator.GetBoneTransform(Hips);
remote.OnDestroy();
Check(pelvis.localRotation == Quaternion.identity, "destruction releases owned rotations");
Run(local);
GameManager.NotifyGameStateChange();
Check(Snapshot().SequenceEqual(native), "session reset restores the full pose");
