using System;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.UI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using static MillersTide.TideLightningRodBuildable;

namespace MillersTide;

internal static class TideTidalStation
{
    internal const string StructureName = "StructureTidalWeatherStation";
    private const string KitName = "ItemKitWeatherStation";
    private static Harmony patches;
    private static MultiConstructor kit;
    private static WeatherStation station;
    private static bool? enabled;
    private static float nextIndicatorCheck;

    internal static bool IsTidal(Thing thing) => thing?.PrefabName == StructureName;

    internal static void Install()
    {
        if (patches != null) return;
        patches = new Harmony(TidePlugin.ModId + ".tidal-station");
        try
        {
            patches.Patch(AccessTools.DeclaredMethod(typeof(Thing), nameof(Thing.Awake)),
                prefix: new HarmonyMethod(typeof(TideTidalStation), nameof(PrepareClone)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(ConstructionPanel), nameof(ConstructionPanel.Assign)),
                prefix: new HarmonyMethod(typeof(TideTidalStation), nameof(PreparePanel)));
            // Vanilla sets both lamp states from the global weather. A local
            // tidal alarm must not be reset when rain starts or ends.
            foreach (string name in new[] { "OnWeatherScheduled", "OnWeatherActive" })
            {
                var change = AccessTools.DeclaredMethod(typeof(WeatherStation), name, new[] { typeof(bool) });
                if (change != null)
                    patches.Patch(change, prefix: new HarmonyMethod(typeof(TideTidalStation), nameof(AllowWeatherLights)));
            }
            // Both OnServer.UseMultiConstructor and CreateStructureMessage.Process
            // use this overload. It reads the variant before forwarding the quantity.
            patches.Patch(AccessTools.DeclaredMethod(typeof(MultiConstructor), nameof(MultiConstructor.Construct),
                    new[] { typeof(Grid3), typeof(Quaternion), typeof(int), typeof(Item), typeof(bool), typeof(ulong) }),
                prefix: new HarmonyMethod(typeof(TideTidalStation), nameof(PrepareBuild)));
            Prefab.OnPrefabsLoaded += OnPrefabsLoaded;
            if (Prefab.Character && Prefab.PrefabsGameObject && Prefab.Character == Prefab.Find<Thing>("Character"))
                Register(late: true);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal static void Dispose()
    {
        Prefab.OnPrefabsLoaded -= OnPrefabsLoaded;
        if (kit) SetOption(kit, null);
        if (station) station.HideInStationpedia = true;
        station = null;
        kit = null;
        enabled = null;
        patches?.UnpatchSelf();
        patches = null;
    }

    private static void OnPrefabsLoaded() => Register(late: false);

    private static bool AllowWeatherLights(WeatherStation __instance) => !TideWaveSignal.IsDedicated(__instance);

    // Only the host drives the native indicators. Logic reads use the frame
    // directly, including while waiting for these cosmetic updates.
    internal static void UpdateIndicators()
    {
        if (!station || WeatherStation.AllWeatherStations.Count == 0 || Time.unscaledTime < nextIndicatorCheck) return;
        nextIndicatorCheck = Time.unscaledTime + 0.5f;
        foreach (var target in WeatherStation.AllWeatherStations)
        {
            if (!target || !IsTidal(target) || target.IsCursor || target.IsBeingDestroyed ||
                !target.IsStructureCompleted || !target.OnOff || !target.Powered) continue;
            int mode = TideWaveSignal.DedicatedMode(target);
            if (target.InteractButton1 != null && target.InteractButton1.State != mode)
                OnServer.Interact(target.InteractButton1, mode);
            if (target.InteractMode != null && target.InteractMode.State != mode)
                OnServer.Interact(target.InteractMode, mode);
        }
    }

    private static void Register(bool late)
    {
        WeatherStation candidate = null;
        try
        {
            var sourceKit = FindSource<MultiConstructor>(KitName);
            candidate = Prefab.Find<WeatherStation>(StructureName);
            if (!candidate)
            {
                var source = FindSource<WeatherStation>("StructureWeatherStation");
                candidate = Object.Instantiate(source, Prefab.PrefabsGameObject.transform);
                SetIdentity(candidate, StructureName);
                BindKitAndSockets(candidate, sourceKit);
                candidate.BuildingTip = "Mount near your gates. Connect power and data at the base to track the local tide.";
                // Client-side cosmetics must never make a native save or a
                // server's construction index unavailable to this machine.
                if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
                {
                    try { TideTidalStationVisuals.Fit(candidate); }
                    catch (Exception error)
                    {
                        Debug.LogWarning($"Tidal Weather Station using standard visuals. {error.Message}");
                    }
                }
                Publish(candidate);
                // The prefab parent is inactive. Use exactly the vanilla placement
                // bounds even before the cloned renderers have world-space bounds.
                candidate.Bounds = source.Bounds;
                candidate.GridBounds = new GridBounds(candidate);
                if (late) candidate.OnAllPrefabsLoaded();
                if (Prefab.Find<WeatherStation>(StructureName) != candidate)
                    throw new InvalidOperationException("Tidal Weather Station lookup failed.");
            }
            kit = sourceKit;
            station = candidate;
            // Stationpedia builds its index at the menu, before a world is selected.
            // Keep the guide link available and gate the actual kit option in Tick.
            station.HideInStationpedia = false;
            enabled = null;
            Tick();
            Debug.Log("Miller's Tide registered the Tidal Weather Station in the Weather Station kit.");
        }
        catch (Exception error)
        {
            if (candidate && !Prefab.AllPrefabs.Contains(candidate)) Object.Destroy(candidate.gameObject);
            Debug.LogError($"Miller's Tide could not register the Tidal Weather Station. {error}");
        }
    }

    private static void BindKitAndSockets(WeatherStation candidate, MultiConstructor sourceKit)
    {
        var states = candidate.BuildStates;
        if (states == null || states.Count < 2 || states[0]?.Tool == null || states[1]?.Tool == null)
            throw new InvalidOperationException($"Weather Station has incomplete construction stages (count {states?.Count ?? 0}).");

        // Prefab.LoadAll instantiates each prefab separately. The serialized tool
        // can still point to the original asset while the registry holds its clone.
        // Match the kit identity, then rebind only the tidal clone's entry tool.
        var placement = states[0].Tool;
        if (placement.ToolEntry is not MultiConstructor original || original.PrefabName != KitName ||
            original.PrefabHash != sourceKit.PrefabHash)
            throw new InvalidOperationException($"Weather Station placement requires {placement.ToolEntry?.PrefabName ?? "no kit"} " +
                $"({placement.ToolEntry?.PrefabHash}), expected {KitName} ({sourceKit.PrefabHash}).");

        var ends = candidate.OpenEnds;
        NetworkType sockets = NetworkType.None;
        if (ends != null)
            foreach (var end in ends)
            {
                if (end == null) throw new InvalidOperationException("Weather Station has an empty socket entry.");
                sockets |= end.ConnectionType;
            }
        if (ends == null || ends.Count < 2 || (sockets & NetworkType.PowerAndData) != NetworkType.PowerAndData)
            throw new InvalidOperationException($"Weather Station needs power and data sockets (count {ends?.Count ?? 0}, types {sockets}).");
        placement.ToolEntry = sourceKit;
        foreach (var end in ends) end.Parent = candidate;
    }

    // Keep the saved prefab resolvable. Offer it only on Miller's Tide.
    internal static void Tick()
    {
        bool here = WorldManager.CurrentWorldId == TidePlugin.WorldId;
        if (here == enabled || !station || !kit) return;
        SetOption(kit, here ? station : null);
        enabled = here;
    }

    private static void PrepareClone(Thing __instance)
    {
        if (IsTidal(__instance)) ClearRenderers(__instance);
    }

    // Kit stacks may be cloned during world loading before Tick knows the map.
    // Sync the panel and the authoritative stack before either uses an index.
    private static void PreparePanel(MultiConstructor __0)
    {
        if (__0?.PrefabName == KitName)
            SetOption(__0, WorldManager.CurrentWorldId == TidePlugin.WorldId ? station : null);
    }

    private static bool PrepareBuild(MultiConstructor __instance, int __2)
    {
        if (__instance.PrefabName != KitName) return true;
        PreparePanel(__instance);
        return (uint)__2 < (uint)__instance.Constructables.Count;
    }

    private static void SetOption(MultiConstructor target, WeatherStation option)
    {
        var options = target.Constructables;
        int index = options.FindIndex(IsTidal);
        if (option)
        {
            if (index < 0) options.Add(option);
            else if (!ReferenceEquals(options[index], option)) options[index] = option;
        }
        else if (index >= 0)
        {
            options.RemoveAt(index);
            if (target.LastSelectedIndex == index) target.LastSelectedIndex = 0;
            else if (target.LastSelectedIndex > index) --target.LastSelectedIndex;
        }
    }
}
