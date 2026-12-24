using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml.Serialization;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Serialization;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

internal sealed class TidePersistence : IDisposable
{
    private const string Marker = "<?MillerTideState ";
    private const string ArrivalMarker = "<?MillerTideArrivals ";
    private const string SeaweedMarker = "<?MillerTideSeaweed ";
    private const string WinterIceMarker = "<?MillerTideWinterIce ";
    private const string LandingMarker = "<?MillerTideFirstLanding ";
    private const string ExpeditionMarker = "<?MillerTideExpeditions ";
    private const string DepositsMarker = "<?MillerTideImpactOre ";
    private const int MaxDepositsLength = 1024;
    private const string CorrosionMarker = "<?MillerTideCorrosion 1?>";
    private static readonly byte[] CorrosionStamp = Encoding.ASCII.GetBytes("\n" + CorrosionMarker + "\n");
    private const string NoSeasonsMarker = "<?MillerTideSeasons 0?>";
    private static readonly byte[] NoSeasonsStamp = Encoding.ASCII.GetBytes("\n" + NoSeasonsMarker + "\n");
    private const string NoSeepageMarker = "<?MillerTideSeepage 0?>";
    private static readonly byte[] NoSeepageStamp = Encoding.ASCII.GetBytes("\n" + NoSeepageMarker + "\n");
    private const string RodStrikeMarker = "<?MillerTideRodStrikes ";
    private const string LegacyAtmosphereMarker = "<?MillerTideAtmosphere 1?>";
    private const string PollutantMarker = "<?MillerTideAtmosphere 2?>";
    private const string OzoneMarker = "<?MillerTideAtmosphere 3?>";
    private const string OxygenAndSteamMarker = "<?MillerTideAtmosphere 4?>";
    private const string ReducedAcidMarker = "<?MillerTideAtmosphere 5?>";
    private const string AtmosphereMarker = "<?MillerTideAtmosphere 6?>";
    private const string LegacyOutpostMarker = "<?MillerTideOrbitalOutpost 1?>";
    private const string FirstRingMarker = "<?MillerTideOrbitalOutpost 2?>";
    private const string CentralHubMarker = "<?MillerTideOrbitalOutpost 3?>";
    private const string OrbitalOutpostMarker = "<?MillerTideOrbitalOutpost 4?>";
    private const string OpenBerthMarker = "<?MillerTideOrbitalOutpost 5?>";
    private static readonly byte[] AtmosphereStamp = Encoding.ASCII.GetBytes("\n" + AtmosphereMarker + "\n");
    private static readonly byte[] ReducedAcidStamp = Encoding.ASCII.GetBytes("\n" + ReducedAcidMarker + "\n");
    private static readonly byte[] OxygenAndSteamStamp = Encoding.ASCII.GetBytes("\n" + OxygenAndSteamMarker + "\n");
    private static readonly byte[] OzoneStamp = Encoding.ASCII.GetBytes("\n" + OzoneMarker + "\n");
    private static readonly byte[] PollutantStamp = Encoding.ASCII.GetBytes("\n" + PollutantMarker + "\n");
    private static readonly byte[] LegacyAtmosphereStamp = Encoding.ASCII.GetBytes("\n" + LegacyAtmosphereMarker + "\n");
    private static readonly byte[] OrbitalOutpostStamp = Encoding.ASCII.GetBytes("\n" + OrbitalOutpostMarker + "\n");
    private static readonly byte[] OpenBerthStamp = Encoding.ASCII.GetBytes("\n" + OpenBerthMarker + "\n");
    private static readonly byte[] CentralHubStamp = Encoding.ASCII.GetBytes("\n" + CentralHubMarker + "\n");
    private static readonly byte[] FirstRingStamp = Encoding.ASCII.GetBytes("\n" + FirstRingMarker + "\n");
    private static readonly byte[] LegacyOutpostStamp = Encoding.ASCII.GetBytes("\n" + LegacyOutpostMarker + "\n");
    private static readonly OutpostRevision Dock = new(1);
    private static readonly OutpostRevision FirstRing = new(2);
    private static readonly OutpostRevision OriginalHub = new(TideOrbitalOutpost.LayoutVersion);
    // Revision 4 refits the built hub in place. It does not seed the station again.
    private static readonly OutpostRevision CurrentRing = new(4);
    private static readonly OutpostRevision OpenBerth = new(TideOrbitalOutpost.OpenBerthVersion);
    private const ushort OriginalSchemaVersion = 1;
    private const ushort FloodSchemaVersion = 2;
    private const ushort LockerSchemaVersion = 3;
    // Allow the full flood snapshot and 8,192 extra object IDs after Base64 encoding.
    private const int MaximumLockerDrops = 8192;
    private const int MaximumTideTailBytes = 196608;
    private const int MaximumHeaderLength = 512;
    private const int SeaweedSnapshotLength = 32;
    private const int MaximumWinterIceLength = 64;
    private static readonly int MaximumSaveTailBytes = MaximumTideTailBytes + TideRodStormBudget.MaximumSnapshotLength +
        128 + CorrosionStamp.Length + NoSeasonsStamp.Length + NoSeepageStamp.Length +
        5 * MaximumHeaderLength + MaximumWinterIceLength + 4 +
        TideArrivalProtection.MaximumSnapshotLength +
        SeaweedSnapshotLength + MaxDepositsLength + 64 + ExpeditionMarker.Length + 6;
    private const int MaximumSeenPlayers = 1024;
    private const int MaximumSavedWaterCells = 64;

