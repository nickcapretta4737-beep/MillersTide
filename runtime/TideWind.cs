using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using HarmonyLib;
using Objects;
using UnityEngine;
using Weather;

namespace MillersTide;

internal sealed class TideWind : IDisposable
{
    private const float MinimumCoastalSpeed = 6f;
    private const float MaximumCoastalSpeed = 10f;
    private const float DaytimeCoastalWindBoost = 0.2f;
    private const float RainWindMultiplier = 1.4f;
    private const float ClearPeakSpeed = MaximumCoastalSpeed * (1f + DaytimeCoastalWindBoost);
    private const float RainPeakSpeed = ClearPeakSpeed * RainWindMultiplier;
    private const float RatedPressureKpa = 25f;
    private const float SunElevationForFullWindBoost = 0.3f;
    private const float AirSpeedResponse = 1.5f;
    private const float PlayerWindCoupling = 0.45f;
    private const float ItemWindCoupling = 0.55f;
    private const float MaximumPlayerAcceleration = 2.5f;
    private const float MaximumItemAcceleration = 4f;
    private const float FullWindPressureKpa = 60f;
    private const float AirflowRefreshSeconds = 0.25f;
    private const float IndoorPowerMultiplier = 1.5f;

    private readonly record struct TurbineConditions(Grid3 RotorGrid, float Airflow, bool WithinWeatherHeight, bool Covered)
    {
        internal float WindSpeed => WithinWeatherHeight ? surfaceWindSpeed : dryWindSpeed;

        internal float Power
        {
            get
            {
                float flowPower = Airflow * Airflow * Airflow;
                return Covered ? Mathf.Min(1f, flowPower * IndoorPowerMultiplier) : flowPower;
            }
        }
    }

    private readonly Harmony patches = new Harmony(TidePlugin.ModId + ".wind");
    private readonly Harmony registryPatches = new Harmony(TidePlugin.ModId + ".wind.registry");
    private readonly Harmony physicsPatches = new Harmony(TidePlugin.ModId + ".wind.physics");
    private readonly Harmony rotorPatches = new Harmony(TidePlugin.ModId + ".wind.rotor");
    private readonly TideWindCrossflow crossflow = new();
    private readonly List<WindTurbineGenerator> turbinesToSample = new();
    private readonly Dictionary<long, TurbineConditions> sampledTurbines = new();
    private readonly bool tracksTurbines;
    private static bool turbineRegistrySeeded;
    private static readonly FieldInfo RotorPivot = AccessTools.DeclaredField(typeof(WindTurbineGenerator), "bladesTransform");
    private static readonly FieldInfo RotorHead = AccessTools.DeclaredField(typeof(WindTurbineGenerator), "headRotator");
    private static readonly HashSet<WindTurbineGenerator> liveTurbines = new();
    private static volatile Dictionary<long, TurbineConditions> conditionsByTurbine;
    private static volatile float dryWindSpeed;
    private static volatile float surfaceWindSpeed;
    private static Vector3 dailyDownwind;
    private static int windPhysicsFrame = -1;
    private static bool windPhysicsActive;
    private static Vector3 physicsWindDirection;
    private static float physicsWindSpeed;
    private static float physicsWindMultiplier;
    private static bool physicsRainActive;
    private float nextAirflowRefresh;
    private bool reportedAirflowError;
    private bool reportedRotorError;

