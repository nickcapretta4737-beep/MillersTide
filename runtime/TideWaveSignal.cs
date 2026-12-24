using System;
using System.Text;
using System.Threading;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Localization2;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Motherboards;
using HarmonyLib;
using Weather;

namespace MillersTide;

internal sealed class TideWaveSignal : IDisposable
{
    private const int Clear = 0;
    private const int Incoming = 1;
    private const int Unsafe = 2;
    private const double LeadSeconds = 30d;
    private const double WakeMarginSeconds = 5d;
    private const double MaximumImpactLag = 2d;
    private const double Unavailable = -1d;

    private static readonly int AsteroidShower = UnityEngine.Animator.StringToHash("MillerTideAsteroidShower");
    private static readonly int SolarStorm = UnityEngine.Animator.StringToHash("MillerTideSolarStorm");
    private readonly Harmony patches = new Harmony(TidePlugin.ModId + ".wavesignal");
    private static PublishedFrame currentFrame;

    private sealed class PublishedFrame
    {
        internal readonly TideSchedule.Frame Value;
        internal readonly int Seed;
        internal readonly TideWeatherFront Front;
        internal readonly TideSchedule.Frame? Committed;
        internal readonly bool ForecastSettled;
        internal readonly bool Interrupted;
        internal readonly long PublishedAt = System.Diagnostics.Stopwatch.GetTimestamp();

        internal PublishedFrame(TideSchedule.Frame frame, TideSchedule.Frame? committed, int seed, bool interrupted = false)
        {
            Value = frame;
            Seed = seed;
            Interrupted = interrupted;
            Front = interrupted ? default : TideWeatherFront.Current;
            Committed = committed;
            ForecastSettled = !committed.HasValue || frame.WorldSeconds - committed.Value.WorldSeconds <= MaximumImpactLag;
        }
    }