    private static TidePersistence instance;
    private readonly Harmony patches = new Harmony(TidePlugin.ModId + ".persistence");
    private readonly Func<TidePersistedSweepState> captureState;
    private readonly Func<XmlSaveLoad.WorldData, TideAtmosphereUpgrade, bool> upgradeAtmosphere;
    private readonly TideAtmosphereRevision savedWorldTarget;
    private readonly Func<bool> captureOrbitalOutpost;
    private readonly Func<bool> captureOpenBerth;
    private readonly Func<string> captureRodStrikes;
    private readonly ConditionalWeakTable<XmlSaveLoad.WorldData, TidePersistedSweepState> savedStates = new();
    private readonly ConditionalWeakTable<XmlSaveLoad.WorldData, TidePersistedSweepState> loadedStates = new();
    private readonly ConditionalWeakTable<XmlSaveLoad.WorldData, string> savedArrivals = new();
    private readonly ConditionalWeakTable<XmlSaveLoad.WorldData, string> loadedArrivals = new();
    private readonly ConditionalWeakTable<XmlSaveLoad.WorldData, string> worldsWithSeaweed = new();
    private readonly ConditionalWeakTable<XmlSaveLoad.WorldData, string> worldsWithWinterIce = new();
    private readonly ConditionalWeakTable<XmlSaveLoad.WorldData, string> firstLandings = new();
    private readonly ConditionalWeakTable<XmlSaveLoad.WorldData, string> impactOre = new();
    private (object Planet, string State) loadedOre;
    internal Func<string> CaptureDeposits;
    internal string LoadedDeposits => ReferenceEquals(loadedOre.Planet, OrbitalSimulation.System?.PlayerBody)
        ? loadedOre.State : null;
    private (object Planet, string State) seaweed;
    private (OrbitalSimulation System, object Planet, string State) winterIce;
    private readonly ConditionalWeakTable<XmlSaveLoad.WorldData, TideAtmosphereRevision> worldsWithPreset = new();
    private readonly ConditionalWeakTable<XmlSaveLoad.WorldData, OutpostRevision> worldsWithOutpost = new();
    private readonly ConditionalWeakTable<XmlSaveLoad.WorldData, string> worldsWithRodStrikes = new();
    private readonly ConditionalWeakTable<XmlSaveLoad.WorldData, string> worldsWithDives = new();
    private readonly ConditionalWeakTable<XmlSaveLoad.WorldData, string> worldsWithExpeditions = new();
    private readonly ConditionalWeakTable<XmlSaveLoad.WorldData, byte[]> worldsWithCorrosion = new();
    private OrbitalSimulation corrosiveWorld;
    private readonly ConditionalWeakTable<XmlSaveLoad.WorldData, byte[]> worldsWithoutSeasons = new();
    private OrbitalSimulation worldWithoutSeasons;
    private readonly ConditionalWeakTable<XmlSaveLoad.WorldData, byte[]> worldsWithoutSeepage = new();
    private volatile OrbitalSimulation worldWithoutSeepage;
    private (OrbitalSimulation System, int Mask) diveProgress;
    private (OrbitalSimulation System, object Planet, byte Mask) expeditions;
    private (OrbitalSimulation System, TidePersistedSweepState State) loaded;
    private (OrbitalSimulation System, TideAtmosphereRevision Revision) loadedPreset;
    private OrbitalSimulation clientElapsedSystem;
    private (OrbitalSimulation System, int Version) loadedOutpost;
    private (OrbitalSimulation System, string Snapshot) loadedRodStrikes;

    private sealed class OutpostRevision
    {
        internal readonly int Version;
        internal OutpostRevision(int version) => Version = version;
    }