    internal TideWind()
    {
        var generation = AccessTools.DeclaredMethod(typeof(WindTurbineGenerator),
            nameof(WindTurbineGenerator.CalculateGenerationRate), Type.EmptyTypes);
        var pressure = AccessTools.DeclaredMethod(typeof(WindTurbineGenerator),
            nameof(WindTurbineGenerator.GetWorldAtmospherePressure), Type.EmptyTypes);
        var direction = AccessTools.DeclaredMethod(typeof(WindTurbineGenerator),
            nameof(WindTurbineGenerator.GetWindDirection), Type.EmptyTypes);
        if (generation == null || pressure == null || direction == null)
            throw new MissingMethodException("Stationeers wind turbine generation hooks could not be found.");

        try
        {
            patches.Patch(generation, prefix: new HarmonyMethod(typeof(TideWind), nameof(UseCoastalWind)));
            patches.Patch(pressure, prefix: new HarmonyMethod(typeof(TideWind), nameof(UseRotorPressure)));
            patches.Patch(direction, postfix: new HarmonyMethod(typeof(TideWind), nameof(ApplyDailyWindDirection)));
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }

        try
        {
            var thingParameter = new[] { typeof(Thing) };
            var register = AccessTools.DeclaredMethod(typeof(OcclusionManager), nameof(OcclusionManager.Register), thingParameter);
            var deregister = AccessTools.DeclaredMethod(typeof(OcclusionManager), nameof(OcclusionManager.Deregister), thingParameter);
            var clear = AccessTools.DeclaredMethod(typeof(OcclusionManager), nameof(OcclusionManager.ClearAll), Type.EmptyTypes);
            if (register == null || deregister == null || clear == null)
                throw new MissingMethodException("Stationeers thing registration hooks could not be found.");

            registryPatches.Patch(register, postfix: new HarmonyMethod(typeof(TideWind), nameof(TrackTurbine)));
            registryPatches.Patch(deregister, postfix: new HarmonyMethod(typeof(TideWind), nameof(UntrackTurbine)));
            registryPatches.Patch(clear, postfix: new HarmonyMethod(typeof(TideWind), nameof(ClearTurbineRegistry)));
            tracksTurbines = true;
        }
        catch (Exception exception)
        {
            registryPatches.UnpatchSelf();
            ClearTurbineRegistry();
            Debug.LogWarning($"Miller's Tide will scan for turbines without the live registry. {exception.Message}");
        }

        try
        {
            var physics = AccessTools.DeclaredMethod(typeof(DynamicThing), nameof(DynamicThing.PhysicsUpdate), Type.EmptyTypes);
            if (physics == null)
                throw new MissingMethodException("Stationeers dynamic physics update could not be found.");
            physicsPatches.Patch(physics, postfix: new HarmonyMethod(typeof(TideWind), nameof(ApplyCoastalWind)));
            var stormWind = AccessTools.DeclaredMethod(typeof(DynamicThing), nameof(DynamicThing.GetStormWindVector), Type.EmptyTypes);
            if (stormWind != null)
                physicsPatches.Patch(stormWind, postfix: new HarmonyMethod(typeof(TideWind), nameof(ApplyGaleGust)));
            else
                Debug.LogWarning("Miller's Tide will use sustained storm wind without gusts.");
        }
        catch (Exception exception)
        {
            physicsPatches.UnpatchSelf();
            Debug.LogWarning($"Miller's Tide could not apply coastal wind to players and items. {exception.Message}");
        }

        try
        {
            var rotation = AccessTools.DeclaredMethod(typeof(WindTurbineGenerator), "SetTurbineRotationSpeed", new[] { typeof(float) });
            if (rotation == null)
                throw new MissingMethodException("Stationeers wind turbine rotation setter could not be found.");
            rotorPatches.Patch(rotation, prefix: new HarmonyMethod(typeof(TideWind), nameof(ScaleTurbineRotation)));
        }
        catch (Exception exception)
        {
            rotorPatches.UnpatchSelf();
            Debug.LogWarning($"Miller's Tide could not scale turbine rotation with local airflow. {exception.Message}");
        }
    }

    private static void TrackTurbine(Thing __0)
    {
        if (__0 is WindTurbineGenerator turbine && !turbine.IsCursor)
        {
            lock (liveTurbines)
                liveTurbines.Add(turbine);
        }
    }

    private static void UntrackTurbine(Thing __0)
    {
        if (__0 is WindTurbineGenerator turbine)
        {
            lock (liveTurbines)
                liveTurbines.Remove(turbine);
        }
    }

