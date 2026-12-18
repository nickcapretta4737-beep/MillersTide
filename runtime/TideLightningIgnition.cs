using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using UnityEngine;

namespace MillersTide;

internal static class TideLightningIgnition
{
    private const float AirSampleClearance = 0.12f;
    private static readonly MoleEnergy SparkEnergy = new(500d);

    internal static void TryIgnite(Thing hit, Vector3 point, Vector3 normal)
    {
        GridController world = GridController.World;
        if (!GameManager.RunSimulation || NetworkManager.IsClient || WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            world?.RoomController == null || !hit || hit.IsCursor || hit.IsBeingDestroyed || hit.IsBroken ||
            hit.GridController != world || hit is DynamicThing { ParentSlot: not null } ||
            !float.IsFinite(point.sqrMagnitude) || !float.IsFinite(normal.sqrMagnitude) ||
            normal.sqrMagnitude < 0.01f || !TideGroundLightning.IsStormAt(point.y))
            return;

        // Sample on the exposed side of the impact, so a strike cannot spark air behind a sealed wall or roof.
        Vector3 air = point + normal.normalized * AirSampleClearance;
        var grid = new WorldGrid(air);
        if (RoomController.IsRoomValid(world.RoomController.GetRoom(grid)) || Cell.IsInCrewModule(grid, out _))
            return;
        var controller = AtmosphericsController.World;
        if (controller == null)
            return;
        var local = controller.GetAtmosphereLocal(grid, allowCrewModules: false);
        if (local is { BeingDestroyed: true } || AtmosphereHelper.IsSubmerged(air, local, onlyWhenLiquidRendered: false))
            return;

        var ambient = local ?? controller.SampleGlobalAtmosphere(grid);
        if (ambient == null || ambient.BeingDestroyed || ambient.Suppressed > 0)
            return;

        if (hit.IsBurnable && !hit.IsBurning && !hit.Indestructable && hit.BurnTime > 0f &&
            hit.DamageState is { Indestructable: false, Defend: false } &&
            ambient.GasMixture.Oxygen.Quantity > hit.FireConsumeMoleAmount)
        {
            hit.IsBurning = true;
            hit.OnFireStart();
        }

        // Use the native mounted igniter's strength. Combustion still follows the stock gas and fire rules.
        if (local is { Mode: AtmosphereHelper.AtmosphereMode.World, Inflamed: false } && CanSpark(local))
            controller.IgniteAtmosphere(grid, SparkEnergy);
    }

    private static bool CanSpark(Atmosphere atmosphere)
    {
        MoleQuantity minimum = Chemistry.MINIMUM_QUANTITY_MOLES;
        return atmosphere.GasMixture.TotalHypergolics >= minimum ||
            (atmosphere.GasMixture.TotalFuel >= minimum && atmosphere.GasMixture.TotalOxidiser >= minimum);
    }
}
