// Only called in the isolated no-save Unity probe. Supply a known path through a
// wall so that the real Structure Thermodynamics solver and callbacks do the work.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using HarmonyLib;
using Mode = Assets.Scripts.Atmospherics.AtmosphereHelper.AtmosphereMode;

internal static class RoomCheck
{
    private const string Types = "StructureThermodynamicsOverhaul.scripts.";
    private static readonly ManualResetEventSlim scanStarted = new(false);
    private static readonly ManualResetEventSlim releaseScan = new(false);
    private static int scans;

    // Hold the real upstream worker thread at the start of its walk. An interrupted
    // first walk should leave no published paths and allow a later rebuild.
    private static bool TestWalk()
    {
        if (Interlocked.Increment(ref scans) == 1)
        {
            scanStarted.Set();
            releaseScan.Wait(3000);
            throw new InvalidOperationException("Simulated room change during scan");
        }
        return false;
    }

    private static Atmosphere Gas(double kelvin, Mode mode)
    {
        var cell = new Atmosphere { Mode = mode, Volume = Chemistry.GridVolume, GasMixture = GasMixtureHelper.Create() };
        if (kelvin > 0d)
            cell.GasMixture.Nitrogen.AddAtTemperature(new TemperatureKelvin(kelvin), new MoleQuantity(300d));
        if (mode == Mode.Global) cell.GasMixture.SetReadOnly(true);
        return cell;
    }

    private static double Energy(Atmosphere cell) => cell.GasMixture.TotalEnergy.ToDouble();