    private static void ClearTurbineRegistry()
    {
        lock (liveTurbines)
        {
            liveTurbines.Clear();
            turbineRegistrySeeded = false;
        }
        conditionsByTurbine = null;
    }

    private void CollectTurbines()
    {
        if (!tracksTurbines)
        {
            foreach (Thing thing in OcclusionManager.AllThings.Active())
            {
                if (thing is WindTurbineGenerator turbine)
                    turbinesToSample.Add(turbine);
            }
            return;
        }

        lock (liveTurbines)
        {
            if (!turbineRegistrySeeded)
            {
                // Seed once after installation or a world reset, then use the live hooks.
                foreach (Thing thing in OcclusionManager.AllThings.Active())
                {
                    if (thing is WindTurbineGenerator turbine)
                        liveTurbines.Add(turbine);
                }
                turbineRegistrySeeded = true;
            }
            turbinesToSample.AddRange(liveTurbines);
        }
    }

    private bool TrySampleRotor(WindTurbineGenerator turbine, GridController world, Vector3 downwind,
        out long id, out TurbineConditions sample)
    {
        id = 0;
        sample = default;
        try
        {
            if (!turbine || turbine.IsBeingDestroyed || turbine.GridController != world)
                return false;
            id = turbine.ReferenceId;
            Vector3 rotor = GetRotorPosition(turbine);
            if (!float.IsFinite(rotor.sqrMagnitude))
                return false;
            bool covered = false;
            float airSpeed = rotor.y >= TideSchedule.SeaLevelAt(rotor.x) && WorldManager.HasGravityAtHeight(rotor.y)
                ? crossflow.Measure(world, rotor, downwind, out covered)
                : 0f;
            float speed = float.IsFinite(airSpeed) ? Mathf.Clamp01(airSpeed) : 0f;
            sample = new TurbineConditions(new WorldGrid(rotor).Value, speed,
                !WeatherManager.IsAboveStormHeight(rotor.y), covered);
            return true;
        }
        catch (Exception error)
        {
            // Discard partial geometry and omit only this rotor until the next sample.
            crossflow.BeginSample();
            if (!reportedRotorError)
                Debug.LogWarning($"Miller's Tide skipped airflow for turbine {id} this sample: {error.Message}");
            reportedRotorError = true;
            return false;
        }
    }

    internal void RefreshOutdoorAir()
    {
        var world = GridController.World;
        if (world?.RoomController == null || Time.unscaledTime < nextAirflowRefresh)
            return;
        nextAirflowRefresh = Time.unscaledTime + AirflowRefreshSeconds;

        try
        {
            CollectTurbines();
            crossflow.BeginSample();
            if (!TryGetDownwind(out Vector3 downwind))
                downwind = Vector3.right;

            Dictionary<long, TurbineConditions> previous = conditionsByTurbine;
            bool changed = previous == null;
            foreach (WindTurbineGenerator turbine in turbinesToSample)
            {
                if (!TrySampleRotor(turbine, world, downwind, out long id, out var sample))
                    continue;
                sampledTurbines[id] = sample;
                if (!changed && (!previous.TryGetValue(id, out var old) ||
                    old.RotorGrid != sample.RotorGrid || !Mathf.Approximately(old.Airflow, sample.Airflow) ||
                    old.WithinWeatherHeight != sample.WithinWeatherHeight || old.Covered != sample.Covered))
                    changed = true;
            }

            // Workers may still be reading the previous dictionary. Published dictionaries are immutable.
            if (changed || previous.Count != sampledTurbines.Count)
                conditionsByTurbine = new Dictionary<long, TurbineConditions>(sampledTurbines);
        }
        catch (Exception error)
        {
            conditionsByTurbine = null;
            if (!reportedAirflowError)
                Debug.LogWarning($"Miller's Tide could not sample turbine airflow: {error.Message}");
            reportedAirflowError = true;
        }
        finally
        {
            turbinesToSample.Clear();
            sampledTurbines.Clear();
        }
    }

