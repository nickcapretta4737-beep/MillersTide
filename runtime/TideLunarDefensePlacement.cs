using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using UnityEngine;

namespace MillersTide;

internal sealed partial class TideLunarDefense
{
    private static bool OnMoon(Vector3 position)
    {
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId || !float.IsFinite(position.sqrMagnitude) ||
            !TideLunarSite.Contains(position)) return false;
        // The outer flight buffer is for gravity and the HUD, not construction.
        Vector3 delta = position - TideLunarSite.Center;
        return delta.x * delta.x + delta.z * delta.z <= TideLunarSite.Radius * TideLunarSite.Radius;
    }

    // Reject only this device. On the moon the native collision, support
    // and wiring checks still decide whether the preview can turn green.
    internal static bool Preview(Device __instance, ref CanConstructInfo __result)
    {
        if (__instance.PrefabName != StructureName || OnMoon(__instance.ThingTransform.position)) return true;
        __result = CanConstructInfo.InvalidPlacement("The Lunar Defense Laser can only be built on the moon.");
        return false;
    }

    // Both kit overloads end at the quantity overload. Block before OnUseItem
    // so a rejected action cannot consume a kit, even in multiplayer.
    internal static bool UseKit(MultiConstructor __instance, Grid3 __0) =>
        __instance.PrefabName != KitName || OnMoon(__0.ToVector3());

    internal static bool Spawn(CreateStructureInstance __0) =>
        __0.Prefab.PrefabName != StructureName ||
        (__0.GridController == GridController.World && __0.GridController != null && OnMoon(__0.WorldPosition));

    // ConstructionCreationMessage.Process calls OnServer.Create directly and
    // bypasses SpawnConstruct. Check both coordinates before the native create.
    internal static bool Receive(ConstructionCreationMessage __instance)
    {
        if (__instance.PrefabHash != Animator.StringToHash(StructureName)) return true;
        Vector3 gridPosition = __instance.LocalGrid.ToVector3();
        return OnMoon(gridPosition) && OnMoon(__instance.WorldPosition) &&
               (__instance.WorldPosition - gridPosition).sqrMagnitude < .0001f;
    }
}
