using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using UnityEngine;

namespace MillersTide;

internal static class TideStationHabitat
{
    private const double OxygenFraction = 0.21d;
    private static readonly PressurekPa pressure = new PressurekPa(105d);
    private static readonly TemperatureKelvin temperature = new TemperatureKelvin(293.15d);

    internal static bool TryCommission(int previousLayout)
    {
        var rooms = RoomController.World;
        var atmospheres = AtmosphericsController.World;
        if (!GameManager.RunSimulation || WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            rooms == null || atmospheres == null)
            return false;

        Room habitat = rooms.GetRoom(new Vector3(-51, 2003, 1));
        Room chamber = rooms.GetRoom(new Vector3(-37, 2003, 1));
        if (!RoomController.IsRoomValid(habitat) || !IsTwoCellChamber(rooms, chamber, new Vector3(-35, 2003, 1)) ||
            ReferenceEquals(habitat, chamber) || !ReferenceEquals(habitat, rooms.GetRoom(new Vector3(-51, 2009, 1))))
            return false;

        foreach (WorldGrid grid in habitat.Grids)
        {
            Vector3 position = grid.Value.ToVector3();
            if (position.x < -59 || position.x > -39 || position.z < -7 || position.z > 9 ||
                position.y < 2003 || position.y > 2011 || (position.y == 2007 && (position.x != -49 || position.z != 1)))
                return false;
        }

        if (!TryFill(habitat, atmospheres))
            return false;

        // A new station has a second sealed room at the original berth. A saved first ring owns its existing air.
        if (previousLayout < 2)
        {
            Room serviceBay = rooms.GetRoom(new Vector3(-21, 2003, 17));
            Room serviceAirlock = rooms.GetRoom(new Vector3(-21, 2003, 21));
            if (RoomController.IsRoomValid(serviceBay) && serviceBay.Grids.Count == 20 &&
                IsTwoCellChamber(rooms, serviceAirlock, new Vector3(-21, 2003, 23)) && !ReferenceEquals(serviceBay, serviceAirlock))
                TryFill(serviceBay, atmospheres);
        }
        return true;
    }

    private static bool IsTwoCellChamber(RoomController rooms, Room chamber, Vector3 end) =>
        RoomController.IsRoomValid(chamber) && chamber.Grids.Count == 2 && ReferenceEquals(chamber, rooms.GetRoom(end));

    private static bool TryFill(Room room, AtmosphericsController atmospheres)
    {
        var cabinCells = new List<Atmosphere>(room.Grids.Count);
        foreach (WorldGrid grid in room.Grids)
        {
            Atmosphere atmosphere = atmospheres.GetAtmosphereLocal(grid, allowCrewModules: false) ??
                atmospheres.CloneGlobalAtmosphere(grid, allowCrewModules: false);
            if (atmosphere == null || atmosphere.BeingDestroyed || !ReferenceEquals(room, atmosphere.Room))
                return false;
            cabinCells.Add(atmosphere);
        }

        // A player-managed cabin or a restored native atmosphere already owns its gas mix.
        foreach (Atmosphere atmosphere in cabinCells)
        {
            if (atmosphere.GasMixture.GetTotalMolesGasses > MoleQuantity.Zero)
                return true;
        }

        foreach (Atmosphere atmosphere in cabinCells)
        {
            MoleQuantity total = IdealGas.Quantity(pressure, atmosphere.GetGasVolume(), temperature);
            AddGas(atmosphere, Chemistry.GasType.Oxygen, total * OxygenFraction);
            AddGas(atmosphere, Chemistry.GasType.Nitrogen, total * (1d - OxygenFraction));
        }

        return true;
    }

    private static void AddGas(Atmosphere atmosphere, Chemistry.GasType gas, MoleQuantity quantity)
    {
        MoleEnergy energy = IdealGas.Energy(temperature, Mole.SpecificHeat(gas), quantity);
        atmosphere.Add(new Mole(gas, quantity, energy));
    }
}