    internal void ResetSession()
    {
        TideGaleWind.Reset();
        dryWindSpeed = surfaceWindSpeed = 0f;
        ClearTurbineRegistry();
        dailyDownwind = default;
        windPhysicsFrame = -1;
        nextAirflowRefresh = 0f;
        reportedAirflowError = false;
        reportedRotorError = false;
    }

    private static bool UseRotorPressure(WindTurbineGenerator __instance, ref PressurekPa __result)
    {
        if (!IsMillerSurfaceSession())
            return true;
        __result = RotorPressure(GetTurbineConditions(__instance.ReferenceId));
        return false;
    }

    // Use the same dry path and the planet's gas pressure at blade height, even when
    // a thermal solver is changing a room at the base of the tower.
    private static PressurekPa RotorPressure(TurbineConditions conditions) =>
        conditions.Airflow > 0f
            ? AtmosphericsController.ReadonlyGlobalAtmosphere(conditions.RotorGrid)?.PressureGasses ?? PressurekPa.Zero
            : PressurekPa.Zero;

    private static TurbineConditions GetTurbineConditions(long id) =>
        conditionsByTurbine?.TryGetValue(id, out var conditions) == true ? conditions : default;

    internal static Vector3 GetRotorPosition(WindTurbineGenerator turbine)
    {
        if (RotorPivot?.GetValue(turbine) is Transform pivot && pivot)
            return pivot.position;
        if (RotorHead?.GetValue(turbine) is Transform head && head)
            return head.position;
        return turbine.CenterPosition;
    }

    internal void UpdateDailyHeading(long dawnDay, double secondsUntilDawn)
    {
        dailyDownwind = TideWindSchedule.Downwind(dawnDay, secondsUntilDawn, WorldManager.Seed);
    }

    private static void ApplyDailyWindDirection(ref Vector3 __result)
    {
        if (IsMillerSurfaceSession() && !WeatherManager.IsWeatherEventRunning && dailyDownwind.sqrMagnitude > 0.5f)
            __result = -dailyDownwind;
    }

    internal static bool TryGetDownwind(out Vector3 direction)
    {
        direction = default;
        if (!IsMillerSurfaceSession())
            return false;

        Vector3 downwind = WeatherManager.IsWeatherEventRunning ? WeatherManager.StormDirectionVector :
            dailyDownwind.sqrMagnitude > 0.5f ? dailyDownwind : -WindTurbineGenerator.WindDirection;
        downwind.y = 0f;
        float lengthSquared = downwind.sqrMagnitude;
        if (!float.IsFinite(lengthSquared) || lengthSquared < 0.0001f)
            return false;

        direction = downwind.normalized;
        return true;
    }

    internal static bool TryGetCoastalAir(out Vector3 direction, out float speed)
    {
        speed = surfaceWindSpeed;
        return TryGetDownwind(out direction);
    }

    // Publish m/s each frame, separately from the slower, main-thread rotor geometry checks.
    // Power-network workers, the wind compass and the rotor animation all use these values.
    internal static void UpdateWind()
    {
        float coastal = SampleCoastalSpeed(out _);
        dryWindSpeed = coastal;
        if (TideDawnStorm.IsActive)
        {
            double offset = GameManager.RunSimulation
                ? WeatherManager.GetSecondsWhenNextWeatherEventIsActive()
                : TideWeatherFilterNetwork.EventSeconds(TideWeatherFilters.Gale);
            TideGaleWind.Update(-offset);
            surfaceWindSpeed = TideGaleWind.Speed;
        }
        else
        {
            TideGaleWind.Reset();
            surfaceWindSpeed = IsOrdinaryRain() ? coastal * RainWindMultiplier : coastal;
        }
    }

    private static void ApplyGaleGust(ref Vector3 __result)
    {
        // Called on simulation workers. Let native exposure, altitude and
        // character rules decide which bodies actually receive the wind.
        float speed = TideGaleWind.Speed;
        if (speed > TideGaleWind.Sustained && __result.sqrMagnitude > 0f && TideDawnStorm.IsActive)
            __result *= speed / TideGaleWind.Sustained;
    }

