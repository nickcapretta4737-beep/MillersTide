using System;
using Assets.Scripts.Objects;
using HarmonyLib;

namespace MillersTide;

// Low Orbit ships all seven kits. Leave the stock printer tables, search and
// IC indices alone. Only repair the two connector defects on affected prefabs.
internal sealed class TideCrewRecipes : IDisposable
{
    private const string Connector = "ItemKitCrewModuleCableConnector";
    private const string Screen = "ItemKitCrewModuleScreen";
    private readonly Harmony patches = new(TidePlugin.ModId + ".crewRecipes");
    private static bool OnMiller => WorldManager.CurrentWorldId == TidePlugin.WorldId;

    internal TideCrewRecipes()
    {
        try
        {
            patches.Patch(AccessTools.DeclaredMethod(typeof(MultiMergeConstructor), nameof(MultiMergeConstructor.Construct)),
                prefix: new HarmonyMethod(typeof(TideCrewRecipes), nameof(PlaceConnector)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(Structure), nameof(Structure.SetPrefab)),
                postfix: new HarmonyMethod(typeof(TideCrewRecipes), nameof(ConnectorRefund)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // A missing merge tool makes the native connector dereference null with
    // an occupied off hand. Use its ordinary placement path for this call only.
    private static void PlaceConnector(MultiMergeConstructor __instance, ref Item __3)
    {
        if (__instance.PrefabName == Connector && __instance.ToolExit is null && OnMiller)
            __3 = null;
    }

    private static void ConnectorRefund(Structure __instance, Thing __0)
    {
        if (__0 is not Structure prefab ||
            prefab.PrefabName is not ("StructureCrewModuleCableConnectorA" or "StructureCrewModuleCableConnectorB") ||
            !OnMiller || __instance.BuildStates?.Count is not > 0 || prefab.BuildStates?.Count is not > 0)
            return;

        // Only repair the placed structure's own first stage, never the prefab.
        var tool = __instance.BuildStates[0].Tool;
        if (tool?.ToolEntry?.PrefabName == Screen && !ReferenceEquals(tool, prefab.BuildStates[0].Tool) &&
            Prefab.Find(Connector) is Item kit)
            tool.ToolEntry = kit;
    }

    public void Dispose() => patches.UnpatchSelf();
}
