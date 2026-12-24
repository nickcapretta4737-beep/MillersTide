using System;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Inventory;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using SmallGrid = Assets.Scripts.Objects.SmallGrid;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace MillersTide;

[BepInPlugin(ModId, "Miller's Tide", Version)]
[DefaultExecutionOrder(100)]
public sealed class TidePlugin : BaseUnityPlugin
{
    public const string ModId = "local.millerstide";
    public const string Version = "0.3.50";
    public const string WorldId = "MillerTide";
    private const double ImpactInterval = 0.25d;
    private const double MaximumImpactSlice = 0.35d;
    private static readonly long ImpactCatchUpBudgetTicks = Stopwatch.Frequency * 4 / 1000;
    private const float DisplayAltitude = TideSchedule.SeaLevel + TideSchedule.MaximumCrestHeight + 20f;
    private const float HudTextInterval = 0.1f;

    private WaveImpact impact;
    private readonly TideSoilRefill soilRefill = new();
    private static volatile TideSoilRefill observedSoil;
    private static volatile bool watchingCoast;
    private TideVisuals visuals;
    private TideGpuParticles gpuParticles;
    private bool gpuParticleFailed;
    private TideSkyClouds skyClouds;
    private TideUnderwaterView underwaterView;
    private readonly TideRoomWaveBounds waveRoomBounds = new();
    private Shallows shallows;
    private TideLiquidMotion liquidMotion;
    private TideSurgeNetwork surgeNetwork;
    private TideSpillNetwork spillNetwork;
    private readonly TideDamageGlow damageGlow = new();
    private TideLeakFeedback leakFeedback;
    private TideWaterfall waterfall;
    private TideSpillStream[] visibleFalls;
    private float fallsExpire;
    private TideApcSubmersion apcSubmersion;
    private TideWaterMotion waterMotion;
    private TideSwimPose swimPose;
    private TideSwimWake swimWake;
    private TideJetpackBubbles jetpackBubbles;
    private TideFootsteps footsteps;
    private OceanIntakes oceanIntakes;
    private TidePipeOverflow pipeOverflow;
    private TideOverflowFeedback overflowFeedback;
    private TideMediumRadiator mediumRadiator;
    private TideOceanScanner oceanScanner;
    private FuelElectrolysis fuelElectrolysis;
    private TideGasGenerator gasGenerator;
    private TideOreOffgas oreOffgas;
    private TideOutdoorAtmosphere outdoorAtmosphere;
    private TideMannedRoutes mannedRoutes;
    private TideRocketBerthService rocketBerths;
    private TideCreativeTravel creativeTravel;
    private TideExpeditionPayload expeditionPayload;
    private readonly TideExpeditionSites expeditionSites = new();
    private TideFlightDust flightDust;
    private TideLandingGhost landingGhost;
    private Objects.Rockets.LaunchMount landingPreview;
    private readonly TideArrivalFade arrivalFade = new();
    private TideRocketEva rocketEva;
    private TideLunarPylons lunarPylons;
    private TideLunarCommunications lunarCommunications;
    private TideRocketControls rocketControls;
    private TideLunarDelivery lunarDelivery;
    private TideCrewRecipes crewRecipes;
    private TideShuttleEva shuttleEva;
    private TideLunarFlight lunarFlight;
    private TideOrbitalClearance orbitalClearance;
    private readonly TideLunarTransit lunarTransit = new();
    private float transitRetryAt;
    private TideEvaFlight evaFlight;
    private TideRocketCamera rocketCamera;
    private TideExpeditionVisibility expeditionVisibility;
    private TideAsteroidTerrain asteroidTerrain;
    private TideLunarLayoutLoader lunarLayout;
    private TideAsteroidGravity asteroidGravity;
    private TideAsteroidOres asteroidOres;
    private TideAsteroidDeepMining asteroidDeepMining;
    private TideAsteroidView asteroidView;
    private TideOrbitalPlanet orbitalPlanet;
    private readonly TideOrbitalOutpost orbitalOutpost = new TideOrbitalOutpost();
    private readonly TideDiveRuins dives = new();
    private string diveSignal;
    private TideOceanFog oceanFog;
    private string weatherStatus;
    private TideVentVisuals ventVisuals;
    private TidePersistence persistence;
    private TideRoomWater roomWater;
    private TideWaterCommands waterCommands;
    private bool waterCommandsUnavailable;
    private TideSolar tideSolar;
    private TideWind tideWind;
    private TideThunderstorm thunderstorm;
    private TideCoastalAudio coastalAudio;
    private TideNativeAudio nativeAudio;
    private TideSubmergedAudio submergedAudio;
    private bool loggedAudioFailure;
    private TideGroundLightning groundLightning;
    private TideLightningNetwork lightningNetwork;
    private TideLightningRodPower lightningRodPower;
    private TideLunarDefense lunarDefense;
    private TideLunarImpacts lunarImpacts;
    private TideLunarDeposits lunarDeposits;
    private TideLunarSky lunarSky;
    private TideCobaltGlints cobaltGlints;
    private TideFirstLanding firstLanding;
    private string orbitalStatus;
    private float nextOrbitalStatus;
    private TideLightningRodBuildable lightningRodBuildable;
    private TideTidalTurbinePower tidalTurbinePower;
    private TideTidalTurbineBuildable tidalTurbineBuildable;
    private TideTurbineFeedback turbineFeedback;
    private TideThermalCompatibility thermalCompatibility;
    private TideWavePressureGuard wavePressureGuard;
    private TideDawnStorm dawnStorm;
    private TideGaleTemperature galeTemperature;
    private TideWaveSignal tideWaveSignal;
    private TideWeatherFilterNetwork weatherFilterNetwork;
    private WorldStart worldStart;
    private TideAsteroidStart asteroidStart;
    private readonly TideMenuScene menuScene = new();
    private TidePerformance performance;
    private bool timingUnavailable;
    private OreGeneration oreGeneration;
    private SolarTides solarTides;
    private TideCameraMotion cameraMotion;
    private TideStructureImpactFeedback structureFeedback;
    private TideWindCompassHud windCompass;
    private readonly Harmony playerWarningPatches = new(ModId + ".suitpressurewarning");
    private readonly Harmony suitLeakPatches = new(ModId + ".suitleakeffects");
    private readonly Harmony puddlePatches = new(ModId + ".puddles");
    private readonly Harmony daylightPatches = new(ModId + ".daylight");
    private readonly Harmony soilPatches = new(ModId + ".soilclient");
    private readonly Harmony stationProtection = new(ModId + ".stationprotection");
    private readonly Harmony traderWeather = new(ModId + ".traderweather");
    private readonly Harmony rollCoverPlacement = new(ModId + ".rollcoverplacement");
    private readonly Harmony arrivalPatches = new(ModId + ".arrivalprotection");
    private TidePlayerWaveNetwork playerWaveNetwork;
    private TideArrivalNetwork arrivalNetwork;
    private TideSeaweed seaweed;
    private TideSeasonSettings seasonSettings;
    private TideWinterIce winterIce;
    private TideFrozenPuddles frozenPuddles;
    private TideStructureImpactNetwork structureImpactNetwork;
    private TideSchedule.Frame? lastImpactFrame;
    private long impactPass = -1;
    private TideSchedule.Frame displayedFrame;
    private GUIStyle statusStyle;
    private GUIStyle warningStyle;
    private GUIStyle countdownStyle;
    private GUIStyle countdownCaptionStyle;
    private GUIContent countdownText;
    private GUIContent immunityText;
    private long immunitySeconds;
    private long lastImmunitySecond;
    private TideWaveCountdown.Stage lastCountdownStage;
    private GUIContent surfaceStatus;
    private GUIContent tideStatus;
    private GUIContent starterAdvice;
    private TideHud hud;
    private float nextHudTextAt;
    private float nextCoastalAudioAt;
    private bool coastalAudioUnavailable;
    private bool hudVisible;
    private float observerEast;
    private bool observerSheltered;
    private int impactFailures;
    private float retryTideClockAt;
    private float retryVisualsAt;
    private bool loggedVisualFailure;
    private bool loggedSurfaceWater;
    private bool renderClockReady;
    private bool loggedVisibleWave;
    private bool bubblesUnavailable;
    private bool skyCloudsUnavailable;
    private bool underwaterUnavailable;
    private Material clientSurfaceSky;
    private Behaviour hiddenSolarFlare;
    private bool solarFlareWasEnabled;
    private bool stationHabitatCommissioned;
    private bool loggedHabitatFailure;
    private float nextHabitatCommissionAt;

    private void LogTerrain(string message)
    {
        string line = $"Miller's Tide {Version} {message}";
        Logger.LogInfo(line);
        if (Application.isBatchMode || GameManager.IsBatchMode)
            Debug.Log(line);
    }

    private static void OnSoilEdit(Vector3 __0, RoomChangeSource __2)
    {
        if (__2 == RoomChangeSource.VoxelRemove)
            observedSoil?.NoteRemoval(__0);
        if (watchingCoast && __2 is (RoomChangeSource.VoxelRemove or RoomChangeSource.VoxelAdd))
            TideOceanCoast.NoteTerrainEdit(__0);
    }