    private static float SampleCoastalSpeed(out float windMultiplier)
    {
        windMultiplier = 1f;
        float strength = WindTurbineGenerator.WindStrength;
        if (!TideSchedule.IsFinite(strength))
            return 0f;

        if (OrbitalSimulation.IsValid)
        {
            float sunElevation = OrbitalSimulation.WorldSunVector.y;
            if (TideSchedule.IsFinite(sunElevation))
                windMultiplier += DaytimeCoastalWindBoost * Mathf.Clamp01(sunElevation / SunElevationForFullWindBoost);
        }

        return Mathf.Lerp(MinimumCoastalSpeed, MaximumCoastalSpeed, strength) * windMultiplier;
    }

    private static void ApplyCoastalWind(DynamicThing __instance)
    {
        if (__instance is not (Human or Item) || !TryGetPhysicsWind() || !__instance || __instance.IsBeingDestroyed ||
            __instance.IsCursor ||
            !__instance.AtmosControl || __instance.ParentSlot != null || __instance.IsBeingDragged ||
            __instance.Joint || __instance.OnConveyor || __instance.IsForceKinematic || !__instance.HasAuthority)
            return;

        bool player = __instance is Human human && !human.IsDead &&
            (human.IsLocalPlayer || human.OrganBrain?.IsOnline == true);
        if (!player && __instance is not Item)
            return;

        Rigidbody body = __instance.ActiveRigidbody;
        var world = GridController.World;
        if (!body || body.isKinematic || world?.RoomController == null)
            return;

        Vector3 position = __instance.CenterPosition;
        if (position.y < TideSchedule.SeaLevelAt(position.x) || !WorldManager.HasGravityAtHeight(position.y))
            return;

        float pressure = __instance.WorldAtmosphere?.PressureGasses.ToFloat() ?? 0f;
        if (!(pressure > 0f) || !TideSchedule.IsFinite(pressure))
            return;

        // Add only downwind force and let the game's fixed step, traction and player input handle motion.
        float rainMultiplier = physicsRainActive && !WeatherManager.IsAboveStormHeight(position.y) ? RainWindMultiplier : 1f;
        float targetSpeed = physicsWindSpeed * rainMultiplier * (player ? PlayerWindCoupling : ItemWindCoupling);
        float response = (targetSpeed - Vector3.Dot(body.velocity, physicsWindDirection)) * AirSpeedResponse;
        if (!(response > 0f) || RoomController.IsRoomValid(world.RoomController.GetRoom(position)) ||
            (Cell.IsInCrewModule(new WorldGrid(position), out var cabin) && !cabin.IsOpen) ||
            AtmosphereHelper.IsSubmerged(position))
            return;

        float accelerationLimit = player ? MaximumPlayerAcceleration * physicsWindMultiplier : MaximumItemAcceleration;
        float acceleration = Mathf.Min(response, accelerationLimit * rainMultiplier);
        body.AddForce(physicsWindDirection * (acceleration * Mathf.Clamp01(pressure / FullWindPressureKpa)), ForceMode.Acceleration);
    }

    private static bool TryGetPhysicsWind()
    {
        int frame = GameManager.FixedUpdateFrame;
        if (frame != windPhysicsFrame)
        {
            // Native weather updates once per main frame. All objects share the wind for this fixed step.
            windPhysicsFrame = frame;
            windPhysicsActive = !WorldManager.IsGamePaused && !HasNativeStorm() &&
                TryGetDownwind(out physicsWindDirection) &&
                (physicsWindSpeed = SampleCoastalSpeed(out physicsWindMultiplier)) > 0f;
            physicsRainActive = windPhysicsActive && IsOrdinaryRain();
        }
        return windPhysicsActive;
    }

