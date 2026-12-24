using System;
using Assets.Scripts;
using Assets.Scripts.Inventory;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;
using static MillersTide.TideLightningRodBuildable;

namespace MillersTide;

internal sealed partial class TideWinterIce
{
    internal const string ItemName = "ItemMillerTideSeaIce";
    private readonly Harmony itemPatches = new(TidePlugin.ModId + ".winterice.item");

    private void InstallItem()
    {
        try
        {
            itemPatches.Patch(AccessTools.DeclaredMethod(typeof(Thing), nameof(Thing.Awake)),
                prefix: new HarmonyMethod(typeof(TideWinterIce), nameof(PrepareClone)));
            Prefab.OnPrefabsLoaded += OnPrefabsLoaded;
            if (Prefab.Character && Prefab.PrefabsGameObject && Prefab.Character == Prefab.Find<Thing>("Character"))
                Register(true);
        }
        catch
        {
            UninstallItem();
            throw;
        }
    }

    private void UninstallItem()
    {
        Prefab.OnPrefabsLoaded -= OnPrefabsLoaded;
        itemPatches.UnpatchSelf();
    }

    private static void PrepareClone(Thing __instance)
    {
        if (__instance is Ice && __instance.PrefabName == ItemName) ClearRenderers(__instance);
    }

    private static void OnPrefabsLoaded() => Register(false);

    internal static void Register(bool late)
    {
        if (Prefab.Find<Thing>(ItemName)) return;
        Ice ice = null;
        try
        {
            // A dedicated stock Ice clone preserves its ingredients on split,
            // reload and join. Mining belts merge by hash, so harvested sea
            // ice can never dilute orbital ice or ordinary water ice.
            ice = Object.Instantiate(FindSource<Ice>("ItemIce"), Prefab.PrefabsGameObject.transform);
            SetIdentity(ice, ItemName);
            Configure(ice);
            ice.OnPrefabLoad();
            Publish(ice);
            if (late) ice.OnAllPrefabsLoaded();
            if (Prefab.Find<Ice>(ItemName) != ice)
                throw new InvalidOperationException("Sea ice prefab lookup failed.");
        }
        catch (Exception e)
        {
            if (ice && !Prefab.AllPrefabs.Contains(ice)) Object.Destroy(ice.gameObject);
            Debug.LogError($"Miller's Tide could not register sea ice. {e}");
        }
    }

    internal static Tool ActiveTool(Human player, bool floor = false)
    {
        if (!player || player.IsBeingDestroyed || player.IsDead) return null;
        Slot hand;
        if (player.IsLocalPlayer)
        {
            if (GameManager.IsBatchMode || !InventoryManager.Instance ||
                InventoryManager.ParentHuman != player || (!floor && CursorManager.CursorThing)) return null;
            hand = InventoryManager.ActiveHandSlot;
        }
        else
        {
            int slot = player.LastAnimationUpdate.ActiveHandInt;
            hand = player.LeftHandSlot?.SlotIndex == slot ? player.LeftHandSlot :
                player.RightHandSlot?.SlotIndex == slot ? player.RightHandSlot : null;
        }
        if (hand?.Get() is not Tool tool || !tool || tool.IsBeingDestroyed || tool.IsBroken ||
            tool is not (MiningDrill or Pickaxe) || !((IMiningTool)tool).IsAvailable()) return null;
        if (tool is MiningDrill drill && (!drill.Battery || drill.Battery.PowerStored < drill.BasePowerUsage))
            return null;
        return tool;
    }

    private static bool Ready(Human player) => ActiveTool(player);

    private static bool Give(Human player, Vector3 point)
    {
        var tool = ActiveTool(player);
        var prefab = Prefab.Find<Ice>(ItemName);
        if (!tool || !prefab || prefab.MaxQuantity < Yield) return false;
        var drop = Vector3.MoveTowards(player.CenterPosition, point, .75f);
        Ice ice = null;
        try
        {
            ice = OnServer.Create<Ice>(prefab, drop, Quaternion.identity);
            if (!ice || ice.IsBeingDestroyed || ice.ReferenceId <= 0)
                throw new InvalidOperationException("Sea ice failed to register.");
            ice.SetQuantity(Yield);
            if (ice.Quantity != Yield || tool is MiningDrill drill && !drill.OnUseItem(1f, ice))
            {
                OnServer.Destroy(ice);
                return false;
            }
        }
        catch
        {
            if (ice && !ice.IsBeingDestroyed) OnServer.Destroy(ice);
            throw;
        }

        // Mining callbacks can merge into a belt and destroy the source stack.
        // Once delivered, never roll back the daily bit on a listener failure.
        try
        {
            tool.OnMinedOre(ice);
            Thing.OnMinedOreInvoke(ice);
            Thing.OnMinedOreAmountInvoke(ice, Yield);
        }
        catch (Exception e) { Debug.LogWarning($"Miller's Tide delivered sea ice but a mining callback failed. {e}"); }
        return true;
    }
}
