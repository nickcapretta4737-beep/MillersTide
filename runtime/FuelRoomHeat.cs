using System;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;

namespace MillersTide;

// Only the running electrolyzer adds direct waste heat to the local atmosphere.
internal static class FuelRoomHeat
{
    internal static void Warm(Atmosphere room, double joules)
    {
        if (room == null || room.Mode != AtmosphereHelper.AtmosphereMode.World ||
            !(joules > 0d) || !double.IsFinite(joules)) return;

        lock (room)
        {
            // SetReadOnly toggles all gas species together, including absent ones.
            if (room.BeingDestroyed || room.IsAwaitingEvent || room.AtmosLifeState == AtmosLifeState.MarkedForRemoval ||
                !room.GasMixture.IsValid || room.GasMixture.Oxygen.ReadOnly ||
                room.GasMixture.GetTotalMolesGasses <= Chemistry.MINIMUM_VALID_TOTAL_MOLES) return;

            // Taper heat transfer in thin air instead of instantly heating a trace
            // of gas or switching the entire heater off below the Armstrong limit.
            double pressure = room.PressureGasses.ToDouble();
            if (!(pressure > 0d) || !double.IsFinite(pressure)) return;
            var energy = new MoleEnergy(joules * Math.Min(1d, pressure / Chemistry.ArmstrongLimit.ToDouble()));
            room.GasMixture.AddEnergy(energy);
            room.AtmosLifeState = AtmosLifeState.Active;
            // Small energy changes often fall below the default 1% room update
            // threshold. Only refresh the heated cell, once every four ticks.
            if ((GameManager.GameTickCount & 3u) == 0)
                room.GasMixture.UpdateCache(DirtyMoleTolerance.Precision);
        }
    }
}
