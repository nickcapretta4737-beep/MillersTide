using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Motherboards;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using Networks;
using Objects.Rockets;
using Objects.Rockets.UI.Models;
using UnityEngine;

namespace MillersTide;

internal sealed class TideRocketControls : IDisposable
{
    private readonly Harmony patches = new(TidePlugin.ModId + ".rocketControls");
    private static bool Here => WorldManager.CurrentWorldId == TidePlugin.WorldId;

    internal TideRocketControls()
    {
        try
        {
            var board = typeof(RocketMotherboard);
            patches.Patch(AccessTools.DeclaredMethod(board, "TryGetAvionics"),
                postfix: Hook(nameof(MatchLink)));
            patches.Patch(AccessTools.DeclaredMethod(board, nameof(RocketMotherboard.RefreshConnectedRockets)),
                prefix: Hook(nameof(RememberLink)), postfix: Hook(nameof(RestoreLink)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(RocketNetwork), "RegenerateCollections"),
                postfix: Hook(nameof(CheckEngines)));
            if (Application.isBatchMode || GameManager.IsBatchMode) return;
            patches.Patch(AccessTools.DeclaredMethod(board, nameof(RocketMotherboard.LogicValueChanged)),
                prefix: Hook(nameof(CheckCommand)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(RocketUIModelBuilder), "BuildRocketModel"),
                prefix: Hook(nameof(CheckModel)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(RocketUIModelBuilder), nameof(RocketUIModelBuilder.Build)),
                postfix: Hook(nameof(FilterDevices)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(RocketMotherboardPanel), nameof(RocketMotherboardPanel.SetConnectedRocketInfo)),
                prefix: Hook(nameof(CheckScreen)));
            patches.Patch(AccessTools.PropertyGetter(typeof(ConnectedRocketInfo), nameof(ConnectedRocketInfo.IsValid)),
                prefix: Hook(nameof(CheckIcon)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(ConnectedRocketInfo), nameof(ConnectedRocketInfo.Tooltip)),
                prefix: Hook(nameof(CheckTooltip)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static HarmonyMethod Hook(string name) => new(typeof(TideRocketControls), name);
    public void Dispose() => patches.UnpatchSelf();

    // The stock motherboard takes the first avionics unit on the data cable.
    // Two downlinks on one bus can consequently both point at the same ship.
    private static void MatchLink(RocketDataDownLink __0, ref RocketAvionicsDevice __1, ref bool __result)
    {
        if (!__result || !Here || __0.RocketNetwork is not { IsDeregistered: false } owner ||
            (__1 && !__1.IsBeingDestroyed && __1.RocketNetwork == owner)) return;
        __1 = FindAvionics(owner, __0.DataCableNetwork?.DeviceList);
        __result = __1 != null;
    }

    internal static RocketAvionicsDevice FindAvionics(RocketNetwork owner, List<Device> devices)
    {
        if (owner == null || devices == null) return null;
        foreach (var device in devices)
            if (device is RocketAvionicsDevice av && av.RocketNetwork == owner && !av.IsBeingDestroyed)
                return av;
        return null;
    }

    private static void RememberLink(RocketMotherboard __instance, out RocketDataDownLink __state) =>
        __state = Here && GameManager.RunSimulation ? __instance.SelectedRocket()?.DownLink : null;

    // Refresh sorts the list by rocket ID. Keep the same physical link across
    // an insertion or removal and let the host replicate the corrected index.
    private static void RestoreLink(RocketMotherboard __instance, RocketDataDownLink __state)
    {
        if (!Here || !GameManager.RunSimulation) return;
        var links = __instance.ConnectedRockets;
        if (links == null) return;
        int index = LinkIndex(links, __state, __instance.SelectedIndex);
        if (index != __instance.SelectedIndex) __instance.SelectedIndex = index;
        foreach (var link in links)
            if (link?.Avionics is { } av && ForeignControl(av.RocketNetwork, link.SelectedLogicable))
                link.SelectedLogicable = av;
    }

    internal static int LinkIndex(ConnectedRocketInfo[] links, RocketDataDownLink previous, int index)
    {
        if (previous is not null)
            for (int i = 0; i < links.Length; ++i)
                if (ReferenceEquals(links[i]?.DownLink, previous)) return i;
        return index >= 0 && index < links.Length ? index : 0;
    }

    // The flight controller issues automatic ignition and throttle commands
    // to every engine in this derived list. An engine reattached to a different
    // live ship must no longer receive commands from its old controller.
    internal static void CheckEngines(RocketNetwork __instance)
    {
        if (!Here) return;
        var engines = __instance.Engines;
        for (int i = engines.Count - 1; i >= 0; --i)
            if (engines[i]?.RocketNetwork is { IsDeregistered: false } other && other != __instance &&
                other.Rocket is { BeingDestroyed: false } && other.Internals.Contains(engines[i]))
                engines.RemoveAt(i);
    }

    // Only exclude a positively identified foreign engine or navigation unit.
    // Shared batteries, logic, other devices and ordinary IC10 writes are unchanged.
    internal static bool ForeignControl(RocketNetwork selected, object device) =>
        selected != null && device is IRocketEngine or RocketAvionicsDevice &&
        ((IRocketInternals)device).RocketNetwork is { IsDeregistered: false } owner && owner != selected;

    private static bool CheckCommand(RocketMotherboard __instance, long __2) =>
        !Here || !ForeignControl(__instance.SelectedRocket()?.Avionics?.RocketNetwork, Thing.Find<Device>(__2));

    private static void FilterDevices(RocketMotherboard __0, ref RocketUIModel __1)
    {
        if (!Here || __1.LogicControlModel.Devices is not { Count: > 0 } devices) return;
        var link = __0.SelectedRocket();
        var owner = link?.Avionics?.RocketNetwork;
        for (int i = devices.Count - 1; i >= 0; --i)
            if (ForeignControl(owner, devices[i].Device)) devices.RemoveAt(i);
        if (ForeignControl(owner, link?.SelectedLogicable)) __1.LogicControlModel.LogicValues.Clear();
    }

    // While a joining client resolves the ship, leave the map accessible.
    // Pass the native UI its disconnected state instead of dereferencing a
    // missing Rocket. Keep the real avionics IDs on the motherboard intact.
    private static void CheckModel(ref ConnectedRocketInfo __1)
    {
        if (Here && __1?.Avionics?.Rocket == null) __1 = null;
    }

    private static void CheckScreen(ref RocketAvionicsDevice __0)
    {
        if (Here && __0?.Rocket == null) __0 = null;
    }

    private static bool CheckIcon(ConnectedRocketInfo __instance, ref bool __result)
    {
        if (!Here || __instance.Avionics?.Rocket != null) return true;
        __result = false;
        return false;
    }

    private static bool CheckTooltip(ConnectedRocketInfo __instance, ref string __result)
    {
        if (!Here || (__instance.Avionics && __instance.DownLink)) return true;
        __result = "Waiting for the rocket data link.";
        return false;
    }
}