    internal TideWaveSignal()
    {
        var read = AccessTools.DeclaredMethod(typeof(WeatherStation), nameof(WeatherStation.GetLogicValue),
            new[] { typeof(LogicType) });
        var canRead = AccessTools.DeclaredMethod(typeof(WeatherStation), nameof(WeatherStation.CanLogicRead),
            new[] { typeof(LogicType) });
        var tooltip = AccessTools.DeclaredMethod(typeof(WeatherStation), nameof(WeatherStation.GetExtendedText), Type.EmptyTypes);
        if (read == null || canRead == null || tooltip == null)
            throw new MissingMethodException("Stationeers weather station forecast interfaces could not be found.");

        try
        {
            patches.Patch(read, postfix: new HarmonyMethod(typeof(TideWaveSignal), nameof(ReportLocalWeather)));
            patches.Patch(canRead, postfix: new HarmonyMethod(typeof(TideWaveSignal), nameof(AllowWaveSignalsRead)));
            patches.Patch(tooltip, postfix: new HarmonyMethod(typeof(TideWaveSignal), nameof(ShowLocalForecast)));
            TideWeatherFilters.Register(patches);
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    internal void SetFrame(TideSchedule.Frame? frame, TideSchedule.Frame? committed = null)
    {
        // Publishing an immutable frame lets the IC simulation read one coherent clock sample.
        Volatile.Write(ref currentFrame, frame.HasValue ? new PublishedFrame(frame.Value, committed, WorldManager.Seed) : null);
    }

    // A failed orbital clock read can trigger several seconds of retries. Older
    // door scripts check only the event hash. Don't clear a warning already in
    // effect at that station until a live frame can confirm it is safe.
    internal void SuspendClock()
    {
        var last = Volatile.Read(ref currentFrame);
        if (last == null || last.Interrupted) return;
        Volatile.Write(ref currentFrame, new PublishedFrame(last.Value, last.Committed, last.Seed, interrupted: true));
    }

    private static void AllowWaveSignalsRead(WeatherStation __instance, LogicType __0, ref bool __result)
    {
        if ((__0 is LogicType.Setting or LogicType.Output || IsForecastField(__0)) && IsMillerStation(__instance))
            __result = true;
        else if (__0 is LogicType.Mode or LogicType.On or LogicType.Power or LogicType.Error or
                 LogicType.NextWeatherHash or LogicType.NextWeatherEventTime && IsDedicated(__instance))
            __result = true;
    }

    private static void ReportLocalWeather(WeatherStation __instance, LogicType __0, ref double __result)
    {
        if (IsDedicated(__instance))
        {
            // Leave device fields such as On and Power to the real device. No native
            // storm, room classification or configurable filter can clear a tidal alert.
            if (__0 == LogicType.Setting) __result = TideWeatherFilters.Wave;
            else if (__0 is LogicType.Mode or LogicType.Output or LogicType.Error or LogicType.NextWeatherHash or
                     LogicType.NextWeatherEventTime || IsForecastField(__0))
                __result = ReadDedicated(__instance, __0);
            return;
        }
        if (__0 is LogicType.Mode or LogicType.NextWeatherEventTime or LogicType.NextWeatherHash)
        {
            if (!IsMillerStation(__instance) || !TryStationPosition(__instance, out float east, out _, out bool lunar)) return;
            if (lunar)
            {
                TryLunarForecast(__instance, out var reading);
                __result = reading.Read(__0);
                return;
            }
            __result = HasOutdoorPower(__instance)
                ? StationForecast(east, TideWeatherFilters.Read(__instance), __0 == LogicType.NextWeatherEventTime).Read(__0)
                : 0d;
            return;
        }

        if ((__0 is LogicType.Setting or LogicType.Output || IsForecastField(__0)) && IsMillerStation(__instance))
        {
            int filter = TideWeatherFilters.Read(__instance);
            if (__0 == LogicType.Setting)
            {
                __result = filter;
                return;
            }
            if ((filter != 0 && filter != TideWeatherFilters.Wave) ||
                !TrySurfacePosition(__instance, out float east, out float height) || !HasOutdoorPower(__instance))
            {
                __result = __0 == LogicType.Output ? 0d : Unavailable;
                return;
            }
            if (__0 == LogicType.Output)
            {
                // Optional map-wide horn. Local gates use the normal event fields.
                __result = Volatile.Read(ref currentFrame)?.Value.Active == true ? 1d : 0d;
                return;
            }
            __result = TryGetLocalForecast(east, height, out var forecast)
                ? __0 switch
                {
                    LogicType.Time => forecast.Seconds,
                    LogicType.Horizontal => forecast.SourceBearing,
                    _ => forecast.PeakPressurePsi
                }
                : Unavailable;
        }
    }

    internal static bool IsDedicated(WeatherStation station) =>
        WorldManager.CurrentWorldId == TidePlugin.WorldId && station.PrefabName == TideTidalStation.StructureName;

    private static bool TryDedicatedForecast(WeatherStation station, out LocalForecast forecast)
    {
        forecast = default;
        if (station.IsCursor || station.IsBeingDestroyed || !station.IsStructureCompleted ||
            !station.OnOff || !station.Powered || station.Error != 0 ||
            !TrySurfacePosition(station, out float east, out float height)) return false;
        var published = Volatile.Read(ref currentFrame);
        if (published == null || !TideSchedule.IsFinite(published.Value.WorldSeconds) ||
            (GameManager.GameState == GameState.Running && System.Diagnostics.Stopwatch.GetTimestamp() -
                published.PublishedAt > MaximumImpactLag * System.Diagnostics.Stopwatch.Frequency)) return false;
        return TryGetLocalForecast(east, height, out forecast, published);
    }

    internal static int DedicatedMode(WeatherStation station) =>
        TryDedicatedForecast(station, out var forecast) ? forecast.Mode : Unsafe;

    private static double ReadDedicated(WeatherStation station, LogicType field)
    {
        bool valid = TryDedicatedForecast(station, out var forecast);
        int mode = valid ? forecast.Mode : Unsafe;
        return field switch
        {
            LogicType.Mode => mode,
            LogicType.Output => mode == Clear ? 0 : 1,
            LogicType.Error => valid ? 0 : 1,
            LogicType.NextWeatherHash => mode == Clear ? 0 : TideWeatherFilters.Wave,
            _ when !valid => Unavailable,
            LogicType.NextWeatherEventTime => mode == Clear ? 0 : forecast.EventSeconds,
            LogicType.Time => forecast.Seconds,
            LogicType.Horizontal => forecast.SourceBearing,
            _ => forecast.PeakPressurePsi
        };
    }

    private readonly struct WeatherReading
    {
        internal readonly int Mode;
        internal readonly double Seconds;
        internal readonly int Hash;

        internal WeatherReading(int mode, double seconds, int hash)
        {
            Mode = mode;
            Seconds = seconds;
            Hash = hash;
        }

        internal double Read(LogicType type) => type switch
        {
            LogicType.Mode => Mode,
            LogicType.NextWeatherEventTime => Seconds,
            _ => Hash
        };
    }

    // Read the same host seed and synchronized world time as the lunar HUD.
    // Only a station physically on the Moon substitutes these local events.
    private static bool TryLunarForecast(WeatherStation station, out WeatherReading reading)
    {
        reading = default;
        var published = Volatile.Read(ref currentFrame);
        if (published == null || station.IsCursor || station.IsBeingDestroyed || station.Error != 0 ||
            !HasOutdoorPower(station)) return false;
        double elapsed = published.Value.WorldSeconds, period = published.Value.SunsetInterval;
        if (!double.IsFinite(elapsed) || elapsed < 0d || !double.IsFinite(period) || period < 30d) return false;

        double age = TideLunarImpacts.Age(elapsed, period, published.Seed, out _);
        int hash = AsteroidShower;
        if (age < -TideLunarImpacts.WarningSeconds || age > TideLunarImpacts.Duration)
        {
            age = TideSpaceWeather.Age(elapsed, period, published.Seed);
            if (age < -TideSpaceWeather.Warning || age >= TideSpaceWeather.Duration) return !published.Interrupted;
            hash = SolarStorm;
        }
        // Hold a known alert through a clock retry, as on the surface.
        reading = published.Interrupted ? new WeatherReading(Unsafe, Unavailable, hash) :
            new WeatherReading(age < 0d ? Incoming : Unsafe, -age, hash);
        return !published.Interrupted;
    }

    private static WeatherReading StationForecast(float east, int filter, bool needSeconds)
    {
        var published = Volatile.Read(ref currentFrame);

        // Filtering selects an event. Its mode, hash and signed clock always
        // follow the same rules, including when two stations see different events.
        if (filter == 0 || filter == TideWeatherFilters.Wave)
        {
            if (TryWaveEvent(published, east, out var wave))
                return published.Interrupted ? new WeatherReading(Unsafe, Unavailable, TideWeatherFilters.Wave) : wave;
            if (filter != 0) return default;
        }

        // Keep existing door scripts safe. A local wave outranks the gale,
        // then come electrical storms, native rain and fog or calm advisories.
        int hash = WeatherManager.CurrentWeatherEvent?.IdHash ?? 0;
        TideWeatherFront front = published?.Front ?? default;
        int frontHash = front.Id == TideWeatherFront.SuperstormId ? TideWeatherFilters.Superstorm :
            front.Id == TideWeatherFront.FogId ? TideWeatherFilters.OceanFog :
            front.Id == TideWeatherFront.CalmId ? TideWeatherFilters.DeadCalm : 0;
        bool takesPriority = hash == 0 || (hash == TideWeatherFilters.Rain && frontHash == TideWeatherFilters.Superstorm);
        if (frontHash != 0 && (filter == frontHash || (filter == 0 && takesPriority)))
            return new WeatherReading(front.Seconds > 0d ? Incoming : Unsafe, front.Seconds, frontHash);
        if (hash == 0 || (filter != 0 && hash != filter)) return default;
        bool active = WeatherManager.IsWeatherEventRunning;
        // Mode and hash reads don't need the native or network countdown.
        if (!needSeconds) return new WeatherReading(active ? Unsafe : Incoming, 0d, hash);
        double time = GameManager.RunSimulation
            ? WeatherManager.GetSecondsWhenNextWeatherEventIsActive()
            : TideWeatherFilterNetwork.EventSeconds(hash);
        return new WeatherReading(active ? Unsafe : Incoming,
            active ? Math.Min(0d, time) : Math.Max(0d, time), hash);
    }

    // Only grant a rain exception with a synchronized local forecast.
    // Rain's own mist is distinct from the map's dense ocean fog event.
    internal static bool CanLandInRain(float east)
    {
        if (WeatherManager.CurrentWeatherEvent is not { StormEffect: null } rain ||
            rain.IdHash != WeatherManager.RainWeatherEvent) return false;
        var published = Volatile.Read(ref currentFrame);
        return published != null && !published.Interrupted && IsValidFrame(published.Value, east) &&
            !published.Front.Electrical && !published.Front.FogActive &&
            !TryWaveEvent(published, east, out _);
    }

    private static bool TryWaveEvent(PublishedFrame published, float east, out WeatherReading reading)
    {
        reading = default;
        if (published == null || !IsValidFrame(published.Value, east)) return false;

        int mode = GetTideMode(published.Value, east, out double seconds);
        // A busy server can still be applying the wake after the visual crest
        // passes. Keep gates closed until the simulation has cleared the site.
        if (mode == Clear && !published.ForecastSettled && published.Committed is { } prior &&
            IsValidFrame(prior, east))
        {
            GetTideMode(prior, east, out double previousSeconds);
            double elapsed = published.Value.WorldSeconds - prior.WorldSeconds;
            if (previousSeconds <= elapsed)
            {
                mode = Unsafe;
                seconds = previousSeconds - elapsed;
            }
        }
        if (mode == Clear) return false;
        reading = new WeatherReading(mode, seconds, TideWeatherFilters.Wave);
        return true;
    }

    private static bool IsForecastField(LogicType type) =>
        type is LogicType.Time or LogicType.Horizontal or LogicType.Pressure;

    private static void ShowLocalForecast(WeatherStation __instance, StringBuilder __result)
    {
        if (IsDedicated(__instance))
        {
            // Only remove the exact localized lines appended by WeatherStation.
            if (__instance.IsWeatherScheduled) RemoveWeatherNotice(__result);
            RemoveLine(__result, GameStrings.DeviceMustBeOutside.AsString(__instance.ToTooltip()));
            if (!TryDedicatedForecast(__instance, out var tide))
            {
                __result.AppendLine("Tidal signal unavailable • Keep gates closed");
                return;
            }
            if (tide.King) __result.AppendLine("KING TIDE • 300 m crest • Double wake");
            string bearing = tide.SourceBearing == 90 ? "east" : "west";
            __result.AppendLine(tide.Mode == Unsafe ? "Crest or wake passing • Keep gates closed" :
                $"Wave from the {bearing} in {Math.Ceiling(tide.Seconds):0} s • " +
                (tide.Mode == Incoming ? "Close gates" : "Local tide clear"));
            return;
        }
        if (!IsMillerStation(__instance) || !TryStationPosition(__instance, out float east, out float height, out bool lunar))
            return;
        if (lunar)
        {
            if (__instance.IsWeatherScheduled) RemoveWeatherNotice(__result);
            if (!TryLunarForecast(__instance, out var moon))
                __result.AppendLine("Lunar forecast unavailable");
            else if (moon.Mode == Clear)
                __result.AppendLine("Lunar weather clear");
            else
            {
                string hazard = moon.Hash == AsteroidShower ? "Lunar asteroid shower" : "Solar storm";
                __result.AppendLine(moon.Mode == Incoming ? $"{hazard} in {Math.Ceiling(moon.Seconds):0} s" : $"{hazard} active");
            }
            return;
        }
        int filter = TideWeatherFilters.Read(__instance);
        bool powered = HasOutdoorPower(__instance);
        if (powered && (filter == 0 || filter == TideWeatherFilters.Wave) &&
            TryGetLocalForecast(east, height, out var kingCheck) && kingCheck.King)
            __result.AppendLine("KING TIDE • 300 m crest • Double wake");
        if (filter != 0)
        {
            // Vanilla adds its global "weather coming" line even on a station
            // tracking an unrelated event. Keep all other device and room text.
            if (__instance.IsWeatherScheduled)
                RemoveWeatherNotice(__result);
            string name = filter == TideWeatherFilters.Wave ? "Wave" :
                filter == TideWeatherFilters.Rain ? "Rain" :
                filter == TideWeatherFilters.Gale ? "Dawn gale" :
                filter == TideWeatherFilters.Superstorm ? "Electrical superstorm" :
                filter == TideWeatherFilters.DeadCalm ? "Dead calm" : "Dense ocean fog";
            var reading = powered ? StationForecast(east, filter, needSeconds: true) : default;
            bool usesClock = filter != TideWeatherFilters.Rain && filter != TideWeatherFilters.Gale;
            string status = !powered || (usesClock &&
                Volatile.Read(ref currentFrame)?.Interrupted != false) ? "forecast unavailable" :
                reading.Mode == Unsafe ? "active" :
                reading.Mode == Incoming ? $"incoming in {Math.Ceiling(reading.Seconds):0} s" : "clear";
            __result.AppendLine($"IC10 filter • {name} • {status}");
            return;
        }
        if (!powered || !TryGetLocalForecast(east, height, out var forecast))
        {
            __result.AppendLine("Tidal forecast unavailable");
            return;
        }
        if (forecast.Mode == Unsafe)
            __result.AppendLine("Tidal crest or wake passing");
        else
            __result.AppendLine($"Tidal crest in {Math.Ceiling(forecast.Seconds):0} s");
        if (Volatile.Read(ref currentFrame)?.Front.Advisory() is string advisory)
            __result.AppendLine(advisory);
        string source = forecast.SourceBearing == 90 ? "east" : "west";
        __result.AppendLine($"Wave from {source} ({forecast.SourceBearing:000}°), up to {forecast.PeakPressurePsi:0} psi exposed");
    }

    private static void RemoveWeatherNotice(StringBuilder text) => RemoveLine(text, GameStrings.WeatherEventComing.AsString());

    private static void RemoveLine(StringBuilder text, string line)
    {
        string suffix = line + Environment.NewLine;
        int start = text.Length - suffix.Length;
        if (start < 0) return;
        for (int i = 0; i < suffix.Length; i++)
            if (text[start + i] != suffix[i]) return;
        text.Length = start;
    }

    internal static bool IsMillerStation(WeatherStation station) =>
        WorldManager.CurrentWorldId == TidePlugin.WorldId &&
        station.PrefabName is "StructureWeatherStation" or TideTidalStation.StructureName;

    private static bool TrySurfacePosition(WeatherStation station, out float east, out float height) =>
        TryStationPosition(station, out east, out height, out bool lunar) && !lunar;

    private static bool TryStationPosition(WeatherStation station, out float east, out float height, out bool lunar)
    {
        east = height = 0f;
        lunar = false;
        if (GameManager.GameState is not (GameState.Running or GameState.Paused)) return false;
        var position = station.Position;
        east = position.x;
        height = position.y;
        if (WorldManager.HasGravityAtHeight(height)) return true;
        lunar = TideLunarSite.Contains(position);
        return lunar;
    }

    private static bool HasOutdoorPower(WeatherStation station) =>
        station.IsStructureCompleted && station.OnOff && station.Powered &&
        station.GridController?.RoomController is RoomController rooms && rooms.GetRoom(station.GridPosition) == null;

    private readonly struct LocalForecast
    {
        internal readonly int Mode;
        internal readonly double EventSeconds;
        internal double Seconds => Math.Max(0d, EventSeconds);
        internal readonly int SourceBearing;
        internal readonly float PeakPressurePsi;
        internal readonly bool King;

        internal LocalForecast(int mode, double seconds, float travelDirection, float height, long pass)
        {
            Mode = mode;
            EventSeconds = seconds;
            SourceBearing = TideSchedule.SourceBearing(travelDirection);
            King = TideSchedule.IsKingTide(pass);
            PeakPressurePsi = TideSchedule.PressureForPass(pass) *
                TideSchedule.CrestDepthFraction(height, TideSchedule.SeaLevel, TideSchedule.HeightForPass(pass));
        }
    }

    private static bool TryGetLocalForecast(float east, float height, out LocalForecast forecast) =>
        TryGetLocalForecast(east, height, out forecast, Volatile.Read(ref currentFrame));

    private static bool TryGetLocalForecast(float east, float height, out LocalForecast forecast, PublishedFrame published)
    {
        forecast = default;
        if (published?.ForecastSettled != true || published.Interrupted)
            return false;

        TideSchedule.Frame frame = published.Value;
        if (!IsValidFrame(frame, east) || !TideSchedule.IsFinite(height))
            return false;

        int mode = GetTideMode(frame, east, out double seconds);
        // At the far edge, the previous wake can still be crossing after the forecast rolls over.
        float direction = mode == Unsafe
            ? (TideSchedule.SecondsSinceCrest(frame, east) >= 0d ? frame.Direction : -frame.Direction)
            : TideSchedule.DirectionOfNextCrest(frame, east);
        long pass = direction == frame.Direction ? frame.Pass : frame.Pass + (mode == Unsafe ? -1 : 1);
        forecast = new LocalForecast(mode, seconds, direction, height, pass);
        return true;
    }

    private static bool IsValidFrame(TideSchedule.Frame frame, float eastCoordinate) =>
        TideSchedule.IsFinite(frame.PassedSeconds) && TideSchedule.IsFinite(frame.SunsetInterval) &&
        frame.SunsetInterval > 0d && TideSchedule.IsFinite(eastCoordinate);

    internal static int GetTideMode(TideSchedule.Frame frame, float eastCoordinate) =>
        GetTideMode(frame, eastCoordinate, out _);

    private static int GetTideMode(TideSchedule.Frame frame, float eastCoordinate, out double eventSeconds)
    {
        eventSeconds = Unavailable;
        if (!IsValidFrame(frame, eastCoordinate))
            return Unsafe;

        double sinceCrest = TideSchedule.SecondsSinceCrest(frame, eastCoordinate);
        if (StillInWake(sinceCrest, frame.Pass))
        {
            eventSeconds = -sinceCrest;
            return Unsafe;
        }

        if (sinceCrest < 0d)
        {
            // The live clock moves to the next pass as the previous tail leaves the map.
            // Keep reporting the previous wake at the far edge until its margin also clears.
            var previous = new TideSchedule.Frame(frame.WorldSeconds, frame.Pass - 1,
                frame.PassedSeconds + frame.SunsetInterval, frame.SunsetInterval);
            double sincePrevious = TideSchedule.SecondsSinceCrest(previous, eastCoordinate);
            if (StillInWake(sincePrevious, previous.Pass))
            {
                eventSeconds = -sincePrevious;
                return Unsafe;
            }
        }

        eventSeconds = TideSchedule.SecondsToNextCrest(frame, eastCoordinate);
        return eventSeconds <= LeadSeconds ? Incoming : Clear;
    }

    private static bool StillInWake(double sinceCrest, long pass) =>
        sinceCrest >= 0d && sinceCrest <= TideSchedule.TailSecondsForPass(pass) + WakeMarginSeconds;

    public void Dispose()
    {
        SetFrame(null);
        patches.UnpatchSelf();
    }
}
