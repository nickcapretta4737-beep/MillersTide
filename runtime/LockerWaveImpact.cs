using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;

namespace MillersTide;

internal sealed partial class WaveImpact
{
    private readonly HashSet<long> _lockerDropIds = new();

    private void DestroyWaveDevice(Structure device)
    {
        if (TideWaveDevices.IsLocker(device) && !TrySpillLocker(device))
            return;
        OnServer.Destroy(device);
    }

    private bool TrySpillLocker(Structure locker)
    {
        if (TideDiveRuins.IsSiteLocker(locker) || locker.Slots == null)
            return false;

        // Only release direct children. A packed box or suit keeps its own slots.
        foreach (Slot slot in locker.Slots)
        {
            if (slot == null)
                return false;
            DynamicThing item = slot.Get();
            if (!item)
                continue;
            // A player may have taken the item since the sweep selected this locker.
            if (slot.Parent != locker || item.ParentSlot != slot || item.IsBeingDestroyed ||
                item is Entity || item.ReferenceId <= 0)
                return false;

            OnServer.MoveToWorld(item, 0f);
            if (item.ParentSlot != null || item.ThingTransform.IsChildOf(locker.ThingTransform))
                return false;
            _lockerDropIds.Add(item.ReferenceId);
        }

        // Inventory callbacks may have refilled a slot or refused a move.
        foreach (Slot slot in locker.Slots)
            if (slot == null || slot.Get())
                return false;
        locker.DestroyChildrenOnDead = false;
        return true;
    }
}