    internal static void Run(Assembly sto, Assembly tide, string log)
    {
        if (WorldManager.CurrentWorldId != (string)tide.GetType("MillersTide.TidePlugin", true)
                .GetField("WorldId").GetRawConstantValue())
            throw new InvalidOperationException("Expected an isolated Miller world.");

        var networkType = sto.GetType(Types + "ConductionNetwork", true);
        var plugin = sto.GetType(Types + "StructureThermodynamicsOverhaul", true);
        var simulate = networkType.GetMethod("ThermalUpdateSimulation", new[] { typeof(float), typeof(bool) });
        var tick = plugin.GetMethod("onEvaluateAtmosphereEvents");
        object network = Activator.CreateInstance(networkType);
        object Get(string name) => AccessTools.Field(networkType, name).GetValue(network);
        var rooms = (Dictionary<long, Room>)Get("allRoomsDictionary");
        var cells = (Dictionary<long, List<Atmosphere>>)Get("roomAtmosphereDictionary");
        var paths = (IList)Get("averageRoomConduits");

        Atmosphere AddRoom(long id, int y, double kelvin)
        {
            var grid = new WorldGrid(10, y, 10);
            var cell = Gas(kelvin, Mode.World);
            AccessTools.Field(typeof(Atmosphere), "_wGrid").SetValue(cell, grid);
            var room = new Room
            {
                RoomId = id, Temperature = cell.Temperature, Volume = cell.Volume,
                Pressure = IdealGas.Pressure(cell.GasMixture.GetTotalMolesGasses, cell.Temperature, cell.Volume),
                GasMixture = cell.GasMixture
            };
            room.Grids.Add(grid);
            cell.Room = room;
            rooms.Add(id, room);
            cells.Add(id, new List<Atmosphere> { cell });
            return cell;
        }

        void Connect(long from, long to = 0) =>
            paths.Add(Activator.CreateInstance(networkType.GetNestedType("AverageRoomConduit"),
                new object[] { .2f, .2f, .04f, .04f, .2f, .2f, .5f, .5f, from, to != 0, to }));

        var saved = new Dictionary<FieldInfo, object>();
        void Set(Type type, string name, object value)
        {
            var field = AccessTools.Field(type, name);
            if (!saved.ContainsKey(field)) saved.Add(field, field.GetValue(null));
            field.SetValue(null, value);
        }

        void Assert(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
            File.AppendAllText(log, "PASS " + message + "\n");
        }

        void Callback(NetworkRole role)
        {
            NetworkManager.NetworkRole = role;
            Set(plugin, "updateStructuresFlag", false);
            Set(plugin, "updateStructuresTickCounter", 0);
            Set(plugin, "watch", Stopwatch.StartNew());
            Thread.Sleep(20); // The actual callback uses integer milliseconds between ticks.
            tick.Invoke(null, null);
        }

        var originalRole = NetworkManager.NetworkRole;
        try
        {
            NetworkManager.NetworkRole = NetworkRole.Server;
            Set(typeof(GameManager), "_gameState", GameState.Running);
            Set(plugin, "conductionNetwork", network);
            AccessTools.Field(networkType, "thermalsCalculated").SetValue(network, true);
            var air = Gas(423.15, Mode.Global);
            var space = Gas(0, Mode.Global);
            Set(typeof(PlanetaryAtmosphereSimulation), "_readOnlyGlobal", air);
            Set(typeof(PlanetaryAtmosphereSimulation), "_readOnlySpace", space);
            var surface = AddRoom(1, 210, 293.15);
            var orbit = AddRoom(2, 20030, 293.15);
            var empty = AddRoom(3, 230, 0);
            Connect(1);
            Connect(2);
            Connect(3);
            double before = Energy(surface), orbitalBefore = Energy(orbit);
            Assert(PlanetaryAtmosphereSimulation.ReadOnlyGlobal(surface.WorldGrid) == air &&
                PlanetaryAtmosphereSimulation.ReadOnlyGlobal(orbit.WorldGrid) == space &&
                air.PressureGasses.ToDouble() > 1 && space.PressureGasses.ToDouble() == 0,
                "Native planetary air at 21 m and vacuum at Endurance altitude");
            string report = (string)simulate.Invoke(network, new object[] { .5f, false });
            Assert(report.Contains("Channels: 3") && Energy(surface) == before && Energy(orbit) == orbitalBefore,
                "Thermal debug readout leaves room energy unchanged");
            Callback(NetworkRole.Client);
            Assert(Energy(surface) == before && Energy(orbit) == orbitalBefore, "Client thermal callback leaves both rooms unchanged");
            Callback(NetworkRole.Server);
            double gain = Energy(surface) - before, loss = orbitalBefore - Energy(orbit);
            Assert(gain > 0 && loss > 0 && double.IsFinite(gain + loss) && Energy(empty) == 0,
                $"Host callback heats surface (+{gain:F3} J), cools orbital cabin (-{loss:F3} J), leaves vacuum empty");

            Set(typeof(PlanetaryAtmosphereSimulation), "_readOnlyGlobal", Gas(283.15, Mode.Global));
            before = Energy(surface);
            simulate.Invoke(network, new object[] { .5f, true });
            Assert(Energy(surface) < before, "Cool exterior at Dawn Gale temperature reverses surface heat flow");
            paths.Clear();
            var hot = AddRoom(4, 250, 353.15);
            Connect(4, 1);
            Connect(1, 4);
            double total = Energy(surface) + Energy(hot);
            before = Energy(surface);
            simulate.Invoke(network, new object[] { .5f, true });
            Assert(Energy(surface) > before && Math.Abs(Energy(surface) + Energy(hot) - total) < .001 &&
                surface.GasMixture.Nitrogen.Quantity.ToDouble() == 300d && hot.GasMixture.Nitrogen.Quantity.ToDouble() == 300d,
                "Room-to-room transfer conserves energy and gas");

            var miller = WorldSetting.Current;
            Set(typeof(WorldSetting), "<Current>k__BackingField", new WorldSetting { Id = "Mars" });
            NetworkManager.NetworkRole = NetworkRole.Client;
            before = Energy(surface);
            simulate.Invoke(network, new object[] { .5f, true });
            Assert(Energy(surface) > before, "Other maps retain original thermal behavior");
            Set(typeof(WorldSetting), "<Current>k__BackingField", miller);
            NetworkManager.NetworkRole = NetworkRole.Server;
            var building = AccessTools.Field(tide.GetType("MillersTide.TideThermalCompatibility", true), "building");
            var rebuild = AccessTools.Method(networkType, "ThermalResistancesUpdate");
            var hold = new Harmony("local.millerstide.thermalcheck.worker");
            hold.Patch(AccessTools.Method(networkType, "UpdateNodes"),
                prefix: new HarmonyMethod(typeof(RoomCheck), nameof(TestWalk)));
            try
            {
                rebuild.Invoke(network, null);
                if (!scanStarted.Wait(2000)) throw new Exception("No thermal worker started");
                Connect(1);
                rebuild.Invoke(network, null);
                Assert(paths.Count == 1 && scans == 1 && building.GetValue(null) == network,
                    "Second scan cannot clear the active worker's paths");
                releaseScan.Set();
                Assert(SpinWait.SpinUntil(() => building.GetValue(null) == null, 2000) && !(bool)Get("thermalsCalculated"),
                    "Interrupted scan releases the worker and does not publish a partial result");
                rebuild.Invoke(network, null);
                Assert(SpinWait.SpinUntil(() => building.GetValue(null) == null, 2000) && scans == 2 && paths.Count == 0,
                    "Next room scan can run");
            }
            finally
            {
                releaseScan.Set();
                hold.UnpatchSelf();
            }
        }
        finally
        {
            NetworkManager.NetworkRole = originalRole;
            foreach (var item in saved) item.Key.SetValue(null, item.Value);
        }
    }
}
