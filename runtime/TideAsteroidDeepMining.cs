using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

internal sealed class TideAsteroidDeepMining : IDisposable
{
    private const int OrbitFloor = 1500;
    // A handheld survey may be a couple of metres above a slope. The full
    // two-by-two drill footprint can become solid further down that slope.
    private const int SurveyReach = 10;
    private const int MinimumThickness = 6;
    private static readonly System.Random BatchRolls = new();
    private static readonly ConditionalWeakTable<Thing, Survey> Surveys = new();
    private static readonly Region OpenOrbit = new() { Name = new LocalizedStringReference("Open orbit") };
    private static readonly List<DeepMinablesGenerationData> NoOre = new();
    private readonly Harmony patches = new(TidePlugin.ModId + ".asteroidDeepMining");

    internal TideAsteroidDeepMining()
    {
        try
        {
            MethodInfo Method(Type type, string name) => AccessTools.DeclaredMethod(type, name)
                ?? throw new MissingMethodException(type.FullName, name);
            HarmonyMethod Hook(string name) => new(typeof(TideAsteroidDeepMining), name);
            patches.Patch(Method(typeof(DeepMinerCartridge), nameof(DeepMinerCartridge.Redraw)),
                transpiler: Hook(nameof(SurveyAtAltitude)));
            patches.Patch(Method(typeof(DeepMiner), "GetInfoPanelOperationText"),
                transpiler: Hook(nameof(SurveyAtAltitude)));
            patches.Patch(Method(typeof(DeepMiner), nameof(DeepMiner.CanConstruct)),
                postfix: Hook(nameof(CheckFoundation)));
            patches.Patch(Method(typeof(DeepMiner), "ResetSpawnTime"), prefix: Hook(nameof(SelectDeposit)));
            patches.Patch(Method(typeof(DeepMiner), "UpdateDrillShaftScale"), prefix: Hook(nameof(StopAtCore)));
            patches.Patch(Method(typeof(DeepMiner), "OnServerExportTick"), prefix: Hook(nameof(CanExport)));
            patches.Patch(Method(typeof(DeepMiner), "SpawnOre"), prefix: Hook(nameof(SpawnBatch)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // Use the unedited column so cutting the shaft or reloading a partial bore
    // never moves its target. These four cells match DeepMiner's drill offsets.
    internal static int FindBore(Vector3Int position, out int coreY)
    {
        coreY = 0;
        if (position.y >= 2048)
        {
            if (!TideLunarSite.Contains(position)) return -1;
            // Limit lunar shafts to 32 metres, stopping above caves and the lower crust.
            for (int y = position.y; y >= position.y - SurveyReach; --y)
            {
                if (!SolidLayer(position.x, y, position.z)) continue;
                int depth = 1;
                while (depth < 32 && SolidLayer(position.x, y - depth, position.z)) depth++;
                if (depth < MinimumThickness) return -1;
                coreY = y - depth + 2;
                return TideAsteroidLayout.Fields.Length;
            }
            return -1;
        }
        for (int i = 0; i < TideAsteroidLayout.Fields.Length; i++)
        {
            Bounds field = TideAsteroidLayout.Fields[i];
            Vector3 min = field.min, max = field.max;
            if (position.x < min.x || position.x > max.x || position.z < min.z || position.z > max.z ||
                position.y < min.y || position.y > max.y + SurveyReach)
                continue;

            int top = position.y;
            while (top >= position.y - SurveyReach && !SolidLayer(position.x, top, position.z))
                top--;
            if (top < position.y - SurveyReach)
                continue;

            int bottom = top;
            while (bottom > min.y && SolidLayer(position.x, bottom - 1, position.z))
                bottom--;
            if (top - bottom + 1 < MinimumThickness)
                continue;

            coreY = (top + bottom) / 2;
            return i;
        }
        return -1;
    }

    private static bool SolidLayer(int x, int y, int z) =>
        VoxelTerrain.GetReadonlyDensityWorldSpace(new Vector3Int(x, y, z)) >= 128 &&
        VoxelTerrain.GetReadonlyDensityWorldSpace(new Vector3Int(x - 1, y, z)) >= 128 &&
        VoxelTerrain.GetReadonlyDensityWorldSpace(new Vector3Int(x, y, z - 1)) >= 128 &&
        VoxelTerrain.GetReadonlyDensityWorldSpace(new Vector3Int(x - 1, y, z - 1)) >= 128;

    private sealed class Survey
    {
        private Vector3Int position;
        private OctTreeCluster terrain;
        private Vector3Int foundation;
        internal float Bedrock;
        internal Region Region;
        internal string[] IceIds;
        internal string IceText;
        internal readonly List<DeepMinablesGenerationData> Profiles = new(1);

        internal void Sample(Vector3Int point)
        {
            if (position == point && terrain == VoxelTerrain.ReadOnlyOctree)
                return;
            position = point;
            terrain = VoxelTerrain.ReadOnlyOctree;
            Profiles.Clear();
            IceIds = null;
            IceText = null;
            Region = OpenOrbit;
            Bedrock = 0f;
            if (terrain == null)
                return;
            int index = FindBore(point, out int coreY);
            if (index < 0)
                return;

            bool lunar = index == TideAsteroidLayout.Fields.Length;
            var site = lunar ? (Name: "Miller's Moon", ProfileId: "MillerTideLunarRegolith") : TideAsteroidLayout.DeepSites[index];
            DeepMinablesGenerationData profile = DataCollection.Get<DeepMinablesGenerationData>(site.ProfileId);
            if (profile == null)
                return;
            Profiles.Add(profile);
            Region = new Region { Name = new LocalizedStringReference(site.Name) };
            IceIds = lunar ? new[] { "MillerTideAsteroidIce", "MillerTideAsteroidOxite", "MillerTideAsteroidVolatiles" }
                : TideAsteroidIce.DeepIds(index);
            if (IceIds is { Length: 3 })
            {
                IceText = $"<size=85%><color=#99DEFF>Ice 25%</color>  {TideAsteroidIce.Label(IceIds[0])}\n" +
                    $"{TideAsteroidIce.Label(IceIds[1])} · {TideAsteroidIce.Label(IceIds[2])}</size>";
            }
            Bedrock = coreY + 0.5f;
            foundation = new Vector3Int(point.x, coreY - 1, point.z);
        }

        // The drill ends above this layer. Don't report a completely excavated
        // asteroid as a working deposit simply because its bounds still exist.
        internal bool HasOre => Profiles.Count != 0 && VoxelTerrain.Octree != null &&
            VoxelTerrain.GetDensityWorldSpace(foundation) >= 0.5f;
    }

    private static bool InOrbit(Thing reader, out Survey survey)
    {
        survey = null;
        // Registered miners have a stable world position, including during
        // server ticks. Only the moving build preview needs its live transform.
        Vector3 point = reader is DeepMinerCartridge cartridge ? cartridge.GetLocation() :
            reader.IsCursor ? reader.ThingTransformPosition : reader.Position;
        if (point.y < OrbitFloor || WorldManager.CurrentWorldId != TidePlugin.WorldId)
            return false;
        survey = Surveys.GetValue(reader, static _ => new Survey());
        survey.Sample(Vector3Int.RoundToInt(point));
        return true;
    }

    private static void CheckFoundation(DeepMiner __instance, ref CanConstructInfo __result)
    {
        if (__result.CanConstruct && InOrbit(__instance, out var survey) && !survey.HasOre)
            __result = CanConstructInfo.InvalidPlacement("A deeper section of solid rock is required.");
    }

    // OnRegistered calls this before taking the first time sample, and both
    // miner variants use the selected native profile for timing and DirtyOre.
    private static bool SelectDeposit(DeepMiner __instance, ref DeepMinablesGenerationData ____deepMinables)
    {
        if (!InOrbit(__instance, out var survey))
            return true;
        ____deepMinables = survey.HasOre ? survey.Profiles[0] : null;
        return ____deepMinables != null;
    }

    private static bool CanExport(DeepMiner __instance, DeepMinablesGenerationData ____deepMinables) =>
        !InOrbit(__instance, out var survey) || (____deepMinables != null && survey.HasOre);

    // Both miner types call SpawnOre only after reaching bedrock, completing
    // the timed cycle and checking the chute. Leave the rest of that tick intact.
    private static bool SpawnBatch(DeepMiner __instance) => !TrySpawnIce(__instance, BatchRolls);

    private static bool TrySpawnIce(DeepMiner miner, System.Random random)
    {
        if (!GameManager.RunSimulation || !InOrbit(miner, out var survey) || !survey.HasOre ||
            survey.IceIds is not { Length: 3 })
            return false;
        var slot = miner.ExportSlot;
        if (slot == null || slot.Location == null || slot.Get() != null)
            return false;

        string id;
        int quantity;
        lock (random)
        {
            if (random.Next(4) != 0)
                return false;
            id = survey.IceIds[random.Next(survey.IceIds.Length)];
            quantity = random.Next(3, 6);
        }
        Ice ice = TideAsteroidIce.CreateAt(id, slot.Location);
        if (ice == null)
            return false;
        ice.SetQuantity(quantity);
        OnServer.MoveToSlot(ice, slot);
        return true;
    }

    // Native drilling, save restoration, joins and position packets all resize
    // the shaft here. Clamp before that resize and the ordinary network update.
    private static void StopAtCore(DeepMiner __instance, Transform ____drillBit, ref bool ____isReachedBedRock)
    {
        if (!InOrbit(__instance, out var survey) || survey.Bedrock <= 0f)
            return;
        Vector3 bit = ____drillBit.position;
        if (bit.y > survey.Bedrock)
            return;
        bit.y = survey.Bedrock;
        ____drillBit.position = bit;
        ____isReachedBedRock = true;
    }

    // Limit the substitutions to the two native readouts. Keep the tablet's
    // active-hand test, coordinates, localization and actual reagent tooltip.
    private static IEnumerable<CodeInstruction> SurveyAtAltitude(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        var region = AccessTools.DeclaredMethod(typeof(RegionManager), nameof(RegionManager.TryGetRegionAtWorldPosition));
        var tooltip = AccessTools.DeclaredMethod(typeof(Trading.ActionData), nameof(Trading.ActionData.ToolTip));
        var profiles = AccessTools.DeclaredField(typeof(WorldSettingData), nameof(WorldSettingData.DeepMinablesData));
        var height = AccessTools.DeclaredField(typeof(Vector3), nameof(Vector3.y));
        bool panel = original.DeclaringType == typeof(DeepMiner);
        int regions = 0, lists = 0, depths = 0, tooltips = 0;
        var result = new List<CodeInstruction>();
        foreach (CodeInstruction instruction in instructions)
        {
            string replacement;
            bool readRegion = instruction.Calls(region);
            if (readRegion || instruction.Calls(tooltip))
            {
                instruction.opcode = OpCodes.Ldarg_0;
                instruction.operand = null;
                result.Add(instruction);
                replacement = readRegion ? nameof(ReadRegion) : nameof(ReadContents);
                if (readRegion) regions++;
                else tooltips++;
            }
            else
            {
                result.Add(instruction);
                if (instruction.LoadsField(profiles))
                {
                    replacement = nameof(ReadProfiles);
                    lists++;
                }
                else if (panel && instruction.LoadsField(height))
                {
                    replacement = nameof(ReadDistance);
                    depths++;
                }
                else continue;
                result.Add(new CodeInstruction(OpCodes.Ldarg_0));
            }
            result.Add(new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(TideAsteroidDeepMining), replacement)));
        }
        if (regions != 1 || lists != 1 || tooltips != 1 || depths != (panel ? 1 : 0))
            throw new InvalidOperationException($"Stationeers changed its deep survey in {original.Name}.");
        return result;
    }

    private static bool ReadRegion(RegionSet set, Vector3 point, out Region region, Thing reader)
    {
        if (!InOrbit(reader, out var survey))
            return RegionManager.TryGetRegionAtWorldPosition(set, point, out region);
        region = survey.HasOre ? survey.Region : OpenOrbit;
        return true;
    }

    private static List<DeepMinablesGenerationData> ReadProfiles(List<DeepMinablesGenerationData> surface, Thing reader) =>
        !InOrbit(reader, out var survey) ? surface : survey.HasOre ? survey.Profiles : NoOre;

    private static void ReadContents(Trading.ActionData action, StringBuilder text, int generations,
        Assets.Scripts.Objects.Thing prefab, Thing reader)
    {
        action.ToolTip(text, generations, prefab);
        if (InOrbit(reader, out var survey) && survey.HasOre && survey.IceText != null)
            text.AppendLine(survey.IceText);
    }

    private static float ReadDistance(float y, DeepMiner miner) =>
        InOrbit(miner, out var survey) ? (survey.HasOre ? y - survey.Bedrock : 0f) : y;

    public void Dispose() => patches.UnpatchSelf();
}