    internal TidePersistence(Func<TidePersistedSweepState> captureState,
        Func<XmlSaveLoad.WorldData, TideAtmosphereUpgrade, bool> upgradeAtmosphere,
        Func<bool> captureOrbitalOutpost = null, Func<string> captureRodStrikes = null,
        Func<bool> captureOpenBerth = null, string[] launchArguments = null)
    {
        this.captureState = captureState;
        this.upgradeAtmosphere = upgradeAtmosphere;
        launchArguments ??= Environment.GetCommandLineArgs();
        // Only the host reads saved atmospheres. New worlds always start from the current XML.
        savedWorldTarget = Array.Exists(launchArguments, static arg =>
            string.Equals(arg, "-MillerTideLowOxygen", StringComparison.OrdinalIgnoreCase))
            ? TideAtmosphereRevision.Current : TideAtmosphereRevision.ReducedAcid;
        this.captureOrbitalOutpost = captureOrbitalOutpost;
        this.captureOpenBerth = captureOpenBerth;
        this.captureRodStrikes = captureRodStrikes;
        instance = this;
        try
        {
            var saveArchiveWriter = typeof(SaveHelper).GetNestedTypes(BindingFlags.NonPublic)
                .SelectMany(static type => type.GetMethods(AccessTools.allDeclared))
                .Single(method => method.Name.StartsWith("<Save>b__", StringComparison.Ordinal) &&
                    method.ReturnType == typeof(void) && method.GetParameters().Length == 0);
            patches.Patch(saveArchiveWriter, transpiler: new HarmonyMethod(typeof(TidePersistence), nameof(PatchArchiveWriter)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(XmlSaveLoad), nameof(XmlSaveLoad.GetWorldData)),
                postfix: new HarmonyMethod(typeof(TidePersistence), nameof(CaptureWorld)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(XmlSerialization), nameof(XmlSerialization.Deserialize),
                    new[] { typeof(XmlSerializer), typeof(string) }),
                postfix: new HarmonyMethod(typeof(TidePersistence), nameof(ReadWorld)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(OrbitalSimulation), nameof(OrbitalSimulation.DeserializeSave)),
                postfix: new HarmonyMethod(typeof(TidePersistence), nameof(MarkLoadedState)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(OrbitalSimulation), nameof(OrbitalSimulation.DeserializeOnJoin)),
                prefix: new HarmonyMethod(typeof(TidePersistence), nameof(MarkClientClockUnready)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(OrbitalSimulation), nameof(OrbitalSimulation.DeserializeDeltaState)),
                postfix: new HarmonyMethod(typeof(TidePersistence), nameof(MarkClientClockReady)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal bool ClientElapsedReady => !NetworkManager.IsClient ||
        (clientElapsedSystem != null && ReferenceEquals(clientElapsedSystem, OrbitalSimulation.System));

    internal int OrbitalOutpostVersion => loadedOutpost.System != null &&
        ReferenceEquals(loadedOutpost.System, OrbitalSimulation.System) ? loadedOutpost.Version : 0;

    internal static bool CorrosionEnabled
    {
        get => instance?.corrosiveWorld != null && ReferenceEquals(instance.corrosiveWorld, OrbitalSimulation.System);
        set
        {
            if (instance != null)
                instance.corrosiveWorld = value ? OrbitalSimulation.System : null;
        }
    }

    // This is the saved choice. Session overrides belong to TideSeasonSettings.
    internal static bool SeasonsEnabled
    {
        get => instance?.worldWithoutSeasons == null || !ReferenceEquals(instance.worldWithoutSeasons, OrbitalSimulation.System);
        set
        {
            if (instance != null)
                instance.worldWithoutSeasons = value ? null : OrbitalSimulation.System;
        }
    }

    // The atmosphere worker reads the current world's opt-out while the host can change it.
    internal static bool SeepageEnabled => instance?.worldWithoutSeepage is not { } disabled ||
        !ReferenceEquals(disabled, OrbitalSimulation.System);

    internal static void SetSeepage(bool enabled)
    {
        if (instance is { } owner)
            owner.worldWithoutSeepage = enabled ? null : OrbitalSimulation.System;
    }

    internal int DiveProgress
    {
        get => ReferenceEquals(diveProgress.System, OrbitalSimulation.System) ? diveProgress.Mask : 0;
        set => diveProgress = (OrbitalSimulation.System, value);
    }

    internal int ExpeditionMask => GameManager.RunSimulation && expeditions.System != null &&
        ReferenceEquals(expeditions.System, OrbitalSimulation.System) &&
        ReferenceEquals(expeditions.Planet, expeditions.System.PlayerBody) ? expeditions.Mask : 0;

    // Only the host provisions sites. Salvaging the last piece must never
    // clear the receipt, even if no current expedition is active at save time.
    internal void RecordExpeditions(int mask)
    {
        int bits = mask & byte.MaxValue;
        if (bits == 0 || !GameManager.RunSimulation || OrbitalSimulation.System is not { } system) return;
        expeditions = (system, system.PlayerBody, (byte)(ExpeditionMask | bits));
    }

    internal string SeaweedProgress
    {
        get => ReferenceEquals(seaweed.Planet, OrbitalSimulation.System?.PlayerBody) ? seaweed.State : null;
        set => seaweed = (OrbitalSimulation.System?.PlayerBody, value);
    }

    internal string WinterIceProgress
    {
        get => winterIce.System != null && ReferenceEquals(winterIce.System, OrbitalSimulation.System) &&
            ReferenceEquals(winterIce.Planet, winterIce.System.PlayerBody) ? winterIce.State : null;
        set => winterIce = ValidIceSnapshot(value)
            ? (OrbitalSimulation.System, OrbitalSimulation.System?.PlayerBody, value) : default;
    }

    // Keep the snapshot inside its XML processing instruction.
    private static bool ValidIceSnapshot(string value) =>
        value is { Length: > 0 and <= MaximumWinterIceLength } && !value.Contains("?>") &&
        value.All(static c => c >= ' ' && c <= '~');

    internal bool TryTakeLoadedState(out TidePersistedSweepState state)
    {
        state = ReferenceEquals(loaded.System, OrbitalSimulation.System) ? loaded.State : null;
        loaded = default;
        return state != null;
    }

    internal string TakeLoadedRodStrikes()
    {
        string snapshot = ReferenceEquals(loadedRodStrikes.System, OrbitalSimulation.System) ? loadedRodStrikes.Snapshot : null;
        loadedRodStrikes = default;
        return snapshot;
    }

    private static void MarkClientClockUnready()
    {
        if (instance != null)
            instance.clientElapsedSystem = null;
    }

    private static void MarkClientClockReady()
    {
        if (instance != null && NetworkManager.IsClient)
            instance.clientElapsedSystem = OrbitalSimulation.System;
    }

    private static void CaptureWorld(XmlSaveLoad.WorldData __result)
    {
        if (instance == null || !IsTideWorld(__result) || !GameManager.RunSimulation)
            return;

        // Snapshot the options here. The archive writer may finish after switching worlds.
        if (CorrosionEnabled)
            instance.worldsWithCorrosion.GetValue(__result, static _ => CorrosionStamp);
        if (!SeasonsEnabled)
            instance.worldsWithoutSeasons.GetValue(__result, static _ => NoSeasonsStamp);
        if (!SeepageEnabled)
            instance.worldsWithoutSeepage.GetValue(__result, static _ => NoSeepageStamp);
        else
            instance.worldsWithoutSeepage.Remove(__result);
        int sites = instance.ExpeditionMask;
        if (sites != 0)
            instance.worldsWithExpeditions.GetValue(__result, _ => sites.ToString("X2"));

        // Retain the loaded revision for grandfathered saves and any unsuccessful upgrade.
        var loadedPreset = instance.loadedPreset;
        var preset = loadedPreset.System != null && ReferenceEquals(loadedPreset.System, OrbitalSimulation.System)
            ? loadedPreset.Revision : TideAtmosphereRevision.Current;
        if (preset != TideAtmosphereRevision.Original)
            instance.worldsWithPreset.GetValue(__result, _ => preset);

        // Players can arrive before the first sweep. Capture their clocks independently.
        try
        {
            string arrivals = TideArrivalProtection.Capture(__result);
            if (arrivals is { Length: > 0 and <= TideArrivalProtection.MaximumSnapshotLength })
                instance.savedArrivals.GetValue(__result, _ => arrivals);
        }
        catch (Exception error)
        {
            Debug.LogWarning($"Miller's Tide could not save arrival protection: {error.Message}");
        }

        try
        {
            if (instance.SeaweedProgress is { Length: SeaweedSnapshotLength } harvest)
                instance.worldsWithSeaweed.GetValue(__result, _ => harvest);
            if (instance.WinterIceProgress is string ice)
                instance.worldsWithWinterIce.GetValue(__result, _ => ice);
            if (instance.CaptureDeposits?.Invoke() is { Length: > 0 and <= MaxDepositsLength } ore)
                instance.impactOre.GetValue(__result, _ => ore);
            long moon = TideFirstLanding.MoonId, planet = TideFirstLanding.PlanetId;
            if (moon > 0 || planet > 0)
                instance.firstLandings.GetValue(__result, _ => $"{moon:X16}{planet:X16}");
            int mask = instance.DiveProgress;
            if (mask != 0)
                instance.worldsWithDives.GetValue(__result, _ => TideDivePlan.Stamp(mask));
            int revision = instance.OrbitalOutpostVersion;
            if (revision >= CurrentRing.Version || (revision < OriginalHub.Version && instance.captureOrbitalOutpost?.Invoke() == true))
            {
                // Keep revision 4 until a busy legacy dock is clear and has actually been removed.
                if (revision >= OpenBerth.Version || instance.captureOpenBerth?.Invoke() == true)
                    instance.worldsWithOutpost.GetValue(__result, static _ => OpenBerth);
                else
                    instance.worldsWithOutpost.GetValue(__result, static _ => CurrentRing);
            }
            else if (revision == OriginalHub.Version)
                instance.worldsWithOutpost.GetValue(__result, static _ => OriginalHub);
            else if (revision == FirstRing.Version)
                instance.worldsWithOutpost.GetValue(__result, static _ => FirstRing);
            else if (revision == Dock.Version)
                instance.worldsWithOutpost.GetValue(__result, static _ => Dock);
            string rodStrikes = instance.captureRodStrikes?.Invoke();
            if (rodStrikes is { Length: > 0 and <= TideRodStormBudget.MaximumSnapshotLength })
                instance.worldsWithRodStrikes.GetValue(__result, _ => rodStrikes);
            var state = instance.captureState();
            if (state != null)
                instance.savedStates.Add(__result, state);
        }
        catch (Exception error)
        {
            LogStateError("capturing", error);
        }
    }

    private static IEnumerable<CodeInstruction> PatchArchiveWriter(IEnumerable<CodeInstruction> instructions)
    {
        var nativeSerialize = AccessTools.Method(typeof(XmlSerializer), nameof(XmlSerializer.Serialize),
            new[] { typeof(Stream), typeof(object) });
        var appendState = AccessTools.DeclaredMethod(typeof(TidePersistence), nameof(SerializeWithTideState));
        var result = new List<CodeInstruction>(instructions);
        int matches = 0;
        foreach (var instruction in result)
        {
            if (!instruction.Calls(nativeSerialize))
                continue;
            instruction.opcode = OpCodes.Call;
            instruction.operand = appendState;
            matches++;
        }

        if (matches != 2)
            throw new InvalidOperationException("Stationeers changed its world archive XML writer.");
        return result;
    }

    private static void WriteWorldIdentity(BinaryWriter writer, XmlSaveLoad.WorldData world)
    {
        writer.Write(world.Id ?? string.Empty);
        writer.Write(world.DateTime);
        writer.Write(world.CelestialData.AccumulatedTime.Value);
        writer.Write(world.CelestialData.SimulationTime.Value);
    }

    // SaveHelper assigns a new save's ID after GetWorldData. Bind the record to
    // the final ID and both saved clocks on the archive thread, like the sweep.
    private static string SnapshotHeader(XmlSaveLoad.WorldData world, string marker)
    {
        if (string.IsNullOrWhiteSpace(world.Id) ||
            world.CelestialData?.AccumulatedTime?.Value is not double elapsed || !TideSchedule.TryGetElapsedTime(elapsed, out _) ||
            world.CelestialData.SimulationTime?.Value is not double phase || !TideSchedule.IsFinite(phase))
            return null;
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        WriteWorldIdentity(writer, world);
        string header = marker + Convert.ToBase64String(bytes.ToArray()) + " ";
        return header.Length <= MaximumHeaderLength ? header : null;
    }

    private static void SerializeWithTideState(XmlSerializer serializer, Stream stream, object value)
    {
        byte[] extension = null;
        TidePersistence owner = instance;
        if (value is XmlSaveLoad.WorldData world && owner != null && owner.savedStates.TryGetValue(world, out var state))
        {
            try
            {
                using var payload = new MemoryStream();
                using var writer = new BinaryWriter(payload, Encoding.UTF8, leaveOpen: true);
                bool hasDrops = state.Wave.LockerDropIds.Length > 0;
                bool hasFloodState = hasDrops || state.Wave.FloodedCells.Length > 0 || state.Wave.FloodDamagedPrinterIds.Length > 0;
                writer.Write(hasDrops ? LockerSchemaVersion : hasFloodState ? FloodSchemaVersion : OriginalSchemaVersion);
                WriteWorldIdentity(writer, world);
                writer.Write(state.Frame.WorldSeconds);
                writer.Write(state.Frame.Pass);
                writer.Write(state.Frame.PassedSeconds);
                writer.Write(state.Frame.SunsetInterval);
                writer.Write(state.ImpactPass);
                WriteIds(writer, state.Wave.PlayerSeenIds);
                WriteIds(writer, state.Wave.PlayerHitIds);
                WriteCells(writer, state.Wave.WetCells);
                WriteCells(writer, state.Wave.SurgeCells);
                writer.Write(state.Wave.PendingBreaches.Length);
                foreach (var breach in state.Wave.PendingBreaches)
                {
                    WriteCell(writer, breach.Cell);
                    writer.Write(breach.AttemptsLeft);
                }
                if (hasFloodState)
                {
                    writer.Write(state.Wave.FloodedCells.Length);
                    foreach (var held in state.Wave.FloodedCells)
                    {
                        WriteCell(writer, held.Cell);
                        writer.Write(held.ReleaseFront);
                    }
                    WriteIds(writer, state.Wave.FloodDamagedPrinterIds);
                }
                if (hasDrops)
                    WriteIds(writer, state.Wave.LockerDropIds, MaximumLockerDrops);
                writer.Flush();
                extension = Encoding.ASCII.GetBytes("\n" + Marker + Convert.ToBase64String(payload.ToArray()) + "?>\n");
                if (extension.Length > MaximumTideTailBytes - AtmosphereStamp.Length - ReducedAcidStamp.Length - OxygenAndSteamStamp.Length -
                    OzoneStamp.Length - PollutantStamp.Length - LegacyAtmosphereStamp.Length -
                    OpenBerthStamp.Length - OrbitalOutpostStamp.Length - CentralHubStamp.Length - FirstRingStamp.Length - LegacyOutpostStamp.Length)
                    throw new InvalidDataException("The tide snapshot exceeds its archive limit.");
            }
            catch (Exception error)
            {
                extension = null;
                LogStateError("writing", error);
            }
        }

        serializer.Serialize(stream, value);
        // A processing instruction after the root is valid XML. The native reader ignores it and
        // the archive's normal transaction keeps the tide state with its specific world snapshot.
        // Keep the tide record last so it can be located from the end of the archive XML.
        if (value is XmlSaveLoad.WorldData worldData && owner != null)
        {
            if (owner.impactOre.TryGetValue(worldData, out var ore) &&
                SnapshotHeader(worldData, DepositsMarker) is string oreHeader)
            {
                byte[] stamp = Encoding.ASCII.GetBytes($"\n{oreHeader}{ore}?>\n");
                stream.Write(stamp, 0, stamp.Length);
            }
            if (owner.firstLandings.TryGetValue(worldData, out var pads) &&
                SnapshotHeader(worldData, LandingMarker) is string padHeader)
            {
                byte[] stamp = Encoding.ASCII.GetBytes($"\n{padHeader}{pads}?>\n");
                stream.Write(stamp, 0, stamp.Length);
            }
            if (owner.worldsWithSeaweed.TryGetValue(worldData, out var harvest) &&
                SnapshotHeader(worldData, SeaweedMarker) is string seaweedHeader)
            {
                byte[] stamp = Encoding.ASCII.GetBytes($"\n{seaweedHeader}{harvest}?>\n");
                stream.Write(stamp, 0, stamp.Length);
            }
            if (owner.worldsWithWinterIce.TryGetValue(worldData, out var ice) &&
                SnapshotHeader(worldData, WinterIceMarker) is string iceHeader)
            {
                byte[] stamp = Encoding.ASCII.GetBytes($"\n{iceHeader}{ice}?>\n");
                stream.Write(stamp, 0, stamp.Length);
            }
            if (owner.savedArrivals.TryGetValue(worldData, out var arrivals) && SnapshotHeader(worldData, ArrivalMarker) is string header)
            {
                byte[] stamp = Encoding.ASCII.GetBytes($"\n{header}{arrivals}?>\n");
                stream.Write(stamp, 0, stamp.Length);
            }
            if (owner.worldsWithCorrosion.TryGetValue(worldData, out var corrosion))
                stream.Write(corrosion, 0, corrosion.Length);
            if (owner.worldsWithoutSeasons.TryGetValue(worldData, out var seasons))
                stream.Write(seasons, 0, seasons.Length);
            if (owner.worldsWithoutSeepage.TryGetValue(worldData, out var seepage))
                stream.Write(seepage, 0, seepage.Length);
            if (owner.worldsWithExpeditions.TryGetValue(worldData, out var expeditions))
            {
                byte[] stamp = Encoding.ASCII.GetBytes($"\n{ExpeditionMarker}{expeditions}?>\n");
                stream.Write(stamp, 0, stamp.Length);
            }
            if (owner.worldsWithDives.TryGetValue(worldData, out var sites))
            {
                byte[] stamp = Encoding.ASCII.GetBytes(sites);
                stream.Write(stamp, 0, stamp.Length);
            }
            if (owner.worldsWithRodStrikes.TryGetValue(worldData, out var rodStrikes))
            {
                byte[] stamp = Encoding.ASCII.GetBytes($"\n{RodStrikeMarker}{rodStrikes}?>\n");
                stream.Write(stamp, 0, stamp.Length);
            }
            if (owner.worldsWithOutpost.TryGetValue(worldData, out var outpost))
            {
                stream.Write(LegacyOutpostStamp, 0, LegacyOutpostStamp.Length);
                if (outpost.Version >= FirstRing.Version)
                    stream.Write(FirstRingStamp, 0, FirstRingStamp.Length);
                if (outpost.Version >= OriginalHub.Version)
                    stream.Write(CentralHubStamp, 0, CentralHubStamp.Length);
                if (outpost.Version >= CurrentRing.Version)
                    stream.Write(OrbitalOutpostStamp, 0, OrbitalOutpostStamp.Length);
                if (outpost.Version >= OpenBerth.Version)
                    stream.Write(OpenBerthStamp, 0, OpenBerthStamp.Length);
            }
            if (owner.worldsWithPreset.TryGetValue(worldData, out var preset))
            {
                stream.Write(LegacyAtmosphereStamp, 0, LegacyAtmosphereStamp.Length);
                if (preset.Version >= TideAtmosphereRevision.Pollutant.Version)
                    stream.Write(PollutantStamp, 0, PollutantStamp.Length);
                if (preset.Version >= TideAtmosphereRevision.ReducedOzone.Version)
                    stream.Write(OzoneStamp, 0, OzoneStamp.Length);
                if (preset.Version >= TideAtmosphereRevision.OxygenAndSteam.Version)
                    stream.Write(OxygenAndSteamStamp, 0, OxygenAndSteamStamp.Length);
                if (preset.Version >= TideAtmosphereRevision.ReducedAcid.Version)
                    stream.Write(ReducedAcidStamp, 0, ReducedAcidStamp.Length);
                if (preset == TideAtmosphereRevision.Current)
                    stream.Write(AtmosphereStamp, 0, AtmosphereStamp.Length);
            }
        }
        if (extension != null)
            stream.Write(extension, 0, extension.Length);
    }

    private static void ReadWorld(string __1, object __result)
    {
        if (instance == null || GameManager.GameState != GameState.Loading ||
            __result is not XmlSaveLoad.WorldData world || !IsTideWorld(world) || !GameManager.RunSimulation)
            return;

        string tail;
        try
        {
            tail = ReadTail(__1);
        }
        catch (Exception error)
        {
            // If the archive cannot be checked, do not replenish previously salvaged ruins.
            TideLunarLayoutLoader.OnRead(world);
            instance.worldsWithDives.GetValue(world, _ => TideDivePlan.Stamp(TideDivePlan.All));
            instance.worldsWithExpeditions.GetValue(world, static _ => "FF");
            LogStateError("reading", error);
            return;
        }

        if (tail.IndexOf(DepositsMarker, StringComparison.Ordinal) >= 0 && SnapshotHeader(world, DepositsMarker) is string oreHeader &&
            ReadSnapshot(tail, oreHeader, MaxDepositsLength) is string ore)
            instance.impactOre.GetValue(world, _ => ore);
        string landing = null;
        if (tail.IndexOf(LandingMarker, StringComparison.Ordinal) >= 0 && SnapshotHeader(world, LandingMarker) is string padHeader &&
            ReadSnapshot(tail, padHeader, 32) is { Length: 32 } pads)
        {
            landing = pads;
            instance.firstLandings.GetValue(world, _ => pads);
        }
        TideLunarLayoutLoader.OnRead(world, landing);
        if (tail.IndexOf(SeaweedMarker, StringComparison.Ordinal) >= 0 && SnapshotHeader(world, SeaweedMarker) is string seaweedHeader &&
            ReadSnapshot(tail, seaweedHeader, SeaweedSnapshotLength) is { Length: SeaweedSnapshotLength } harvest)
            instance.worldsWithSeaweed.GetValue(world, _ => harvest);
        if (tail.IndexOf(WinterIceMarker, StringComparison.Ordinal) >= 0 && SnapshotHeader(world, WinterIceMarker) is string iceHeader &&
            ReadSnapshot(tail, iceHeader, MaximumWinterIceLength) is string ice && ValidIceSnapshot(ice))
            instance.worldsWithWinterIce.GetValue(world, _ => ice);
        if (tail.IndexOf(ArrivalMarker, StringComparison.Ordinal) >= 0 && SnapshotHeader(world, ArrivalMarker) is string header &&
            ReadSnapshot(tail, header, TideArrivalProtection.MaximumSnapshotLength) is string arrivals)
            instance.loadedArrivals.GetValue(world, _ => arrivals);
        if (tail.IndexOf(CorrosionMarker, StringComparison.Ordinal) >= 0)
            instance.worldsWithCorrosion.GetValue(world, static _ => CorrosionStamp);
        if (tail.IndexOf(NoSeasonsMarker, StringComparison.Ordinal) >= 0)
            instance.worldsWithoutSeasons.GetValue(world, static _ => NoSeasonsStamp);
        if (tail.IndexOf(NoSeepageMarker, StringComparison.Ordinal) >= 0)
            instance.worldsWithoutSeepage.GetValue(world, static _ => NoSeepageStamp);
        if (tail.IndexOf(ExpeditionMarker, StringComparison.Ordinal) >= 0)
            instance.worldsWithExpeditions.GetValue(world, _ => ReadSnapshot(tail, ExpeditionMarker, 2) ?? "FF");
        int mask = TideDivePlan.ReadStamp(tail);
        if (mask != 0)
            instance.worldsWithDives.GetValue(world, _ => TideDivePlan.Stamp(mask));
        if (tail.IndexOf(OpenBerthMarker, StringComparison.Ordinal) >= 0)
            instance.worldsWithOutpost.GetValue(world, static _ => OpenBerth);
        else if (tail.IndexOf(OrbitalOutpostMarker, StringComparison.Ordinal) >= 0)
            instance.worldsWithOutpost.GetValue(world, static _ => CurrentRing);
        else if (tail.IndexOf(CentralHubMarker, StringComparison.Ordinal) >= 0)
        {
            bool refitted = false;
            try
            {
                refitted = TideStationRetrofit.CorrectOrientations(world);
            }
            catch (Exception error)
            {
                Debug.LogWarning($"Miller's Tide could not apply the saved Endurance orientation correction: {error.Message}");
            }
            instance.worldsWithOutpost.GetValue(world, _ => refitted ? CurrentRing : OriginalHub);
        }
        else if (tail.IndexOf(FirstRingMarker, StringComparison.Ordinal) >= 0)
        {
            instance.worldsWithOutpost.GetValue(world, static _ => FirstRing);
            try
            {
                TideStationRetrofit.UpgradeUtilityFittings(world);
            }
            catch (Exception error)
            {
                Debug.LogWarning($"Miller's Tide could not refit the saved Endurance utility lines: {error.Message}");
            }
        }
        else if (tail.IndexOf(LegacyOutpostMarker, StringComparison.Ordinal) >= 0)
            instance.worldsWithOutpost.GetValue(world, static _ => Dock);

        // Superstorms use the shared surface clock. Only the live strike
        // scheduler knows whether either kind of storm is still running.
        string rodSnapshot = ReadSnapshot(tail, RodStrikeMarker, TideRodStormBudget.MaximumSnapshotLength);
        if (rodSnapshot != null)
            instance.worldsWithRodStrikes.GetValue(world, _ => rodSnapshot);

        try
        {
            var state = ReadState(tail, world);
            if (state != null)
                instance.loadedStates.Add(world, state);
        }
        catch (Exception error)
        {
            LogStateError("reading", error);
        }

        try
        {
            if (instance.worldsWithPreset.TryGetValue(world, out _))
                return;
            TideAtmosphereRevision revision = ReadAtmosphereRevision(tail);
            if (revision != TideAtmosphereRevision.Original)
                instance.worldsWithPreset.Add(world, revision);
            var upgrade = new TideAtmosphereUpgrade(revision, instance.savedWorldTarget);
            if (upgrade.Needed && instance.upgradeAtmosphere(world, upgrade))
            {
                instance.worldsWithPreset.Remove(world);
                instance.worldsWithPreset.Add(world, upgrade.Target);
            }
        }
        catch (Exception error)
        {
            Debug.LogWarning($"Miller's Tide could not update the saved outdoor atmosphere: {error.Message}");
        }
    }

    private static TideAtmosphereRevision ReadAtmosphereRevision(string tail)
    {
        if (tail.IndexOf(AtmosphereMarker, StringComparison.Ordinal) >= 0)
            return TideAtmosphereRevision.Current;
        if (tail.IndexOf(ReducedAcidMarker, StringComparison.Ordinal) >= 0)
            return TideAtmosphereRevision.ReducedAcid;
        if (tail.IndexOf(OxygenAndSteamMarker, StringComparison.Ordinal) >= 0)
            return TideAtmosphereRevision.OxygenAndSteam;
        if (tail.IndexOf(OzoneMarker, StringComparison.Ordinal) >= 0)
            return TideAtmosphereRevision.ReducedOzone;
        if (tail.IndexOf(PollutantMarker, StringComparison.Ordinal) >= 0)
            return TideAtmosphereRevision.Pollutant;
        return tail.IndexOf(LegacyAtmosphereMarker, StringComparison.Ordinal) >= 0
            ? TideAtmosphereRevision.LegacyGases : TideAtmosphereRevision.Original;
    }

    private static string ReadSnapshot(string tail, string marker, int limit)
    {
        int start = tail.LastIndexOf(marker, StringComparison.Ordinal);
        if (start < 0)
            return null;
        start += marker.Length;
        int length = tail.IndexOf("?>", start, StringComparison.Ordinal) - start;
        return length > 0 && length <= limit ? tail.Substring(start, length) : null;
    }

    private static void MarkLoadedState(XmlSaveLoad.WorldData __0)
    {
        if (instance != null)
        {
            CorrosionEnabled = IsTideWorld(__0) && instance.worldsWithCorrosion.TryGetValue(__0, out _);
            SeasonsEnabled = !IsTideWorld(__0) || !instance.worldsWithoutSeasons.TryGetValue(__0, out _);
            SetSeepage(!IsTideWorld(__0) || !instance.worldsWithoutSeepage.TryGetValue(__0, out _));
            instance.WinterIceProgress = IsTideWorld(__0) && instance.worldsWithWinterIce.TryGetValue(__0, out var ice)
                ? ice : null;
            instance.loadedOre = IsTideWorld(__0) && instance.impactOre.TryGetValue(__0, out var ore)
                ? (OrbitalSimulation.System?.PlayerBody, ore) : default;
            instance.SeaweedProgress = IsTideWorld(__0) && instance.worldsWithSeaweed.TryGetValue(__0, out var harvest)
                ? harvest : null;
            instance.loaded = __0 != null && instance.loadedStates.TryGetValue(__0, out var state)
                ? (OrbitalSimulation.System, state) : default;
            instance.loadedRodStrikes = __0 != null && instance.worldsWithRodStrikes.TryGetValue(__0, out var strikes)
                ? (OrbitalSimulation.System, strikes) : default;
            instance.loadedPreset = default;
            if (IsTideWorld(__0))
            {
                instance.worldsWithPreset.TryGetValue(__0, out var preset);
                if (preset != TideAtmosphereRevision.Current)
                    instance.loadedPreset = (OrbitalSimulation.System, preset ?? TideAtmosphereRevision.Original);
            }
            instance.loadedOutpost = IsTideWorld(__0) && instance.worldsWithOutpost.TryGetValue(__0, out var outpost)
                ? (OrbitalSimulation.System, outpost.Version) : default;
            TideFirstLanding.MoonId = TideFirstLanding.PlanetId = 0;
            if (IsTideWorld(__0) && instance.firstLandings.TryGetValue(__0, out var pads) &&
                long.TryParse(pads.Substring(0, 16), System.Globalization.NumberStyles.HexNumber, null, out long moon) &&
                long.TryParse(pads.Substring(16), System.Globalization.NumberStyles.HexNumber, null, out long planet) &&
                moon >= 0 && planet >= 0)
            {
                TideFirstLanding.MoonId = moon;
                TideFirstLanding.PlanetId = planet;
            }
            instance.DiveProgress = __0 != null && instance.worldsWithDives.TryGetValue(__0, out var stamp)
                ? TideDivePlan.ReadStamp(stamp) : 0;
            instance.expeditions = default;
            if (IsTideWorld(__0) && instance.worldsWithExpeditions.TryGetValue(__0, out var sites))
            {
                // A missing marker is a pre-expedition save. For a damaged
                // marker follow the dive ruins policy and avoid duplicate loot.
                instance.RecordExpeditions(sites.Length == 2 && byte.TryParse(sites,
                    System.Globalization.NumberStyles.AllowHexSpecifier, null, out byte mask) ? mask : byte.MaxValue);
            }
            try
            {
                TideArrivalProtection.Restore(GameManager.RunSimulation && IsTideWorld(__0) &&
                    instance.loadedArrivals.TryGetValue(__0, out var arrivals) ? arrivals : null);
            }
            catch (Exception error)
            {
                Debug.LogWarning($"Miller's Tide could not restore arrival protection: {error.Message}");
            }
        }
    }

    private static string ReadTail(string path)
    {
        using var stream = File.OpenRead(path);
        int length = (int)Math.Min(stream.Length, MaximumSaveTailBytes);
        stream.Seek(-length, SeekOrigin.End);
        using var binary = new BinaryReader(stream);
        return Encoding.UTF8.GetString(binary.ReadBytes(length)).TrimEnd();
    }

    private static TidePersistedSweepState ReadState(string tail, XmlSaveLoad.WorldData world)
    {
        int start = tail.LastIndexOf(Marker, StringComparison.Ordinal);
        if (start < 0 || !tail.EndsWith("?>", StringComparison.Ordinal))
            return null;
        start += Marker.Length;
        using var content = new MemoryStream(Convert.FromBase64String(tail.Substring(start, tail.Length - start - 2)));
        using var reader = new BinaryReader(content);
        ushort schemaVersion = reader.ReadUInt16();
        if (schemaVersion is not (OriginalSchemaVersion or FloodSchemaVersion or LockerSchemaVersion) ||
            reader.ReadString() != (world.Id ?? string.Empty) ||
            reader.ReadInt64() != world.DateTime ||
            reader.ReadDouble() != world.CelestialData?.AccumulatedTime?.Value ||
            reader.ReadDouble() != world.CelestialData?.SimulationTime?.Value)
            return null;

        double elapsed = reader.ReadDouble();
        long pass = reader.ReadInt64();
        double passed = reader.ReadDouble();
        double interval = reader.ReadDouble();
        long impactPass = reader.ReadInt64();
        if (!TideSchedule.TryGetElapsedTime(elapsed, out _) || !TideSchedule.IsFinite(passed) ||
            !TideSchedule.IsFinite(interval) || interval <= 0d || elapsed > world.CelestialData.AccumulatedTime.Value)
            return null;

        var wave = new TidePersistedWaveState
        {
            PlayerSeenIds = ReadIds(reader, MaximumSeenPlayers),
            PlayerHitIds = ReadIds(reader, MaximumSeenPlayers),
            WetCells = ReadCells(reader),
            SurgeCells = ReadCells(reader),
            PendingBreaches = new TidePersistedBreach[ReadCount(reader, MaximumSavedWaterCells)]
        };
        for (int i = 0; i < wave.PendingBreaches.Length; i++)
        {
            var cell = ReadCell(reader);
            wave.PendingBreaches[i] = new TidePersistedBreach(cell, ReadCount(reader, 64));
        }
        if (schemaVersion >= FloodSchemaVersion)
        {
            wave.FloodedCells = new TidePersistedFloodCell[ReadCount(reader, WaveImpact.MaximumFloodedCells)];
            for (int i = 0; i < wave.FloodedCells.Length; i++)
            {
                TidePersistedCell cell = ReadCell(reader);
                float releaseFront = reader.ReadSingle();
                if (!TideSchedule.IsFinite(releaseFront) || releaseFront < -TideSchedule.HalfReach ||
                    releaseFront > TideSchedule.HalfReach + TideSchedule.MaximumTailReach)
                    throw new InvalidDataException("The room flood release is outside the wave's reach.");
                wave.FloodedCells[i] = new TidePersistedFloodCell(cell, releaseFront);
            }
            wave.FloodDamagedPrinterIds = ReadIds(reader, WaveImpact.MaximumFloodDamagedPrinters);
        }
        if (schemaVersion == LockerSchemaVersion)
            wave.LockerDropIds = ReadIds(reader, MaximumLockerDrops);
        if (content.Position != content.Length)
            return null;
        return new TidePersistedSweepState
        {
            Frame = new TideSchedule.Frame(elapsed, pass, passed, interval),
            ImpactPass = impactPass,
            Wave = wave
        };
    }

    private static bool IsTideWorld(XmlSaveLoad.WorldData world) => world?.WorldSetting?.Id == TidePlugin.WorldId;

    private static void WriteIds(BinaryWriter writer, long[] ids, int maximum = int.MaxValue)
    {
        int count = Math.Min(ids.Length, maximum);
        writer.Write(count);
        for (int i = 0; i < count; i++)
            writer.Write(ids[i]);
    }

    private static long[] ReadIds(BinaryReader reader, int maximum)
    {
        var result = new long[ReadCount(reader, maximum)];
        for (int i = 0; i < result.Length; i++)
            result[i] = reader.ReadInt64();
        return result;
    }

    private static void WriteCells(BinaryWriter writer, TidePersistedCell[] cells)
    {
        writer.Write(cells.Length);
        foreach (var cell in cells)
            WriteCell(writer, cell);
    }

    private static TidePersistedCell[] ReadCells(BinaryReader reader)
    {
        var result = new TidePersistedCell[ReadCount(reader, MaximumSavedWaterCells)];
        for (int i = 0; i < result.Length; i++)
            result[i] = ReadCell(reader);
        return result;
    }

    private static void WriteCell(BinaryWriter writer, TidePersistedCell cell)
    {
        writer.Write(cell.X);
        writer.Write(cell.Y);
        writer.Write(cell.Z);
    }

    private static TidePersistedCell ReadCell(BinaryReader reader) =>
        new TidePersistedCell(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());

    private static int ReadCount(BinaryReader reader, int maximum)
    {
        int count = reader.ReadInt32();
        if (count < 0 || count > maximum)
            throw new InvalidDataException("The tide snapshot count is outside its limits.");
        return count;
    }

    private static void LogStateError(string operation, Exception error) =>
        Debug.LogWarning($"Miller's Tide skipped {operation} its saved wave state: {error.Message}");

    public void Dispose()
    {
        patches.UnpatchSelf();
        if (ReferenceEquals(instance, this))
            instance = null;
    }
}

internal sealed class TidePersistedSweepState
{
    internal TideSchedule.Frame Frame;
    internal long ImpactPass;
    internal TidePersistedWaveState Wave;
}

internal sealed class TidePersistedWaveState
{
    internal long[] LockerDropIds = Array.Empty<long>();
    internal long[] PlayerSeenIds = Array.Empty<long>();
    internal long[] PlayerHitIds = Array.Empty<long>();
    internal TidePersistedCell[] WetCells = Array.Empty<TidePersistedCell>();
    internal TidePersistedCell[] SurgeCells = Array.Empty<TidePersistedCell>();
    internal TidePersistedBreach[] PendingBreaches = Array.Empty<TidePersistedBreach>();
    internal TidePersistedFloodCell[] FloodedCells = Array.Empty<TidePersistedFloodCell>();
    internal long[] FloodDamagedPrinterIds = Array.Empty<long>();
}

internal readonly struct TidePersistedCell
{
    internal readonly int X;
    internal readonly int Y;
    internal readonly int Z;

    internal TidePersistedCell(int x, int y, int z)
    {
        X = x;
        Y = y;
        Z = z;
    }
}

internal readonly struct TidePersistedBreach
{
    internal readonly TidePersistedCell Cell;
    internal readonly int AttemptsLeft;

    internal TidePersistedBreach(TidePersistedCell cell, int attemptsLeft)
    {
        Cell = cell;
        AttemptsLeft = attemptsLeft;
    }
}

internal readonly struct TidePersistedFloodCell
{
    internal readonly TidePersistedCell Cell;
    internal readonly float ReleaseFront;

    internal TidePersistedFloodCell(TidePersistedCell cell, float releaseFront)
    {
        Cell = cell;
        ReleaseFront = releaseFront;
    }
}
