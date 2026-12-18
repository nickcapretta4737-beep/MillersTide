using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;

namespace MillersTide;

internal static class TideLightningCharge
{
    internal static void Apply(Human player)
    {
        if (!GameManager.RunSimulation || NetworkManager.IsClient || WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            !player || player.IsDead || player.IsBeingDestroyed)
            return;

        var carried = new List<DynamicThing> { player };
        var batteries = new HashSet<BatteryCell>();
        for (int i = 0; i < carried.Count; i++)
        {
            DynamicThing item = carried[i];
            if (item.Slots == null)
                continue;

            Slot powerSlot = (item as IBatteryPowered)?.BatterySlot;
            foreach (Slot slot in item.Slots)
            {
                DynamicThing occupant = slot?.Get();
                if (!occupant || occupant.IsBeingDestroyed || occupant.ParentSlot != slot || slot.Parent != item)
                    continue;

                if (occupant is BatteryCell battery)
                {
                    // The robot's primary battery uses the uniform slot. A spare in a hand or bag is still cargo.
                    if (slot == powerSlot || (item == player && slot == player.UniformSlot) ||
                        (item is Tool && slot.Type == Slot.Class.Battery))
                        batteries.Add(battery);
                }
                else if (occupant is not Entity)
                {
                    carried.Add(occupant);
                }
            }
        }

        // Native charge events can run synchronously, so finish reading the inventory first.
        foreach (BatteryCell battery in batteries)
        {
            if (!battery || battery.IsBeingDestroyed)
                continue;

            float maximum = battery.GetPowerMaximum();
            if (float.IsFinite(maximum) && maximum > 0f && battery.PowerStored != maximum)
                battery.PowerStored = maximum;
        }
    }
}
