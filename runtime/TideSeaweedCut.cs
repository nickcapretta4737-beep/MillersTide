using System;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Inventory;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.UI;
using CharacterCustomisation;
using UnityEngine;

namespace MillersTide;

internal static class TideSeaweedCut
{
    internal const float Reach = 3.7f;
    private static readonly RaycastHit[] hits = new RaycastHit[24];

    private static bool IsCutter(Slot hand) =>
        hand?.Get() is WireCutter tool && tool && !tool.IsBeingDestroyed && !tool.IsBroken;

    internal static bool HasCutters(Human player)
    {
        if (!player || player.IsBeingDestroyed || player.State != EntityState.Alive)
            return false;
        if (player.IsLocalPlayer)
            return !GameManager.IsBatchMode && InventoryManager.Instance && InventoryManager.ParentHuman == player &&
                IsCutter(InventoryManager.ActiveHandSlot);

        // The owner sends the active slot index with movement. Verify the actual
        // item in that slot on the server, even when no character rig is rendered.
        int active = player.LastAnimationUpdate.ActiveHandInt;
        Slot left = player.LeftHandSlot, right = player.RightHandSlot;
        return left?.SlotIndex == active && IsCutter(left) || right?.SlotIndex == active && IsCutter(right);
    }

    internal static bool Pressed() => CanUseTool() && KeyManager.GetButtonDown(KeyMap.PrimaryAction);

    internal static bool CanUseTool() =>
        !GameManager.IsBatchMode && GameManager.GameState == GameState.Running && !WorldManager.IsGamePaused &&
        InventoryManager.Instance && InventoryManager.EnablePlayerKeys && InventoryManager.AllowMouseControl &&
        KeyManager.InputState == KeyInputState.Game && !Cursor.visible && !InputWindowBase.IsInputWindow &&
        !CharacterCustomisationManager.IsSceneLoaded && !Stationpedia.IsOpenAndLocked &&
        !InventoryManager.Instance.InGameMenuOpen && InventoryManager.CurrentMode == InventoryManager.Mode.Normal &&
        InventoryManager.Instance.ActionCoroutine == null;

    // The local aim prompt also uses this before a player equips cutters.
    internal static bool CanReach(Human player, Vector3 surface)
    {
        GridController world = GridController.World;
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId || GameManager.GameState != GameState.Running ||
            WorldManager.IsGamePaused || !player || player.State != EntityState.Alive || player.IsBeingDestroyed ||
            (!player.IsLocalPlayer && player.OrganBrain?.IsOnline != true) || player.ParentSlot != null ||
            world?.RoomController == null || player.GridController != world)
            return false;

        Vector3 origin = player.CenterPosition;
        Vector3 delta = surface - origin;
        float distance = delta.magnitude;
        if (!float.IsFinite(distance) || distance > Reach)
            return false;
        var cell = new WorldGrid(origin);
        if (RoomController.IsRoomValid(world.RoomController.GetRoom(cell)) ||
            Cell.IsInCrewModule(cell, out var cabin) && !cabin.IsOpen)
            return false;
        if (distance < 0.01f)
            return true;

        int count = Physics.RaycastNonAlloc(origin, delta / distance, hits, distance,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        bool blocked = count == hits.Length;
        for (int i = 0; i < count && !blocked; i++)
        {
            Collider collider = hits[i].collider;
            blocked = collider && (collider.gameObject.layer == (int)Layers.Terrain ||
                Thing.TryFind(collider, out Thing owner) && owner is Structure && owner &&
                !owner.IsCursor && !owner.IsBeingDestroyed);
        }
        Array.Clear(hits, 0, count);
        return !blocked;
    }

    internal static bool Give(Human player, Vector3 surface, int quantity)
    {
        if (!GameManager.RunSimulation || quantity <= 0 || !HasCutters(player) || !CanReach(player, surface))
            return false;

        Stackable item = null;
        try
        {
            var prefab = Prefab.Find<Stackable>("ItemCropHay");
            if (!prefab || prefab.MaxQuantity < quantity)
                throw new InvalidOperationException("Switchgrass cannot hold the harvest quantity.");
            Vector3 drop = Vector3.MoveTowards(player.CenterPosition, surface, 0.75f);
            item = OnServer.Create<Stackable>(prefab, drop, Quaternion.identity);
            if (!item || item.ReferenceId <= 0 || item.IsBeingDestroyed)
                throw new InvalidOperationException("The switchgrass stack did not register.");
            item.SetQuantity(quantity);
            if (item.Quantity != quantity)
                throw new InvalidOperationException("The switchgrass stack was incomplete.");
            return true;
        }
        catch (Exception error)
        {
            if (item && !item.IsBeingDestroyed)
                OnServer.Destroy(item);
            Debug.LogWarning($"Miller's Tide could not harvest seaweed. {error.Message}");
            return false;
        }
    }
}