    private void Awake()
    {
        soilRefill.Report = LogTerrain;
        soilRefill.Progress = soilRefill.Report;
        GameManager.OnGameStateChange += OnStateChanged;
        Camera.onPreCull += RenderLocalWorld;
        if (!Application.isBatchMode && !GameManager.IsBatchMode)
        {
            try
            {
                var keys = new ClientControls.ClientHotkeys(Config);
                keys.Bind("Roll left", KeyCode.Q, "Roll left with the jetpack in zero gravity. Hold Alt for normal hand actions.",
                    key => TideEvaFlight.RollLeft = key);
                keys.Bind("Roll right", KeyCode.E, "Roll right with the jetpack in zero gravity. Hold Alt for normal hand actions.",
                    key => TideEvaFlight.RollRight = key);
                keys.Bind("Descend", KeyCode.C, "Extra zero-gravity jetpack descent key. The game’s own descend binding still works.",
                    key => TideEvaFlight.DescendKey = key);
                keys.Bind("Rocket EVA", KeyCode.K, "Leave a stopped rocket or board it again near the crew module.",
                    key => TideRocketEva.EvaKey = key);
            }
            catch (Exception exception)
            {
                Logger.LogWarning($"Miller's Tide could not configure client hotkeys. {exception}");
            }
            try { hud = new TideHud(Config); }
            catch (Exception exception)
            {
                Logger.LogWarning($"Miller's Tide retained the default HUD layout. {exception.Message}");
            }
            try
            {
                nativeAudio = new TideNativeAudio();
            }
            catch (Exception exception)
            {
                Logger.LogWarning($"Miller's Tide could not apply water and vacuum to native sounds. {exception}");
            }
            try
            {
                evaFlight = new TideEvaFlight();
            }
            catch (Exception exception)
            {
                Logger.LogWarning($"Miller's Tide could not enable zero-g flight. {exception}");
            }
            try
            {
                expeditionVisibility = new TideExpeditionVisibility();
            }
            catch (Exception exception)
            {
                Logger.LogWarning($"Miller's Tide kept standard orbital drawing distances. {exception}");
            }
            try
            {
                rocketCamera = new TideRocketCamera();
            }
            catch (Exception exception)
            {
                Logger.LogWarning($"Miller's Tide could not enable the exterior rocket camera. {exception}");
            }
            try
            {
                TideSoilClient.Register(soilPatches);
            }
            catch (Exception exception)
            {
                soilPatches.UnpatchSelf();
                Logger.LogWarning($"Miller's Tide could not register client dirt updates. {exception}");
            }
        }
        try
        {
            // Listen on dedicated servers as well as hosts. A removal only
            // flags an active survey, never mutates the terrain from the hook.
            var edit = AccessTools.DeclaredMethod(typeof(TerrainSystem.VoxelTerrain), "SetDensityWorldSpace",
                new[] { typeof(Vector3), typeof(float), typeof(RoomChangeSource), typeof(bool), typeof(bool), typeof(TerrainSystem.VoxelNodeType) })
                ?? throw new MissingMethodException("VoxelTerrain.SetDensityWorldSpace");
            soilPatches.Patch(edit, postfix: new HarmonyMethod(typeof(TidePlugin), nameof(OnSoilEdit)));
            observedSoil = soilRefill;
        }
        catch (Exception exception)
        {
            Logger.LogWarning($"Miller's Tide will survey digs only at wave start. {exception}");
        }
        try
        {
            TideDaylightLighting.Register(daylightPatches);
        }
        catch (Exception exception)
        {
            daylightPatches.UnpatchSelf();
            Logger.LogError($"Miller's Tide could not register the brighter daylight. {exception}");
        }

        try
        {
            TideSuitLeakEffects.Register(suitLeakPatches);
        }
        catch (Exception exception)
        {
            suitLeakPatches.UnpatchSelf();
            Logger.LogError($"Miller's Tide could not register suit leak effects. {exception}");
        }

        try
        {
            TidePuddleEvaporation.Register(puddlePatches);
        }
        catch (Exception exception)
        {
            puddlePatches.UnpatchSelf();
            Logger.LogError($"Miller's Tide could not enable puddle evaporation. {exception}");
        }

        try
        {
            TideSuitPressureWarning.Register(playerWarningPatches);
        }
        catch (Exception exception)
        {
            playerWarningPatches.UnpatchSelf();
            Logger.LogError($"Miller's Tide could not register the suit pressure warning. {exception}");
        }

        try
        {
            playerWaveNetwork = new TidePlayerWaveNetwork(ApplyLocalWaveHit);
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register player wave contacts for multiplayer. {exception}");
        }

        try
        {
            arrivalNetwork = new TideArrivalNetwork();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register the personal wave immunity timer. {exception}");
        }

        try { seasonSettings = new TideSeasonSettings(Config); }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide seasons unavailable. {exception}");
        }
        try { winterIce = new TideWinterIce(); }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide coastal ice unavailable. {exception}");
        }
        try { frozenPuddles = new TideFrozenPuddles(); }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide puddle mining unavailable. {exception}");
        }
        try
        {
            seaweed = new TideSeaweed();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register seaweed blooms. {exception}");
        }

        try
        {
            structureImpactNetwork = new TideStructureImpactNetwork(PlayLocalStructureHit);
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register structural impact feedback for multiplayer. {exception}");
        }

        groundLightning = new TideGroundLightning(NotifyNearbyLightning);
        try { lunarDefense = new TideLunarDefense(); }
        catch (Exception error) { Logger.LogError($"Lunar defense registration failed. {error}"); }
        try { firstLanding = new TideFirstLanding(); }
        catch (Exception error) { Logger.LogError($"First landing registration failed. {error}"); }
        try
        {
            lightningRodPower = new TideLightningRodPower();
            lightningRodBuildable = new TideLightningRodBuildable();
        }
        catch (Exception exception)
        {
            lightningRodPower?.Dispose();
            lightningRodPower = null;
            Logger.LogError($"Miller's Tide could not register its lightning rod. {exception}");
        }
        try
        {
            tidalTurbinePower = new TideTidalTurbinePower();
            tidalTurbineBuildable = new TideTidalTurbineBuildable();
        }
        catch (Exception exception)
        {
            tidalTurbinePower?.Dispose();
            tidalTurbinePower = null;
            Logger.LogError($"Miller's Tide could not register its tidal backup turbine. {exception}");
        }
        try
        {
            turbineFeedback = new TideTurbineFeedback();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register the turbine readout. {exception}");
        }
        try
        {
            lightningNetwork = new TideLightningNetwork(PlayNearbyLightning);
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register nearby lightning for multiplayer. {exception}");
        }
        try
        {
            spillNetwork = new TideSpillNetwork();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register multiplayer waterfalls. {exception}");
        }
        try
        {
            surgeNetwork = new TideSurgeNetwork();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register multiplayer flood fronts. {exception}");
        }

        try
        {
            persistence = new TidePersistence(CaptureSweep, TideLoadedAtmosphere.Upgrade,
                () => orbitalOutpost.Provisioned && stationHabitatCommissioned, groundLightning.CaptureRodStrikes,
                () => orbitalOutpost.DockMigrationComplete);
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register its save and time synchronization hooks. {exception}");
        }

        try
        {
            roomWater = new TideRoomWater { MeasureServerMix = Application.isBatchMode || GameManager.IsBatchMode };
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register its room flooding hook. {exception}");
        }

        try
        {
            outdoorAtmosphere = new TideOutdoorAtmosphere();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register its outdoor atmosphere upgrade. {exception}");
        }

        try
        {
            crewRecipes = new TideCrewRecipes();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register crew module support. {exception}");
        }

        try
        {
            mannedRoutes = new TideMannedRoutes();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not enable crewed orbital routes. {exception}");
        }

        try { creativeTravel = new TideCreativeTravel(); }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not enable faster Creative transfers. {exception}");
        }
        try { expeditionPayload = new TideExpeditionPayload(); }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not enable remote orbital mount delivery. {exception}");
        }
        try { rocketBerths = new TideRocketBerthService(); }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not position rockets in orbit. {exception}");
        }
        try { rocketEva = new TideRocketEva(); }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not enable rocket spacewalks. {exception}");
        }

        try
        {
            lunarDelivery = new TideLunarDelivery();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not enable lunar delivery drops. {exception}");
        }

        try
        {
            lunarCommunications = new TideLunarCommunications();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not enable lunar data links. {exception}");
        }

        try { rocketControls = new TideRocketControls(); }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register rocket link checks. {exception}");
        }

        try
        {
            lunarPylons = new TideLunarPylons();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not enable lunar microwave pylons. {exception}");
        }

        try
        {
            orbitalClearance = new TideOrbitalClearance();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not check orbital payload clearance. {exception}");
        }

        try
        {
            lunarFlight = new TideLunarFlight();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not extend the lunar flight ceiling. {exception}");
        }
        try
        {
            shuttleEva = new TideShuttleEva();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register its cargo shuttle EVA exit. {exception}");
        }

        try
        {
            lunarLayout = new TideLunarLayoutLoader();
            asteroidTerrain = new TideAsteroidTerrain();
            asteroidView = new TideAsteroidView();
            asteroidOres = new TideAsteroidOres();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not enable the orbital asteroid field. {exception}");
        }
        try
        {
            if (asteroidOres != null && persistence != null)
            {
                lunarDeposits = new TideLunarDeposits();
                persistence.CaptureDeposits = lunarDeposits.Capture;
            }
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register temporary lunar deposits. {exception}");
        }
        try
        {
            asteroidGravity = new TideAsteroidGravity();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not enable local asteroid gravity. {exception}");
        }
        try
        {
            asteroidDeepMining = new TideAsteroidDeepMining();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not enable asteroid deep mining and surveying. {exception}");
        }
        try
        {
            if (!Application.isBatchMode && !GameManager.IsBatchMode)
                orbitalPlanet = new TideOrbitalPlanet(lunarTransit);
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not render its ocean planet from orbit. {exception}");
        }
        try
        {
            shallows = new Shallows();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register the shallow water interactions. {exception}");
        }
        try
        {
            if (shallows != null && !Application.isBatchMode && !GameManager.IsBatchMode)
                liquidMotion = new TideLiquidMotion { BeforeDraw = UpdateSurges };
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not smooth local floodwater. {exception}");
        }

        try
        {
            var collision = AccessTools.DeclaredMethod(typeof(SmallGrid), "_IsCollision", new[] { typeof(SmallGrid) })
                ?? throw new MissingMethodException(nameof(SmallGrid), "_IsCollision");
            rollCoverPlacement.Patch(collision,
                postfix: new HarmonyMethod(typeof(TideRollCover), nameof(TideRollCover.CheckApcPlacement)));
        }
        catch (Exception exception)
        {
            rollCoverPlacement.UnpatchSelf();
            Logger.LogError($"Miller's Tide could not enable APC placement inside roll covers. {exception}");
        }

        try
        {
            apcSubmersion = new TideApcSubmersion();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register room-side APC liquid checks. {exception}");
        }

        try
        {
            waterMotion = new TideWaterMotion(point => visuals?.SampleSwimSurface(point) ?? default);
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register player water movement. {exception}");
        }

        try
        {
            if (waterMotion != null && !Application.isBatchMode && !GameManager.IsBatchMode)
                swimPose = new TideSwimPose();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register the swim animation. {exception}");
        }

        try
        {
            if (!Application.isBatchMode && !GameManager.IsBatchMode)
                footsteps = new TideFootsteps();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register its indoor footstep audio fix. {exception}");
        }

        try
        {
            if (!Application.isBatchMode && !GameManager.IsBatchMode)
                oceanScanner = new TideOceanScanner();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register the underwater tablet reading. {exception}");
        }

        try
        {
            oceanIntakes = new OceanIntakes();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register its ocean intakes. {exception}");
        }

        try
        {
            pipeOverflow = new TidePipeOverflow();
            TideOverflowBuildable.Install();
        }
        catch (Exception exception)
        {
            TideOverflowBuildable.Dispose();
            pipeOverflow?.Dispose();
            pipeOverflow = null;
            Logger.LogError($"Miller's Tide could not register the pop-up overflow. {exception}");
        }
        if (pipeOverflow != null)
        {
            try { overflowFeedback = new TideOverflowFeedback(); }
            catch (Exception error) { Logger.LogWarning($"Pop-up overflow animation unavailable. {error}"); }
        }
        try
        {
            mediumRadiator = new TideMediumRadiator();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register medium liquid radiator handling. {exception}");
        }

        try
        {
            fuelElectrolysis = new FuelElectrolysis();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register the electrolyzer conversion and pressure cutoff. {exception}");
        }

        try
        {
            gasGenerator = new TideGasGenerator();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register Gas Fuel Generator balancing. {exception}");
        }

        try
        {
            oreOffgas = new TideOreOffgas();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register furnace ore offgas. {exception}");
        }

        try
        {
            tideSolar = new TideSolar();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register its solar generation. {exception}");
        }

        try
        {
            tideWind = new TideWind();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register its wind generation. {exception}");
        }

        try
        {
            TideWeatherStationProtection.Register(stationProtection);
        }
        catch (Exception exception)
        {
            stationProtection.UnpatchSelf();
            Logger.LogError($"Miller's Tide could not protect Weather Stations. {exception}");
        }

        try
        {
            tideWaveSignal = new TideWaveSignal();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register its tide warning signal. {exception}");
        }

        // Only offer a tidal variant if its wave-only logic is installed.
        if (tideWaveSignal != null)
        {
            try
            {
                TideTidalStation.Install();
            }
            catch (Exception exception)
            {
                TideTidalStation.Dispose();
                Logger.LogError($"Miller's Tide could not register the Tidal Weather Station. {exception}");
            }
        }

        try
        {
            TideTraderWeather.Register(traderWeather);
        }
        catch (Exception exception)
        {
            traderWeather.UnpatchSelf();
            Logger.LogError($"Miller's Tide could not enable trader landings in rain. {exception}");
        }

        try
        {
            weatherFilterNetwork = new TideWeatherFilterNetwork();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not synchronize station filters. {exception}");
        }

        try
        {
            dawnStorm = new TideDawnStorm();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register its dawn windstorm. {exception}");
        }

        try
        {
            galeTemperature = new TideGaleTemperature();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not apply the dawn gale temperature. {exception}");
        }

        try
        {
            worldStart = new WorldStart();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register its new-world hooks. {exception}");
        }
        try
        {
            TideArrivalProtection.Register(arrivalPatches);
        }
        catch (Exception exception)
        {
            arrivalPatches.UnpatchSelf();
            Logger.LogError($"Miller's Tide could not enable new player wave protection. {exception}");
        }
        try
        {
            asteroidStart = new TideAsteroidStart();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not enable the Nightfall arrival option. {exception}");
        }

        try
        {
            oreGeneration = new OreGeneration();
        }
        catch (Exception exception)
        {
            Logger.LogError($"Miller's Tide could not register its ore generation fix. {exception}");
        }

        LogTerrain("loaded. Tide events are enabled only on Miller's Tide.");
    }

    private void OnStateChanged()
    {
        if (GameManager.GameState == GameState.None)
            TideArrivalProtection.Reset();
        if (GameManager.GameState != GameState.None)
            menuScene.Dispose();
        if (!IsWorldSession())
            LeaveWorld();
    }

    private void LateUpdate()
    {
        if (pipeOverflow != null) TideOverflowBuildable.Tick();
        if (tideWaveSignal != null) TideTidalStation.Tick();
        if (GameManager.GameState == GameState.None)
            menuScene.Tick(Config);
        if (!IsWorldSession())
        {
            LeaveWorld();
            return;
        }

        bool running = GameManager.GameState == GameState.Running && !WorldManager.IsGamePaused;
        bool renderClient = !Application.isBatchMode && !GameManager.IsBatchMode;
        if (roomWater != null && !waterCommandsUnavailable)
        {
            try
            {
                waterCommands ??= new TideWaterCommands(roomWater);
                waterCommands.Tick();
            }
            catch (Exception error)
            {
                waterCommandsUnavailable = true;
                waterCommands?.Dispose();
                waterCommands = null;
                Logger.LogWarning($"Miller's Tide water commands unavailable. {error.Message}");
            }
        }
        if (!timingUnavailable)
        {
            try
            {
                performance ??= new TidePerformance();
                if (renderClient)
                    performance.Tick(running && Application.isFocused, TideGpu.Connected, TideGpu.ReceivedOutput);
                else
                    performance.TickServer(running && GameManager.RunSimulation, Stopwatch.GetTimestamp(),
                        GameManager.GameTickCount, GameManager.GameTickSpeedMs, roomWater?.TakeMixTime() ?? 0,
                        renderClockReady && displayedFrame.Active);
            }
            catch (Exception error)
            {
                timingUnavailable = true;
                performance?.Leave();
                Logger.LogWarning($"Miller's Tide frame sampling unavailable. {error.Message}");
            }
        }
        long stamp = TidePerformance.Stamp();
        if (renderClient) TideGpu.Begin();
        stamp = TidePerformance.Mark(TidePerformance.Part.Graphics, stamp);
        // LaunchPad may load the optional thermal plugin after our Awake.
        thermalCompatibility ??= new TideThermalCompatibility();
        wavePressureGuard ??= new TideWavePressureGuard();
        hudVisible = false;
        immunitySeconds = 0;
        if (GameManager.GameState != GameState.Running || WorldManager.IsGamePaused)
            orbitalStatus = null;
        bool clockReady = TryGetTideFrame(out TideSchedule.Frame frame);
        bool forecastReady = clockReady && (persistence?.ClientElapsedReady ?? GameManager.RunSimulation);
        long day = 0;
        double secondsUntilDawn = double.NaN;
        bool haveDawn = forecastReady && solarTides.TryGetDawn(out day, out secondsUntilDawn);
        // A save can be opened during the extra seconds of a King Tide. Resolve the
        // calendar before publishing the frame or advancing even the first sweep.
        if (haveDawn && TideSchedule.SetMoonDate(frame, day, WorldManager.Seed))
            forecastReady = clockReady = TryGetTideFrame(out frame);
        seasonSettings?.Tick();
        if (haveDawn && forecastReady)
            TideClimate.Update(seasonSettings?.Enabled == true, day, secondsUntilDawn, frame.SunsetInterval);
        TideWeatherFront.Current = forecastReady
            ? TideWeatherFront.At(frame.WorldSeconds, WorldManager.Seed, haveDawn ? -secondsUntilDawn : double.NaN,
                frame.SecondsUntilSunset, frame.SunsetInterval, haveDawn && TideDawnStorm.IsStormDawn(WorldManager.Seed, day))
            : default;
        if (running && GridController.World != null)
        {
            TideSchedule.SetOceanFrame(forecastReady ? frame : null);
            if (haveDawn)
            {
                TideMoon.SetNight(day);
                TideMoon.Track(day, secondsUntilDawn, frame.SunsetInterval, OrbitalSimulation.WorldSunVector);
                tideWind?.UpdateDailyHeading(day, secondsUntilDawn);
                seaweed?.Tick(day, secondsUntilDawn, persistence);
                winterIce?.Tick(day, secondsUntilDawn, persistence);
                frozenPuddles?.Tick(roomWater?.Winter);
            }
            if (forecastReady)
            {
                TideSpaceWeather.Update(frame.WorldSeconds, frame.SunsetInterval, WorldManager.Seed);
                lunarDeposits?.Tick(frame.WorldSeconds, frame.SunsetInterval, persistence);
                if (lunarImpacts == null)
                {
                    lunarImpacts = new TideLunarImpacts();
                    if (lunarDeposits != null) lunarImpacts.OnLanding = lunarDeposits.Land;
                }
                lunarImpacts.Tick(frame.WorldSeconds, frame.SunsetInterval);
            }
            else TideSpaceWeather.Clear();
            stamp = TidePerformance.Mark(TidePerformance.Part.World, stamp);
            tideWind?.RefreshOutdoorAir();
            if (stamp != 0 && tideWind != null)
                TidePerformance.RecordWind(tideWind.UsingServerWind, tideWind.Surveyed);
            stamp = TidePerformance.Mark(TidePerformance.Part.Wind, stamp);
        }
        stamp = TidePerformance.Mark(TidePerformance.Part.World, stamp);
        if (running && GameManager.RunSimulation && GridController.World != null)
        {
            TideArrivalProtection.Advance();
            arrivalNetwork?.Tick();
            // A tank struck in the final sweep may still be waiting for the atmosphere tick.
            impact?.FinishVesselRemoval();
            impact?.FinishBodyBagRemoval();
            impact?.FinishTradePadRemoval();
            if (clockReady)
            {
                dawnStorm?.Tick(solarTides);
                stamp = TidePerformance.Mark(TidePerformance.Part.Host, stamp);
                AdvanceImpact(frame);
                if (!NetworkManager.IsClient && impactPass == frame.Pass &&
                    TideRoomWater.TakeBreachPushes(GridController.World) is { } pushes)
                    impact?.ApplyBreachPushes(pushes, frame.Pass, playerWaveNetwork);
                (impact ??= new WaveImpact(roomWater, NotifyPlayerWaveHit, NotifyStructureHit))
                    .AdvanceWaterExposure(frame, TidePersistence.CorrosionEnabled);
                stamp = TidePerformance.Mark(TidePerformance.Part.Sweep, stamp);
                try
                {
                    soilRefill.Tick(frame, Application.isBatchMode || GameManager.IsBatchMode);
                }
                catch (Exception exception)
                {
                    string warning = $"Miller's Tide {Version} stopped the dirt refill for this wave. {exception}";
                    Logger.LogWarning(warning);
                    if (Application.isBatchMode || GameManager.IsBatchMode)
                        Debug.LogWarning(warning);
                }
                stamp = TidePerformance.Mark(TidePerformance.Part.Terrain, stamp);
            }
            AdvanceOrbitalOutpost();
            firstLanding?.Tick();
            dives.Tick(persistence);
        }
        if (forecastReady) tideWaveSignal?.SetFrame(frame, lastImpactFrame);
        else tideWaveSignal?.SuspendClock();
        if (running && GameManager.RunSimulation) TideTidalStation.UpdateIndicators();
        weatherFilterNetwork?.Tick();
        if (running)
        {
            stamp = TidePerformance.Mark(TidePerformance.Part.Host, stamp);
            if (GameManager.RunSimulation && !NetworkManager.IsClient && persistence != null)
            {
                int knownSites = persistence.ExpeditionMask;
                expeditionSites.Tick(knownSites);
                if ((expeditionSites.ProvisionedMask & ~knownSites) != 0)
                    persistence.RecordExpeditions(expeditionSites.ProvisionedMask);
            }
            rocketBerths?.Tick();
            rocketEva?.Tick();
            if (renderClient)
            {
                TideDestinationView.Tick();
                if (TideDestinationView.Seated)
                    arrivalFade.Tick(TideDestinationView.Flying, TideDestinationView.FinalLeg,
                        TideDestinationView.Progress, TideDestinationView.Docked, Time.unscaledDeltaTime);
                else arrivalFade.Reset();
            }
            stamp = TidePerformance.Mark(TidePerformance.Part.Travel, stamp);
        }
        else arrivalFade.Reset();
        if (running) TideWind.UpdateWind();
        playerWaveNetwork?.Drain();
        structureImpactNetwork?.Drain();
        displayedFrame = frame;
        renderClockReady = clockReady;

        stamp = TidePerformance.Mark(TidePerformance.Part.Host, stamp);
        Camera camera = renderClient ? LocalWorldCamera() : null;
        if (running && forecastReady && frame.Active && camera && !timingUnavailable && !TideDestinationView.Distant)
            performance?.ObserveWake(frame.Pass,
                TideSchedule.SecondsSinceCrest(frame, camera.transform.position.x) - TideSchedule.TailSecondsForPass(frame.Pass));
        if (renderClient && running && camera && camera.isActiveAndEnabled && !camera.orthographic &&
            TideDestinationView.Travelling && !WorldManager.IsGamePaused)
        {
            flightDust ??= new TideFlightDust();
            var vertical = TideDestinationView.Vertical;
            if (vertical.Active)
                flightDust.TickVertical(camera, TideDestinationView.Origin, vertical.Altitude, vertical.Dust);
            else flightDust.Tick(camera, TideDestinationView.Origin, TideDestinationView.Progress, true);
        }
        else if (!renderClient || !TideDestinationView.Travelling) flightDust?.Hide();
        if (running)
        {
            overflowFeedback?.Tick();
            UpdateSurges();
            UpdateFalls(camera);
        }
        else leakFeedback?.Tick(null, null);
        if (renderClient && running && camera && camera.isActiveAndEnabled && !camera.orthographic)
        {
            damageGlow.Tick(camera);
            if (Time.unscaledTime >= transitRetryAt && GridController.World != null)
            {
                try
                {
                    Vector3 observer = lunarTransit.Tick(camera.transform.position);
                    UpdateOrbitalStatus(observer, forecastReady);
                }
                catch (Exception error)
                {
                    lunarTransit.Reset();
                    transitRetryAt = Time.unscaledTime + 5f;
                    orbitalStatus = "Moon transfer unavailable    •    Stop and check the game log";
                    Logger.LogError($"Miller's Tide lunar transfer failed. {error}");
                }
            }
        }
        else orbitalStatus = null;
        if (renderClient)
            UpdateListener(camera, running);
        stamp = TidePerformance.Mark(TidePerformance.Part.Effects, stamp);
        turbineFeedback?.Tick(camera, running);
        stamp = TidePerformance.Mark(TidePerformance.Part.Turbines, stamp);
        if (running && GameManager.RunSimulation)
        {
            string loadedRodStrikes = forecastReady ? persistence?.TakeLoadedRodStrikes() : null;
            if (loadedRodStrikes != null)
                groundLightning?.RestoreRodStrikes(loadedRodStrikes);
            groundLightning?.Tick(camera);
        }
        lightningNetwork?.Drain();
        if (!renderClient)
        {
            TidePerformance.Mark(TidePerformance.Part.Host, stamp);
            return;
        }
        if (running) WaveImpact.CloseEndedTrade();

        if (underwaterView && underwaterView.ViewCamera != camera)
            DisposeUnderwaterView();
        if (camera == null || !camera.isActiveAndEnabled)
        {
            TideOceanFog.Release(ref oceanFog);
            skyClouds?.RestoreLighting();
            visuals?.Hide();
            thunderstorm?.Stop();
            StopCoastalAudio();
            structureFeedback?.Stop();
            jetpackBubbles?.Hide();
            swimWake?.Hide();
            cameraMotion?.Stop();
            SetSolarFlareHidden(false);
            TidePerformance.Mark(TidePerformance.Part.Effects, stamp);
            return;
        }

        Vector3 cameraPosition = camera.transform.position;
        bool nearSurface = WorldManager.HasGravityAtHeight(cameraPosition.y);
        if (running && nearSurface)
        {
            bool raining = TideRainVisuals.IsRainingAt(cameraPosition.y);
            bool gale = TideDawnStorm.IsActive && !Weather.WeatherManager.IsAboveStormHeight(cameraPosition.y);
            if (raining || gale)
                thunderstorm ??= new TideThunderstorm();
            thunderstorm?.Tick(camera, raining, gale);
        }
        else
        {
            thunderstorm?.Stop();
        }
        if (running && nearSurface && !camera.orthographic && !TideSound.Vacuum && cameraPosition.y < DisplayAltitude)
            UpdateCoastalAudio(cameraPosition, frame, clockReady);
        else
            StopCoastalAudio();
        observerEast = cameraPosition.x;
        hudVisible = clockReady && running && nearSurface && cameraPosition.y < DisplayAltitude;
        if (running && forecastReady && !camera.orthographic)
        {
            immunitySeconds = (long)Math.Ceiling(arrivalNetwork?.LocalSeconds() ?? 0d);
            seaweed?.Observe(camera, visuals, persistence);
            winterIce?.Observe(camera, visuals, persistence);
            frozenPuddles?.Observe(camera, roomWater?.Winter);
        }
        float shake = clockReady && running && nearSurface
            ? TideSchedule.CameraShake(frame, cameraPosition.x, cameraPosition.y, false)
            : 0f;
        observerSheltered = (shake > 0.001f || (hudVisible && frame.Active)) &&
            IsSheltered(cameraPosition, out _, out _);
        if (observerSheltered && shake > 0.001f)
            shake = TideSchedule.CameraShake(frame, cameraPosition.x, cameraPosition.y, true);
        if (thunderstorm != null)
            shake = Mathf.Max(shake, thunderstorm.ShakeAt(cameraPosition));
        TideStructureImpactFeedback.Shake impactShake = default;
        if (running && nearSurface)
        {
            bool prepareImpactAudio = clockReady && frame.WaveVisible;
            if (prepareImpactAudio)
                structureFeedback ??= new TideStructureImpactFeedback();
            impactShake = structureFeedback?.Update(cameraPosition, prepareImpactAudio, observerSheltered) ?? default;
        }
        else
        {
            structureFeedback?.Stop();
        }
        if (shake > 0.001f || impactShake.Amplitude > 0.001f)
        {
            cameraMotion ??= new TideCameraMotion();
            cameraMotion.Update(camera, shake, impactShake);
        }
        else
        {
            cameraMotion?.Stop();
        }
        TidePerformance.Mark(TidePerformance.Part.Effects, stamp);
    }

    private static Camera LocalWorldCamera()
    {
        Camera native = CameraController.CurrentCamera;
        return native && native.isActiveAndEnabled ? native : Camera.main;
    }

    // The first wet batch can draw before LateUpdate. Drain once on whichever
    // path runs first. Dedicated hosts have no draw callback at all.
    private void UpdateSurges()
    {
        var world = GridController.World;
        if (world == null || WorldManager.IsGamePaused) return;
        bool host = GameManager.RunSimulation && !NetworkManager.IsClient;
        var cells = host ? TideRoomWater.TakeSurges(world) : surgeNetwork?.TakeReceived();
        if (cells == null || cells.Length == 0) return;
        if (host) surgeNetwork?.Send(cells);
        liquidMotion?.AcceptSurges(world, cells);
    }

    private void UpdateFalls(Camera camera)
    {
        bool host = GameManager.RunSimulation && !NetworkManager.IsClient;
        var next = host ? TideRoomWater.TakeSpills(GridController.World) : spillNetwork?.TakeReceived();
        if (host && next != null) spillNetwork?.Send(next);
        var currents = host ? TideRoomWater.TakeCurrents(GridController.World) : spillNetwork?.TakeCurrents();
        if (host && currents != null) spillNetwork?.SendCurrents(currents);
        TideDrainMotion.Update(currents);
        var leaks = host ? TideRoomWater.TakeLeaks(GridController.World) : spillNetwork?.TakeLeaks();
        if (host && leaks != null) spillNetwork?.SendLeaks(leaks);
        if (!Application.isBatchMode && !GameManager.IsBatchMode)
        {
            if (leaks is { Length: > 0 }) leakFeedback ??= new TideLeakFeedback();
            leakFeedback?.Tick(camera && camera.isActiveAndEnabled && !camera.orthographic ? camera : null, leaks);
        }
        if (next != null)
        {
            visibleFalls = next;
            fallsExpire = Time.unscaledTime + Mathf.Max(1.5f, (float)GameManager.GameTickSpeedSeconds * 3f);
        }
        if (Time.unscaledTime >= fallsExpire) visibleFalls = null;
        if (camera && !camera.orthographic && visibleFalls is { Length: > 0 })
            (waterfall ??= new TideWaterfall()).Draw(camera, visibleFalls);
    }

    private void UpdateListener(Camera camera, bool running)
    {
        if (!running || !camera || !camera.isActiveAndEnabled)
        {
            if (!camera || !camera.isActiveAndEnabled) TideSound.ForgetAir();
            submergedAudio?.Stop();
            return;
        }
        try
        {
            float? pressure = TideNativeAudio.ListenerPressure();
            if (!pressure.HasValue) TideSound.ForgetAir();
            Vector3 eye = camera.transform.position;
            IsSheltered(eye, out Room room, out bool cabinClosed);
            float depth = PresentedDepth(eye, room, cabinClosed, out float waveDepth);
            TideSound.Update(pressure ?? 0f, depth, waveDepth, Time.unscaledDeltaTime);
            nativeAudio?.Tick();
            if (TideSound.Immersion > 0f)
            {
                submergedAudio ??= new TideSubmergedAudio();
                submergedAudio.Tick(TideSound.Immersion, TideSound.Surge);
            }
            else
                submergedAudio?.Stop();
        }
        catch (Exception exception)
        {
            TideSound.Reset();
            nativeAudio?.Reset();
            submergedAudio?.Stop();
            if (!loggedAudioFailure)
            {
                loggedAudioFailure = true;
                Logger.LogWarning($"Miller's Tide could not sample the listener environment. {exception}");
            }
        }
    }

    private void UpdateCoastalAudio(Vector3 position, TideSchedule.Frame frame, bool clockReady)
    {
        float now = Time.unscaledTime;
        if (coastalAudioUnavailable || now < nextCoastalAudioAt)
            return;

        nextCoastalAudioAt = now + TideCoastalAudio.UpdateInterval;
        try
        {
            Vector3 surfSource = position;
            float surfGain = 0f;
            visuals?.SampleSurfAmbience(position, out surfSource, out surfGain);
            bool sheltered = IsSheltered(position, out _, out _);
            float crestEta = clockReady ? -(float)TideSchedule.SecondsSinceCrest(frame, position.x) : float.PositiveInfinity;

            coastalAudio ??= new TideCoastalAudio();
            coastalAudio.Tick(position, surfSource, surfGain, crestEta, TideSchedule.SourceBearing(frame.Direction), sheltered, TideSchedule.IsKingTide(frame.Pass));
        }
        catch (Exception exception)
        {
            coastalAudioUnavailable = true;
            coastalAudio?.Dispose();
            coastalAudio = null;
            Logger.LogWarning($"Miller's Tide could not play its coastal audio. {exception}");
        }
    }

    private void StopCoastalAudio()
    {
        if (nextCoastalAudioAt == 0f)
            return;
        nextCoastalAudioAt = 0f;
        coastalAudio?.Stop();
    }

    private void NotifyNearbyLightning(Vector3 point, Vector3 normal, int seed, long struckPlayerId)
    {
        PlayNearbyLightning(point, normal, seed, struckPlayerId);
        lightningNetwork?.Send(point, normal, seed, struckPlayerId);
    }

    private void PlayNearbyLightning(Vector3 point, Vector3 normal, int seed, long struckPlayerId)
    {
        if (Application.isBatchMode || GameManager.IsBatchMode)
            return;

        Camera camera = LocalWorldCamera();
        if (!camera || !camera.isActiveAndEnabled)
            return;
        Vector3 observer = camera.transform.position;
        if ((observer - point).sqrMagnitude > TideLightningNetwork.StrikeRangeSquared || !WorldManager.HasGravityAtHeight(observer.y) ||
            !TideGroundLightning.IsStormAt(observer.y))
            return;

        thunderstorm ??= new TideThunderstorm();
        Human local = Human.LocalHuman;
        bool hitListener = struckPlayerId > 0L && local && local.ReferenceId == struckPlayerId;
        bool hitRod = (seed & TideLightningNetwork.RodStrikeFlag) != 0;
        thunderstorm.PlayNearbyStrike(observer, point, normal, seed & int.MaxValue, struckPlayerId > 0L, hitListener, hitRod);
        gpuParticles?.Strike(point, normal, seed);
    }

    private static bool InClosedCabin(Vector3 position) => GridController.World != null &&
        Cell.IsInCrewModule(new WorldGrid(position), out var cabin) && !cabin.IsOpen;

    private static bool IsSheltered(Vector3 position, out Room sealedRoom, out bool cabinClosed)
    {
        sealedRoom = GridController.World?.RoomController?.GetRoom(position);
        if (sealedRoom?.IsDeletionCandidate == true)
            sealedRoom = null;
        cabinClosed = InClosedCabin(position);
        return sealedRoom != null || cabinClosed;
    }

    private void RenderLocalWorld(Camera camera)
    {
        if (Application.isBatchMode || GameManager.IsBatchMode || camera != LocalWorldCamera() ||
            !IsWorldSession())
            return;

        long stamp = TidePerformance.Stamp();
        asteroidView?.UpdateMoon(camera, lunarTransit.OnMap, TideDestinationView.Distant);
        if (landingPreview) (landingGhost ??= new TideLandingGhost()).Tick(camera, landingPreview);
        else landingGhost?.Hide();
        if (Time.unscaledTime < retryVisualsAt) return;
        int renderLayer = TideVisuals.WorldLayer(camera.cullingMask);
        thunderstorm?.Render(camera, renderLayer);
        try
        {
            Vector3 cameraPosition = camera.transform.position;
            bool nearSurface = !TideDestinationView.Distant && WorldManager.HasGravityAtHeight(cameraPosition.y);
            if (TideLunarSite.Contains(cameraPosition))
            {
                if (TideSpaceWeather.Remaining > 0)
                    (lunarSky ??= new TideLunarSky()).Draw(camera, renderLayer, displayedFrame.WorldSeconds);
                if (lunarDeposits != null)
                    (cobaltGlints ??= new TideCobaltGlints()).Draw(lunarDeposits, camera, renderLayer, displayedFrame.WorldSeconds);
            }
            if (nearSurface && NetworkManager.IsClient)
                ApplyClientSurfaceLighting();
            TideSchedule.Frame frame = displayedFrame;
            bool waveVisible = nearSurface && renderClockReady && frame.WaveVisible;
            bool aboveWater = cameraPosition.y > TideSchedule.SeaLevel + 2f;
            Room room = null;
            bool cabinClosed = false;
            Vector3 occupied = cameraPosition;
            if (nearSurface && (waveVisible || !aboveWater || TideWeatherFront.Current.FogActive))
            {
                room = TideUnderwaterSurface.ViewRoom(cameraPosition, GridController.World?.RoomController, out occupied);
                cabinClosed = InClosedCabin(cameraPosition);
            }
            bool showWave = waveVisible && !cabinClosed;
            visuals ??= new TideVisuals();
            var structureContact = structureFeedback?.GetSprayContact();
            var forward = new Vector3(frame.Direction, 0f, 0f);
            float height = TideSchedule.HeightForPass(frame.Pass);
            bool recedingHidden = showWave && !structureContact.HasValue &&
                visuals.RecedingWaveHidden(camera, forward, frame.VisualFront, TideSchedule.SeaLevel, height);
            stamp = TidePerformance.Mark(TidePerformance.Part.Ocean, stamp);
            Bounds? mistShelter = showWave && !recedingHidden && room != null
                ? waveRoomBounds.At(room, occupied, Time.unscaledTime) : null;
            Bounds? roomClip = mistShelter is Bounds bounds && TideSchedule.WaveOverlaps(frame, bounds.min.x, bounds.max.x)
                ? bounds : null;
            stamp = TidePerformance.Mark(TidePerformance.Part.Rooms, stamp);
            Vector3 light = OrbitalSimulation.IsValid ? OrbitalSimulation.WorldSunVector : Vector3.zero;
            TideDaylightLighting.UpdateSky(nearSurface, light);

            watchingCoast = true;
            visuals.ShowCalmWater = !cabinClosed || aboveWater;
            visuals.Update(camera, nearSurface, light, showWave, forward, frame.VisualFront, TideSchedule.SeaLevel,
                height, roomClip, mistShelter, (float)frame.PassedSeconds, structureContact,
                mistShelter.HasValue ? waveRoomBounds.Volumes : null, recedingHidden);
            if (!visuals.IsAvailable)
                throw new InvalidOperationException("A supported Unity material could not be loaded.");

            stamp = TidePerformance.Mark(TidePerformance.Part.Ocean, stamp);
            bool surfaceView = nearSurface && renderLayer >= 0;
            UpdateUnderwaterView(camera, surfaceView, room, cabinClosed, light.y, out bool submerged);
            TideOceanFog.UpdateView(ref oceanFog, camera, surfaceView && !submerged && !cabinClosed,
                room != null, renderLayer, light.y);
            if (surfaceView && !cabinClosed && !camera.orthographic)
                (ventVisuals ??= new TideVentVisuals()).Draw(camera, renderLayer, frame.WorldSeconds);
            stamp = TidePerformance.Mark(TidePerformance.Part.Water, stamp);
            if (surfaceView && !camera.orthographic && !submerged && !cabinClosed)
                visuals.DrawWindowWater(camera, renderLayer, light.y);
            stamp = TidePerformance.Mark(TidePerformance.Part.Windows, stamp);
            visuals.UpdateRain(camera, renderLayer, surfaceView && !submerged, light.y);
            if (surfaceView && !cabinClosed && !camera.orthographic && !WorldManager.IsGamePaused)
                (swimWake ??= new TideSwimWake()).Update(camera, renderLayer, visuals, liquidMotion);
            else swimWake?.Hide();
            stamp = TidePerformance.Mark(TidePerformance.Part.Water, stamp);
            UpdateSkyClouds(camera, renderLayer, light, submerged);
            UpdateJetpackBubbles(camera, renderLayer, nearSurface);
            if (!gpuParticleFailed && !TideDestinationView.Distant && (TideGpu.Level(9) > 0 || TideGpu.Level(10) > 0))
            {
                try
                {
                    (gpuParticles ??= new TideGpuParticles()).Draw(camera, renderLayer, surfaceView,
                        submerged, frame, light, visuals, cabinClosed || room != null);
                }
                catch (Exception e)
                {
                    gpuParticleFailed = true;
                    Logger.LogWarning("Optional particles unavailable. " + e.Message);
                }
            }
            else if (gpuParticles != null)
            {
                gpuParticles.Dispose();
                gpuParticles = null;
            }
            SetSolarFlareHidden(visuals.BlackHoleVisible);
            TidePerformance.Mark(TidePerformance.Part.Sky, stamp);
            if (visuals.WaterVisible && !loggedSurfaceWater)
            {
                loggedSurfaceWater = true;
                Logger.LogInfo($"Miller's Tide ocean visible for {(NetworkManager.IsClient ? "joining player" : "local player")} " +
                    $"at camera height {cameraPosition.y:F1} m. Tidal clock ready: {renderClockReady}.");
            }
            if (visuals.WaveVisible && !loggedVisibleWave)
            {
                loggedVisibleWave = true;
                string source = TideSchedule.SourceBearing(frame.Direction) == 90 ? "east" : "west";
                Logger.LogInfo($"Miller's Tide enabled its first crest mesh this session, incoming from the {source}.");
            }
        }
        catch (Exception exception)
        {
            retryVisualsAt = Time.unscaledTime + 2f;
            SetSolarFlareHidden(false);
            jetpackBubbles?.Hide();
            DisposeUnderwaterView();
            DisposeVisuals();
            if (!loggedVisualFailure)
            {
                loggedVisualFailure = true;
                Logger.LogWarning($"Miller's Tide will retry initializing the local renderer. {exception}");
            }
        }
    }

    private void UpdateSkyClouds(Camera camera, int layer, Vector3 light, bool submerged)
    {
        if (skyCloudsUnavailable || !TideSkyClouds.CanRender(camera, layer))
            return;

        try
        {
            skyClouds ??= new TideSkyClouds();
            Vector3 strikePoint = default;
            float flash = thunderstorm?.SkyFlashAt(camera.transform.position, out strikePoint) ?? 0f;
            skyClouds.Draw(camera, layer, light, strikePoint, flash, TideDaylightLighting.WaterImmersion, TideDestinationView.Distant);
            if (!submerged)
                visuals.DrawReflectedStars(camera, layer, skyClouds, strikePoint, flash);
        }
        catch (Exception exception)
        {
            skyCloudsUnavailable = true;
            skyClouds?.Dispose();
            skyClouds = null;
            Logger.LogWarning($"Miller's Tide could not draw its surface clouds. {exception.Message}");
        }
    }

    // A breach can temporarily clear Room membership while the interior
    // still has a queued flood. Sound and fog both follow the visible edge.
    private float PresentedDepth(Vector3 eye, Room room, bool cabinClosed, out float waveDepth)
    {
        float depth = TideUnderwaterSurface.DepthAt(eye, room, cabinClosed, visuals, out waveDepth);
        if (liquidMotion == null || depth <= 0f) return depth;
        depth = liquidMotion.LimitSurgeDepth(eye, depth);
        waveDepth = Mathf.Min(depth, waveDepth);
        return depth;
    }

    private void UpdateUnderwaterView(Camera camera, bool surfaceView, Room room, bool cabinClosed, float sunElevation,
        out bool submerged)
    {
        submerged = CameraController.IsUnderWater && !cabinClosed;
        if (!surfaceView || camera.orthographic)
        {
            DisposeUnderwaterView();
            return;
        }
        try
        {
            // Use the current, rendered waterline for rain. The fog blend lags
            // behind it, and the stock flat waterline can disagree with a swell.
            float depth = PresentedDepth(camera.transform.position, room, cabinClosed, out float waveDepth);
            submerged = depth > 0f;
            if (underwaterUnavailable)
                return;
            if (underwaterView && underwaterView.ViewCamera != camera)
                DisposeUnderwaterView();
            if (!underwaterView)
            {
                // Prime the fade before diving into swells or being overtaken in midair.
                if (depth <= 0f && !CameraController.IsUnderWater && !visuals.WaveVisible &&
                    camera.transform.position.y > TideSchedule.SeaLevel + TideSurfProfile.MaximumCrest + 1f)
                    return;
                underwaterView = camera.gameObject.AddComponent<TideUnderwaterView>();
            }
            underwaterView.UpdateView(camera, depth, sunElevation, waveDepth);
            TideDaylightLighting.WaterImmersion = underwaterView.Immersion;
        }
        catch (Exception exception)
        {
            if (underwaterUnavailable)
                return;
            underwaterUnavailable = true;
            DisposeUnderwaterView();
            Logger.LogWarning($"Miller's Tide could not render its underwater view. {exception}");
        }
    }

    private void DisposeUnderwaterView()
    {
        TideDaylightLighting.WaterImmersion = 0f;
        if (underwaterView)
        {
            underwaterView.Stop();
            Destroy(underwaterView);
        }
        underwaterView = null;
    }

    private void UpdateJetpackBubbles(Camera camera, int layer, bool nearSurface)
    {
        if (!nearSurface || layer < 0)
        {
            jetpackBubbles?.Hide();
            return;
        }
        if (bubblesUnavailable)
            return;

        try
        {
            jetpackBubbles ??= new TideJetpackBubbles(TideWaterMotion.IsInWater);
            jetpackBubbles.Update(camera, layer);
        }
        catch (Exception exception)
        {
            bubblesUnavailable = true;
            jetpackBubbles?.Dispose();
            jetpackBubbles = null;
            Logger.LogWarning($"Miller's Tide could not render underwater jetpack bubbles. {exception.Message}");
        }
    }

    private void ApplyClientSurfaceLighting()
    {
        Material current = RenderSettings.skybox;
        var world = WorldSetting.Current;
        if (!current || current == clientSurfaceSky || world == null || !world.SkyBox || current.shader != world.SkyBox.shader ||
            !current.HasProperty("_Exposure"))
            return;

        // Client join replaces the world sky material after the native startup applied the lighting.
        world.AmbientLighting.Apply();
        float exposure = current.GetFloat("_Exposure");
        if (exposure <= 0f || !TideSchedule.IsFinite(exposure))
            current.SetFloat("_Exposure", 1f);
        clientSurfaceSky = current;
    }

    private void SetSolarFlareHidden(bool hidden)
    {
        Behaviour flare = hidden ? OrbitalSimulation.WorldSunFlare : null;
        if (hiddenSolarFlare != flare)
        {
            if (hiddenSolarFlare)
                hiddenSolarFlare.enabled = solarFlareWasEnabled;
            hiddenSolarFlare = flare;
            solarFlareWasEnabled = flare && flare.enabled;
        }
        if (flare && flare.enabled)
            flare.enabled = false;
    }

    private void AdvanceOrbitalOutpost()
    {
        int previousVersion = persistence?.OrbitalOutpostVersion ?? 0;
        // Revision 3 is retained only when the saved orientation retrofit still needs its dock marker.
        orbitalOutpost.TrySeed(previousVersion, stationHabitatCommissioned && previousVersion != TideOrbitalOutpost.LayoutVersion);
        if (previousVersion >= TideOrbitalOutpost.LayoutVersion)
            stationHabitatCommissioned = true;
        if (!orbitalOutpost.Provisioned || stationHabitatCommissioned || Time.unscaledTime < nextHabitatCommissionAt)
            return;

        nextHabitatCommissionAt = Time.unscaledTime + 1f;
        try
        {
            stationHabitatCommissioned = TideStationHabitat.TryCommission(previousVersion);
        }
        catch (Exception exception)
        {
            nextHabitatCommissionAt = Time.unscaledTime + 10f;
            if (!loggedHabitatFailure)
            {
                loggedHabitatFailure = true;
                Logger.LogWarning($"Miller's Tide will retry Endurance habitat commissioning. {exception}");
            }
        }
    }

    internal static bool IsWorldSession()
    {
        GameState state = GameManager.GameState;
        return (state == GameState.Running || state == GameState.Paused) && WorldManager.CurrentWorldId == WorldId;
    }

    private bool TryGetTideFrame(out TideSchedule.Frame frame)
    {
        frame = default;
        if (Time.unscaledTime < retryTideClockAt || !OrbitalSimulation.IsValid ||
            !TideSchedule.TryGetElapsedTime(OrbitalSimulation.System.TotalRealTimeSeconds, out double elapsed))
            return false;

        try
        {
            solarTides ??= new SolarTides(WorldSetting.Current);
            return solarTides.TryGetFrame(elapsed, out frame);
        }
        catch (Exception exception)
        {
            solarTides = null;
            retryTideClockAt = Time.unscaledTime + 5f;
            Logger.LogError($"Miller's Tide will retry reading the sunset schedule. {exception}");
            return false;
        }
    }

    private void AdvanceImpact(TideSchedule.Frame frame)
    {
        if (persistence != null && persistence.TryTakeLoadedState(out TidePersistedSweepState saved))
        {
            try
            {
                if (TideSchedule.SweepClockRewound(saved.Frame, frame))
                {
                    RebaseImpact(frame);
                    return;
                }

                impact ??= new WaveImpact(roomWater, NotifyPlayerWaveHit, NotifyStructureHit);
                impact.RestoreState(saved.Wave);
                impactPass = saved.ImpactPass;
                lastImpactFrame = saved.Frame;
            }
            catch (Exception exception)
            {
                impact?.StopRoomFlooding();
                impact = null;
                impactPass = -1;
                lastImpactFrame = null;
                Logger.LogWarning($"Miller's Tide could not resume the saved wave. {exception}");
            }
        }

        if (lastImpactFrame is not TideSchedule.Frame previous)
        {
            PrimePlayerContacts(frame);
            lastImpactFrame = frame;
            return;
        }

        if (TideSchedule.SweepClockRewound(previous, frame))
        {
            RebaseImpact(frame);
            return;
        }

        if (frame.WorldSeconds < previous.WorldSeconds + ImpactInterval || frame.Pass < previous.Pass ||
            (frame.Pass == previous.Pass && frame.PassedSeconds < previous.PassedSeconds))
            return;

        try
        {
            impact?.ContinuePendingBreaches();
            if (TideSchedule.TryGetContinuousSweepEnd(previous, frame, out double end))
            {
                impact ??= new WaveImpact(roomWater, NotifyPlayerWaveHit, NotifyStructureHit);
                if (impactPass != previous.Pass)
                {
                    impact.BeginWave();
                    impactPass = previous.Pass;
                }

                // Resume a continuous clock gap in small sections and keep the last completed front.
                var direction = new Vector3(previous.Direction, 0f, 0f);
                double position = Math.Max(0d, previous.PassedSeconds);
                long catchUpStarted = Stopwatch.GetTimestamp();
                for (int step = 0; step < 4 && position < end; step++)
                {
                    double next = Math.Min(end, position + MaximumImpactSlice);
                    var start = new TideSchedule.Frame(previous.WorldSeconds, previous.Pass, position, previous.SunsetInterval);
                    var committed = new TideSchedule.Frame(previous.WorldSeconds + (next - previous.PassedSeconds),
                        previous.Pass, next, previous.SunsetInterval);
                    if (committed.Front > start.Front)
                    {
                        impact.Apply(direction, start.Front, committed.Front, TideSchedule.SeaLevel,
                            TideSchedule.HeightForPass(committed.Pass), TideSchedule.PressureForPass(committed.Pass), committed.Pass);
                        soilRefill.Sweep(committed.Pass, committed.Direction, start.Front, committed.Front);
                    }
                    lastImpactFrame = committed;
                    position = next;
                    impactFailures = 0;
                    if (Stopwatch.GetTimestamp() - catchUpStarted >= ImpactCatchUpBudgetTicks)
                        break;
                }

                if (position < end)
                    return;
            }
            else
            {
                PrimePlayerContacts(frame);
            }
        }
        catch (Exception exception)
        {
            impactFailures++;
            if (impactFailures == 1 || impactFailures == 3)
                Logger.LogError($"Miller's Tide hit an error while applying a wave sweep. {exception}");
            if (impactFailures < 3)
                return;

            // A repeatedly failing stripe cannot disable all later crests.
            impactFailures = 0;
        }

        lastImpactFrame = frame;
    }

    private void RebaseImpact(TideSchedule.Frame frame)
    {
        soilRefill.Reset();
        // Start at the live crest so future stripes run without replaying the skipped distance.
        PrimePlayerContacts(frame, resetSweep: true);
        lastImpactFrame = frame;
        Logger.LogInfo($"Miller's Tide resynced the wave sweep to the current solar clock (pass {frame.Pass}).");
    }

    private void PrimePlayerContacts(TideSchedule.Frame frame, bool resetSweep = false)
    {
        if (!frame.Active)
        {
            if (resetSweep)
            {
                impact?.BeginWave();
                impactPass = frame.Pass;
            }
            else
                impact?.StopRoomFlooding();
            return;
        }

        impact ??= new WaveImpact(roomWater, NotifyPlayerWaveHit, NotifyStructureHit);
        if (resetSweep || impactPass != frame.Pass)
        {
            impact.BeginWave();
            impactPass = frame.Pass;
        }
        impact.IgnorePassedPlayerContacts(new Vector3(frame.Direction, 0f, 0f), frame.Front);
    }

    private void NotifyPlayerWaveHit(Human player, Vector3 direction, float pressurePsi, long pass)
    {
        if (!player || player.IsDead || player.IsBeingDestroyed)
            return;

        if (player.HasAuthority)
            ApplyLocalWaveHit(player, direction, pressurePsi, pass);
        else
            playerWaveNetwork?.Send(player, direction, pressurePsi, pass);
    }

    private static void ApplyLocalWaveHit(Human player, Vector3 direction, float pressurePsi, long pass)
    {
        TidePlayerWaveMotion.Apply(player, direction, pressurePsi, pass);
        TideSuitPressureWarning.Update(player, pressurePsi);
    }

    private void NotifyStructureHit(Human player, Vector3 contact, float pressurePsi, long pass)
    {
        if (!player || player.IsDead || player.IsBeingDestroyed)
            return;

        if (player.HasAuthority)
            PlayLocalStructureHit(player, contact, pressurePsi, pass);
        else
            structureImpactNetwork?.Send(player, contact, pressurePsi, pass);
    }

    private void PlayLocalStructureHit(Human player, Vector3 contact, float pressurePsi, long pass)
    {
        if (Application.isBatchMode || GameManager.IsBatchMode || !player || !player.HasAuthority || !player.IsLocalPlayer)
            return;

        structureFeedback ??= new TideStructureImpactFeedback();
        structureFeedback.Hit(contact, pressurePsi, pass);
    }

    private TidePersistedSweepState CaptureSweep() => lastImpactFrame is TideSchedule.Frame frame
        ? new TidePersistedSweepState { Frame = frame, ImpactPass = impactPass, Wave = impact?.CaptureState() ?? new TidePersistedWaveState() }
        : null;

    private void UpdateOrbitalStatus(Vector3 observer, bool ready)
    {
        if (Time.unscaledTime < nextOrbitalStatus) return;
        nextOrbitalStatus = Time.unscaledTime + 0.25f;
        landingPreview = null;
        if (observer.y >= 1400f && !TideAsteroidTerrain.LunarTerrainLoaded())
        {
            orbitalStatus = "Moon terrain unavailable    •    Do not land or reset terrain";
            return;
        }
        if (lunarTransit.Notice != null)
        {
            orbitalStatus = lunarTransit.Notice;
            return;
        }
        if (!lunarTransit.OnMap && TideDestinationView.Status(observer) is string stop)
        {
            orbitalStatus = stop;
            return;
        }
        string advice = firstLanding != null ? TideFirstLanding.Advice(observer, out landingPreview) : null;
        orbitalStatus = advice;
        if (lunarTransit.OnMap)
        {
            string weather = !ready ? null : TideSpaceWeather.Remaining > 0
                ? $"SOLAR STORM   {TideSpaceWeather.Remaining}s    •    Solar yield {TideSpaceWeather.LunarYield:P0}"
                : TideSpaceWeather.Forecast >= 0 ? $"Solar storm in {TideSpaceWeather.Forecast}s    •    Charge batteries" : null;
            string impact = ready ? lunarImpacts?.Notice : null;
            string top = impact ?? weather ?? "MILLER'S MOON    •    Vacuum    •    1.62 m/s²";
            string extra = impact != null && weather != null ? weather : advice;
            if (extra == null && !lunarTransit.InRocket && observer.y > TideLunarSite.Spawn.y + 12f)
                extra = $"Plateau {observer.y - TideLunarSite.Spawn.y:0} m below    •    Climb to Y {TideLunarRoute.ExitY:0} to return to orbit";
            orbitalStatus = extra == null ? top : top + "\n" + extra;
        }
        else if (!lunarTransit.InRocket && observer.y >= 1400f && advice == null)
        {
            Vector3 target = TideLunarProjection.OrbitalCenter;
            orbitalStatus = $"Moon transfer in {TideLunarRoute.Remaining(observer):0} m    •    X {target.x:0}   Y {target.y:0}   Z {target.z:0}";
        }
    }

    private void OnGUI()
    {
        if (lunarTransit.Draw() || arrivalFade.Draw()) return;
        rocketEva?.Draw();
        if (orbitalStatus != null && Event.current.type == EventType.Repaint)
        {
            float bannerWidth = Mathf.Min(Screen.width - 12f, TideDestinationView.Distant ? 760f : 570f);
            float top = hudVisible ? 140f : immunitySeconds > 0 ? 88f : 18f;
            var area = new Rect((Screen.width - bannerWidth) * 0.5f, top, bannerWidth, orbitalStatus.Contains("\n") ? 48f : 29f);
            GUI.Box(area, orbitalStatus);
        }
        if (!hudVisible)
        {
            nextHudTextAt = 0f;
            if (immunitySeconds <= 0) return;
        }
        if (Event.current.type != EventType.Repaint)
            return;

        if (statusStyle == null)
        {
            statusStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 14,
                normal = { textColor = new Color(0.86f, 0.92f, 0.96f) }
            };
            warningStyle = new GUIStyle(statusStyle)
            {
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1f, 0.76f, 0.40f) }
            };
            countdownStyle = new GUIStyle(statusStyle)
            {
                fontStyle = FontStyle.Bold, fontSize = 28, wordWrap = false,
                normal = { textColor = Color.white }
            };
            countdownCaptionStyle = new GUIStyle(countdownStyle) { fontSize = 12 };
            countdownText = new GUIContent();
            immunityText = new GUIContent();
            surfaceStatus = new GUIContent();
            tideStatus = new GUIContent();
            starterAdvice = new GUIContent("Shelter construction, airlock, power, survival and oxygen supplies first.");
        }

        var layout = new TideCountdownLayout(Screen.width, hudVisible, immunitySeconds > 0);
        if (immunitySeconds > 0)
        {
            if (lastImmunitySecond != immunitySeconds)
            {
                lastImmunitySecond = immunitySeconds;
                immunityText.text = TideWaveCountdown.FormatSeconds(immunitySeconds);
            }
            var shield = new Rect(layout.ImmunityX, TideCountdownLayout.Top, layout.TimerWidth, TideCountdownLayout.Height);
            DrawTimer(hud?.Place(TideHud.Immunity, shield) ?? shield,
                "WAVE IMMUNITY", immunityText, new Color(0.02f, 0.18f, 0.15f, 0.93f), new Color(0.38f, 0.94f, 0.73f, 0.90f));
        }
        if (!hudVisible) return;

        bool elapsedReady = persistence?.ClientElapsedReady ?? GameManager.RunSimulation;
        var countdown = TideWaveCountdown.At(displayedFrame, observerEast, elapsedReady);
        bool impactNow = countdown.Phase == TideWaveCountdown.Stage.Crest;
        bool wakeNow = countdown.Phase == TideWaveCountdown.Stage.Wake;
        bool showStart = countdown.Phase == TideWaveCountdown.Stage.Incoming &&
            displayedFrame.WorldSeconds < 600d && countdown.Seconds < 600d;

        float now = Time.unscaledTime;
        if (now >= nextHudTextAt || lastCountdownStage != countdown.Phase)
        {
            nextHudTextAt = now + HudTextInterval;
            lastCountdownStage = countdown.Phase;
            countdownText.text = countdown.TimeText();
            diveSignal = countdown.Phase == TideWaveCountdown.Stage.Incoming ? dives.Signal() : null;
            weatherStatus = TideWeatherFront.Current.Advisory();
            double localSeconds = displayedFrame.WorldSeconds * TideSchedule.LocalClockRate;
            double outsideYears = localSeconds / 3600d * TideSchedule.OutsideYearsPerLocalHour;
            surfaceStatus.text = elapsedReady
                ? $"Miller's Tide   |   Surface {FormatSurfaceTime(localSeconds)}   |   Distant clock +{outsideYears:F2} yr"
                : "Miller's Tide";
            string incomingFrom = TideSchedule.SourceBearing(TideSchedule.DirectionOfNextCrest(displayedFrame, observerEast)) == 90
                ? "east" : "west";
            long pass = displayedFrame.Pass + (TideSchedule.SecondsSinceCrest(displayedFrame, observerEast) >=
                TideSchedule.TailSecondsForPass(displayedFrame.Pass) ? 1L : 0L);
            float pullback = TideSchedule.SeaLevel - TideSchedule.SeaLevelAt(observerEast);
            string tide = TideSchedule.IsKingTide(pass) ? (pullback > 0.05f ? $"KING TIDE • Sea down {pullback:F1} m" : "KING TIDE") :
                pullback > 0.05f ? $"Sea down {pullback:F1} m" : TideSchedule.TideName(pass);
            tideStatus.text = countdown.Phase switch
            {
                TideWaveCountdown.Stage.Syncing => "Synchronizing clocks with the server",
                TideWaveCountdown.Stage.Crest => $"CREST PASSING  •  {TideSchedule.PressureForPass(pass):F0} PSI PEAK STRUCTURAL LOAD",
                TideWaveCountdown.Stage.Wake => observerSheltered ? "WAKE PASSING OUTSIDE  •  STAY SHELTERED" : "WAKE CLEARING",
                _ => $"{tide}  •  {TideSchedule.HeightForPass(pass):0} m crest from the {incomingFrom}"
            };
        }

        Vector3 downwind = default;
        float windSpeed = 0f;
        bool showWind = elapsedReady && TideWind.TryGetCoastalAir(out downwind, out windSpeed);
        string seaweedNotice = seaweed?.Notice;
        string season = elapsedReady ? TideClimate.Current.Status : null;
        float width = layout.StatusWidth;
        float height = 52f + (showWind ? 24f : 0f) + (showStart || diveSignal != null ? 24f : 0f)
            + (weatherStatus == null ? 0f : 24f) + (seaweedNotice == null ? 0f : 24f) + (season == null ? 0f : 24f);
        var box = new Rect(layout.StatusX, layout.StatusY, width, height);
        var timer = new Rect(layout.WaveX, TideCountdownLayout.Top, layout.TimerWidth, TideCountdownLayout.Height);
        if (hud != null)
        {
            box = hud.Place(TideHud.Forecast, box);
            timer = hud.Place(TideHud.Wave, timer);
        }
        DrawWaveCountdown(timer, countdown, now);
        GUI.Box(box, GUIContent.none);
        GUI.Label(new Rect(box.x, box.y, width, 25f), surfaceStatus, statusStyle);
        GUI.Label(new Rect(box.x, box.y + 24f, width, 25f), tideStatus,
            impactNow || wakeNow || countdown.Warning ? warningStyle : statusStyle);
        float rowY = box.y + 48f;
        if (season != null)
        {
            GUI.Label(new Rect(box.x, rowY, width, 24f), season, statusStyle);
            rowY += 24f;
        }
        if (seaweedNotice != null)
        {
            GUI.Label(new Rect(box.x, rowY, width, 24f), seaweedNotice, statusStyle);
            rowY += 24f;
        }
        if (weatherStatus != null)
        {
            GUI.Label(new Rect(box.x, rowY, width, 24f), weatherStatus, warningStyle);
            rowY += 24f;
        }
        if (showWind)
        {
            windCompass ??= new TideWindCompassHud();
            bool gale = TideDawnStorm.IsActive;
            windCompass.Draw(new Rect(box.x, rowY, width, 24f), downwind, gale ? warningStyle : statusStyle,
                windSpeed, gale);
            rowY += 24f;
        }
        if (diveSignal != null)
            GUI.Label(new Rect(box.x, rowY, width, 25f), diveSignal, statusStyle);
        else if (showStart)
            GUI.Label(new Rect(box.x, rowY, width, 25f), starterAdvice, statusStyle);
        if (leakFeedback != null && InventoryManager.Instance &&
            InventoryManager.ActiveHandSlot?.Get() is Assets.Scripts.Objects.Items.Tablet tablet && tablet &&
            tablet.OnOff && tablet.IsOperable && tablet.Cartridge is Assets.Scripts.Objects.Items.AtmosAnalyser &&
            CursorManager.CursorThing is Assets.Scripts.Objects.Structure target && leakFeedback.TryInspect(target, out var leak))
        {
            var panel = new Rect((Screen.width - 380f) * .5f, Screen.height * .5f + 50f, 380f, 32f);
            GUI.Box(panel, GUIContent.none);
            GUI.Label(panel, $"LEAK   •   {1f - leak.Damage:P0} integrity   •   ~{leak.RateLitersPerSecond:0.#} L/s", warningStyle);
        }
        else if ((frozenPuddles?.Prompt ?? winterIce?.Prompt ?? seaweed?.Prompt) is string prompt)
        {
            float promptWidth = Mathf.Min(425f, Screen.width - 20f);
            float promptHeight = prompt.Contains("\n") ? 48f : 32f;
            var panel = new Rect((Screen.width - promptWidth) * 0.5f, Screen.height * 0.5f + 50f, promptWidth, promptHeight);
            GUI.Box(panel, GUIContent.none);
            GUI.Label(panel, prompt, statusStyle);
        }
    }

    private void DrawWaveCountdown(Rect rect, TideWaveCountdown countdown, float now)
    {
        float red = countdown.RedIntensity(now);
        var fill = Color.Lerp(new Color(0.04f, 0.09f, 0.13f, 0.88f), new Color(0.52f, 0.06f, 0.08f, 0.92f), red);
        var rim = Color.Lerp(new Color(0.47f, 0.8f, 0.91f, 0.66f), new Color(1f, 0.31f, 0.28f, 0.96f), red);
        DrawTimer(rect, countdown.Caption, countdownText, fill, rim);
    }

    private void DrawTimer(Rect rect, string caption, GUIContent value, Color fill, Color rim)
    {
        GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, fill, 0f, 5f);
        GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, rim, 1.5f, 5f);
        GUI.Label(new Rect(rect.x, rect.y + 6f, rect.width, 20f), caption, countdownCaptionStyle);
        GUI.Label(new Rect(rect.x, rect.y + 23f, rect.width, 40f), value, countdownStyle);
    }

    private static string FormatSurfaceTime(double seconds)
    {
        long whole = (long)Math.Max(0d, Math.Ceiling(seconds));
        return $"{whole / 3600:00}:{whole / 60 % 60:00}:{whole % 60:00}";
    }

    private void DisposeVisuals()
    {
        TideOceanFog.Release(ref oceanFog);
        ventVisuals?.Dispose();
        ventVisuals = null;
        swimWake?.Dispose();
        swimWake = null;
        skyClouds?.RestoreLighting();
        TideVisuals previous = visuals;
        visuals = null;
        previous?.Dispose();
    }

    private void LeaveWorld()
    {
        TideGpu.LeaveWorld();
        gpuParticles?.Dispose();
        gpuParticles = null;
        gpuParticleFailed = false;
        watchingCoast = false;
        performance?.Leave();
        performance = null;
        TideSchedule.SetOceanFrame(null);
        TideWeatherFront.Current = default;
        TideClimate.Reset();
        weatherStatus = null;
        TideEvaFlight.Release();
        TideRocketCamera.ResetSession();
        TideDestinationView.Reset();
        landingGhost?.Dispose();
        landingGhost = null;
        landingPreview = null;
        arrivalFade.Reset();
        flightDust?.Dispose();
        flightDust = null;
        expeditionSites.ResetSession();
        rocketEva?.ResetSession();
        rocketBerths?.ResetSession();
        TideSoilClient.Reset();
        soilRefill.Reset();
        hudVisible = false;
        immunitySeconds = 0;
        nextHudTextAt = 0f;
        lastImpactFrame = null;
        impactPass = -1;
        impact?.StopRoomFlooding();
        waterCommands?.Dispose();
        waterCommands = null;
        waterCommandsUnavailable = false;
        roomWater?.ResetSession();
        overflowFeedback?.ResetSession();
        liquidMotion?.ResetSession();
        visibleFalls = null;
        TideDrainMotion.Clear();
        waterfall?.ResetSession();
        spillNetwork?.ResetSession();
        damageGlow.Dispose();
        leakFeedback?.ResetSession();
        surgeNetwork?.ResetSession();
        impact = null;
        solarTides = null;
        impactFailures = 0;
        retryTideClockAt = 0f;
        retryVisualsAt = 0f;
        loggedVisualFailure = false;
        loggedSurfaceWater = false;
        renderClockReady = false;
        clientSurfaceSky = null;
        SetSolarFlareHidden(false);
        loggedVisibleWave = false;
        stationHabitatCommissioned = false;
        loggedHabitatFailure = false;
        nextHabitatCommissionAt = 0f;
        orbitalOutpost.ResetSession();
        lunarTransit.Reset();
        transitRetryAt = 0f;
        firstLanding?.ResetSession();
        lunarImpacts?.Dispose();
        lunarDeposits?.ResetSession();
        lunarImpacts = null;
        lunarSky?.Dispose();
        lunarSky = null;
        cobaltGlints?.Dispose();
        cobaltGlints = null;
        orbitalStatus = null;
        nextOrbitalStatus = 0f;
        TideMoon.ResetOrbit();
        TideSpaceWeather.Clear();
        dives.Reset();
        diveSignal = null;
        tideWind?.ResetSession();
        thunderstorm?.Dispose();
        thunderstorm = null;
        TideSound.Reset();
        nativeAudio?.Reset();
        submergedAudio?.Dispose();
        submergedAudio = null;
        loggedAudioFailure = false;
        coastalAudio?.Dispose();
        coastalAudio = null;
        nextCoastalAudioAt = 0f;
        coastalAudioUnavailable = false;
        groundLightning?.Reset();
        TideLightningRodPower.Reset();
        TideTidalTurbinePower.Reset();
        turbineFeedback?.ResetSession();
        lightningNetwork?.ResetSession();
        weatherFilterNetwork?.ResetSession();
        TideWeatherFilters.ResetSession();
        structureFeedback?.Dispose();
        structureFeedback = null;
        jetpackBubbles?.Dispose();
        jetpackBubbles = null;
        bubblesUnavailable = false;
        DisposeUnderwaterView();
        underwaterUnavailable = false;
        skyClouds?.Dispose();
        skyClouds = null;
        skyCloudsUnavailable = false;
        dawnStorm?.ResetSession();
        tideWaveSignal?.SetFrame(null);
        cameraMotion?.Stop();
        playerWaveNetwork?.ResetSession();
        arrivalNetwork?.ResetSession();
        seaweed?.ResetSession();
        seasonSettings?.ResetSession();
        winterIce?.ResetSession();
        frozenPuddles?.ResetSession();
        TidePlayerWaveMotion.ResetSession();
        structureImpactNetwork?.ResetSession();
        waveRoomBounds.Reset();
        TideSuitPressureWarning.Clear();
        TideDaylightLighting.Clear();
        DisposeVisuals();
    }

    private void OnDestroy()
    {
        menuScene.Dispose();
        GameManager.OnGameStateChange -= OnStateChanged;
        Camera.onPreCull -= RenderLocalWorld;
        LeaveWorld();
        nativeAudio?.Dispose();
        playerWaveNetwork?.Dispose();
        arrivalNetwork?.Dispose();
        seaweed?.Dispose();
        TideClimate.Reset();
        seasonSettings?.Dispose();
        winterIce?.Dispose();
        frozenPuddles?.Dispose();
        structureImpactNetwork?.Dispose();
        lightningNetwork?.Dispose();
        weatherFilterNetwork?.Dispose();
        lightningRodBuildable?.Dispose();
        lunarDefense?.Dispose();
        lunarDeposits?.Dispose();
        firstLanding?.Dispose();
        rocketEva?.Dispose();
        rocketBerths?.Dispose();
        lightningRodPower?.Dispose();
        tidalTurbineBuildable?.Dispose();
        turbineFeedback?.Dispose();
        wavePressureGuard?.Dispose();
        thermalCompatibility?.Dispose();
        tidalTurbinePower?.Dispose();
        TideLightningKnockout.Unregister();
        playerWarningPatches.UnpatchSelf();
        suitLeakPatches.UnpatchSelf();
        daylightPatches.UnpatchSelf();
        puddlePatches.UnpatchSelf();
        observedSoil = null;
        soilPatches.UnpatchSelf();
        stationProtection.UnpatchSelf();
        traderWeather.UnpatchSelf();
        rollCoverPlacement.UnpatchSelf();
        arrivalPatches.UnpatchSelf();
        TideArrivalProtection.Reset();
        cameraMotion?.Dispose();
        windCompass?.Dispose();
        asteroidStart?.Dispose();
        worldStart?.Dispose();
        footsteps?.Dispose();
        swimPose?.Dispose();
        waterMotion?.Dispose();
        apcSubmersion?.Dispose();
        shallows?.Dispose();
        liquidMotion?.Dispose();
        waterfall?.Dispose();
        spillNetwork?.Dispose();
        leakFeedback?.Dispose();
        surgeNetwork?.Dispose();
        oceanIntakes?.Dispose();
        overflowFeedback?.Dispose();
        TideOverflowBuildable.Dispose();
        TideTidalStation.Dispose();
        pipeOverflow?.Dispose();
        mediumRadiator?.Dispose();
        oceanScanner?.Dispose();
        gasGenerator?.Dispose();
        fuelElectrolysis?.Dispose();
        oreOffgas?.Dispose();
        outdoorAtmosphere?.Dispose();
        mannedRoutes?.Dispose();
        creativeTravel?.Dispose();
        expeditionPayload?.Dispose();
        lunarPylons?.Dispose();
        lunarCommunications?.Dispose();
        rocketControls?.Dispose();
        lunarDelivery?.Dispose();
        crewRecipes?.Dispose();
        orbitalClearance?.Dispose();
        shuttleEva?.Dispose();
        lunarFlight?.Dispose();
        evaFlight?.Dispose();
        rocketCamera?.Dispose();
        expeditionVisibility?.Dispose();
        asteroidDeepMining?.Dispose();
        asteroidOres?.Dispose();
        asteroidGravity?.Dispose();
        asteroidTerrain?.Dispose();
        lunarLayout?.Dispose();
        asteroidView?.Dispose();
        orbitalPlanet?.Dispose();
        roomWater?.Dispose();
        persistence?.Dispose();
        tideSolar?.Dispose();
        tideWind?.Dispose();
        dawnStorm?.Dispose();
        galeTemperature?.Dispose();
        tideWaveSignal?.Dispose();
        oreGeneration?.Dispose();
    }
}
