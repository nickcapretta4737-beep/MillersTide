// Compile separately against obj/compile.rsp's references. Load alongside the mod
// in an isolated -batchmode -nographics -tide-puddle-test profile without a save.
using System;
using System.Linq;
using System.Threading.Tasks;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using Mode = Assets.Scripts.Atmospherics.AtmosphereHelper.AtmosphereMode;

[BepInPlugin("local.millerstide.puddlecheck", "Puddle verification", "1.0.0")]
public sealed class PuddleProbe : BaseUnityPlugin
{
    private void Awake()
    {
        if (!Application.isBatchMode || !Environment.GetCommandLineArgs().Contains("-tide-puddle-test"))
            return;
        WorldManager.OnGameDataLoaded += Run;
        Invoke(nameof(Exit), 120f);
    }

    private void Exit() => Application.Quit();

    private static void Test(Mode mode, double amount, bool evaporate, int height = 200)
    {
        var cell = new Atmosphere
        {
            Mode = mode, Volume = new VolumeLitres(7738), ParentGridController = GridController.World,
            GasMixture = GasMixtureHelper.Create()
        };
        AccessTools.Field(typeof(Atmosphere), "_wGrid").SetValue(cell, new WorldGrid(0, height, 0));
        var temperature = new TemperatureKelvin(307.55);
        cell.GasMixture.Nitrogen.AddAtTemperature(temperature, new MoleQuantity(269));
        cell.GasMixture.Steam.AddAtTemperature(temperature, new MoleQuantity(6));
        cell.GasMixture.PollutedWater.AddAtTemperature(temperature, new MoleQuantity(amount));
        for (int i = 0; i < 300; i++)
        {
            cell.StateChange();
            cell.GasMixture.EqualiseInternalEnergy();
        }
        double dirty = cell.GasMixture.PollutedWater.Quantity.ToDouble();
        double steam = cell.GasMixture.Steam.Quantity.ToDouble();
        string detail = $"{mode} y={height} {amount} mol, remaining={dirty:F6}, steam={steam:F6}";
        if (evaporate ? dirty > 0.0001 || Math.Abs(steam - 6 - amount) > 0.0001 :
            Math.Abs(dirty - amount) > 0.0001 || steam >= 6)
            throw new Exception(detail);
        Debug.Log("PUDDLE_TEST PASS " + detail);
    }

    private void Run()
    {
        var state = AccessTools.Field(typeof(GameManager), "_gameState");
        var previous = GameManager.GameState;
        var grid = GridController.World;
        try
        {
            if (WorldManager.CurrentWorldId == "MillerTide" || previous == GameState.Running)
                throw new Exception("Expected isolated profile at startup");
            GridController.World = new GridController();
            state.SetValue(null, GameState.Running);
            Task.Run(() => Test(Mode.World, 3.29, false)).GetAwaiter().GetResult();
            WorldSetting.SetCurrent(WorldSetting.Find("MillerTide"));
            Task.Run(() =>
            {
                Test(Mode.World, 3.29, true);
                Test(Mode.Network, 3.29, false);
                Test(Mode.Thing, 3.29, false);
                Test(Mode.World, 60, false);
                Test(Mode.World, 3.29, false, 400000);
            }).GetAwaiter().GetResult();
            Debug.Log("PUDDLE_TEST SUCCESS");
        }
        catch (Exception error) { Debug.LogError("PUDDLE_TEST FAILED " + error); }
        finally
        {
            state.SetValue(null, previous);
            GridController.World = grid;
            Exit();
        }
    }
}