    private static bool UseCoastalWind(WindTurbineGenerator __instance, ref float __result)
    {
        if (!IsMillerSurfaceSession())
            return true;

        // Match the native device checks, using the rotor's dry path in place of the support grid.
        __result = 0f;
        if (!__instance || __instance.IsBeingDestroyed || __instance.IsCursor || __instance.IsBroken ||
            !__instance.IsStructureCompleted)
            return false;

        TurbineConditions conditions = GetTurbineConditions(__instance.ReferenceId);
        float speed = conditions.WindSpeed;
        if (conditions.Airflow <= 0f || !(speed > 0f))
            return false;

        // Don't re-enter the device's pressure hooks or read a second airflow snapshot.
        // Preserve Stationeers' vacuum cutoff and working pressure range.
        float pressure = RotorPressure(conditions).ToFloat();
        if (pressure >= 1f && float.IsFinite(pressure))
            __result = OutdoorPower(__instance, speed, Mathf.Clamp(pressure, 5f, RatedPressureKpa)) * conditions.Power;
        return false;
    }

    // Interpolate the same rated points in every weather state. Keep the old 6 m/s output,
    // then leave headroom for daylight, rain and the full 36–60 m/s range of gale gusts.
    internal static float OutdoorPower(WindTurbineGenerator turbine, float speed, float pressure)
    {
        float rated = turbine.MAXPowerOutput;
        float storm = turbine.MaxPowerOutputStorm;
        float density = Mathf.Clamp01(pressure / RatedPressureKpa);
        float baseWatts = Mathf.Min(rated, 1.4f * RatedPressureKpa * turbine.NoiseIntensity);
        if (speed <= MinimumCoastalSpeed)
            return baseWatts * density * Mathf.Clamp01(speed / MinimumCoastalSpeed);
        if (speed <= ClearPeakSpeed)
            return density * Mathf.Lerp(baseWatts, rated,
                (speed - MinimumCoastalSpeed) / (ClearPeakSpeed - MinimumCoastalSpeed));
        if (speed <= RainPeakSpeed)
            return Mathf.Min(storm, density * rated * speed / ClearPeakSpeed);

        // Stationeers' storm minimum is 1% of storm rating per m/s of sustained wind.
        float floor = TideGaleWind.Sustained / 100f;
        float sustained = storm * Mathf.Max(floor, 0.8f * density);
        if (speed <= TideGaleWind.Sustained)
            return Mathf.Lerp(Mathf.Min(storm, density * rated * RainWindMultiplier), sustained,
                (speed - RainPeakSpeed) / (TideGaleWind.Sustained - RainPeakSpeed));
        return Mathf.Lerp(sustained, storm * Mathf.Max(floor, density),
            (speed - TideGaleWind.Sustained) / (TideGaleWind.Peak - TideGaleWind.Sustained));
    }

    private static void ScaleTurbineRotation(WindTurbineGenerator __instance, ref float __0)
    {
        if (__0 <= 0f || !IsMillerSurfaceSession())
            return;

        TurbineConditions conditions = GetTurbineConditions(__instance.ReferenceId);
        float speed = conditions.WindSpeed * conditions.Airflow;
        // Keep the native animator and sound pitch in [0,1] with room to accelerate during gusts.
        __0 = Mathf.Clamp01((1f + ClearPeakSpeed / TideGaleWind.Peak) * speed / (ClearPeakSpeed + speed));
    }

    private static bool IsMillerSurfaceSession() =>
        GameManager.GameState == GameState.Running && WorldManager.CurrentWorldId == TidePlugin.WorldId;

    private static bool HasNativeStorm() =>
        WeatherManager.IsWeatherEventRunning && WeatherManager.CurrentWeatherEvent?.StormEffect != null;

    private static bool IsOrdinaryRain() => TideWeatherFront.Current.Electrical || (WeatherManager.IsWeatherEventRunning &&
        WeatherManager.CurrentWeatherEvent is { StormEffect: null } weather && weather.IdHash == WeatherManager.RainWeatherEvent);

    public void Dispose()
    {
        rotorPatches.UnpatchSelf();
        physicsPatches.UnpatchSelf();
        registryPatches.UnpatchSelf();
        patches.UnpatchSelf();
        ResetSession();
    }
}
