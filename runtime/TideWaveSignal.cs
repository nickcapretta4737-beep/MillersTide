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

    private readonly Harmony patches = new Harmony(TidePlugin.ModId + ".wavesignal");
    private static PublishedFrame currentFrame;

    private sealed class PublishedFrame
    {
        internal readonly TideSchedule.Frame Value;
        internal readonly TideWeatherFront Front;
        internal readonly TideSchedule.Frame? Committed;
        internal readonly bool ForecastSettled;

        internal PublishedFrame(TideSchedule.Frame frame, TideSchedule.Frame? committed)
        {
            Value = frame;
            Front = TideWeatherFront.Current;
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
        Volatile.Write(ref currentFrame, frame.HasValue ? new PublishedFrame(frame.Value, committed) : null);
    }

    private static void AllowWaveSignalsRead(WeatherStation __instance, LogicType __0, ref bool __result)
    {
        if ((__0 is LogicType.Setting or LogicType.Output || IsForecastField(__0)) && IsMillerStation(__instance))
            __result = true;
    }

    private static void ReportLocalWeather(WeatherStation __instance, LogicType __0, ref double __result)
    {
        if (__0 is LogicType.Setting or LogicType.Mode or LogicType.NextWeatherEventTime or LogicType.NextWeatherHash)
        {
            if (!IsMillerStation(__instance)) return;
            int filter = TideWeatherFilters.Read(__instance);
            if (__0 == LogicType.Setting)
            {
                __result = filter;
                return;
            }
            if (IsSurfaceStation(__instance))
                __result = StationForecast(__instance, filter).Read(__0);
            return;
        }

        if ((__0 == LogicType.Output || IsForecastField(__0)) && IsMillerStation(__instance))
        {
            int filter = TideWeatherFilters.Read(__instance);
            bool waveSource = (filter == 0 || filter == TideWeatherFilters.Wave) &&
                IsSurfaceStation(__instance) && HasOutdoorPower(__instance);
            if (__0 == LogicType.Output)
            {
                // Optional map-wide horn. Local gates use the normal event fields.
                __result = waveSource && Volatile.Read(ref currentFrame)?.Value.Active == true ? 1d : 0d;
                return;
            }
            __result = waveSource && TryGetLocalForecast(__instance, out var forecast)
                ? __0 switch
                {
                    LogicType.Time => forecast.Seconds,
                    LogicType.Horizontal => forecast.SourceBearing,
                    _ => forecast.PeakPressurePsi
                }
                : Unavailable;
        }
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

    private static WeatherReading StationForecast(WeatherStation station, int filter)
    {
        if (!HasOutdoorPower(station)) return default;
        var published = Volatile.Read(ref currentFrame);

        // Filtering selects an event. Its mode, hash and signed clock always
        // follow the same rules, including when two stations see different events.
        if (filter == 0 || filter == TideWeatherFilters.Wave)
        {
            if (TryWaveEvent(published, station.Position.x, out var wave)) return wave;
            if (filter != 0) return default;
        }

        // Keep existing door scripts safe. A local wave outranks the gale,
        // then come electrical storms, native rain and visibility advisories.
        int hash = WeatherManager.CurrentWeatherEvent?.IdHash ?? 0;
        TideWeatherFront front = published?.Front ?? default;
        int frontHash = front.Id == TideWeatherFront.SuperstormId ? TideWeatherFilters.Superstorm :
            front.Id == TideWeatherFront.FogId ? TideWeatherFilters.OceanFog : 0;
        bool takesPriority = hash == 0 || (hash == TideWeatherFilters.Rain && frontHash == TideWeatherFilters.Superstorm);
        if (frontHash != 0 && (filter == frontHash || (filter == 0 && takesPriority)))
            return new WeatherReading(front.Seconds > 0d ? Incoming : Unsafe, front.Seconds, frontHash);
        if (hash == 0 || (filter != 0 && hash != filter)) return default;
        bool active = WeatherManager.IsWeatherEventRunning;
        double time = GameManager.RunSimulation
            ? WeatherManager.GetSecondsWhenNextWeatherEventIsActive()
            : TideWeatherFilterNetwork.EventSeconds(hash);
        return new WeatherReading(active ? Unsafe : Incoming,
            active ? Math.Min(0d, time) : Math.Max(0d, time), hash);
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
        if (!IsSurfaceStation(__instance))
            return;
        int filter = TideWeatherFilters.Read(__instance);
        if (filter != 0)
        {
            // Vanilla adds its global "weather coming" line even on a station
            // tracking an unrelated event. Keep all other device and room text.
            if (__instance.IsWeatherScheduled)
                RemoveWeatherNotice(__result);
            string name = filter == TideWeatherFilters.Wave ? "Wave" :
                filter == TideWeatherFilters.Rain ? "Rain" :
                filter == TideWeatherFilters.Gale ? "Dawn gale" :
                filter == TideWeatherFilters.Superstorm ? "Electrical superstorm" : "Dense ocean fog";
            var reading = StationForecast(__instance, filter);
            bool usesClock = filter != TideWeatherFilters.Rain && filter != TideWeatherFilters.Gale;
            string status = !HasOutdoorPower(__instance) || (usesClock &&
                reading.Mode == Clear && Volatile.Read(ref currentFrame) == null) ? "forecast unavailable" :
                reading.Mode == Unsafe ? "active" :
                reading.Mode == Incoming ? $"incoming in {Math.Ceiling(reading.Seconds):0} s" : "clear";
            __result.AppendLine($"IC10 filter • {name} • {status}");
            return;
        }
        if (!HasOutdoorPower(__instance) || !TryGetLocalForecast(__instance, out var forecast))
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

    private static void RemoveWeatherNotice(StringBuilder text)
    {
        string suffix = GameStrings.WeatherEventComing.AsString() + Environment.NewLine;
        int start = text.Length - suffix.Length;
        if (start < 0) return;
        for (int i = 0; i < suffix.Length; i++)
            if (text[start + i] != suffix[i]) return;
        text.Length = start;
    }

    internal static bool IsMillerStation(WeatherStation station) =>
        WorldManager.CurrentWorldId == TidePlugin.WorldId && station.PrefabName == "StructureWeatherStation";

    private static bool IsSurfaceStation(WeatherStation station) =>
        GameManager.GameState is GameState.Running or GameState.Paused && IsMillerStation(station) &&
        WorldManager.HasGravityAtHeight(station.Position.y);

    private static bool HasOutdoorPower(WeatherStation station) =>
        station.IsStructureCompleted && station.OnOff && station.Powered &&
        station.GridController?.RoomController is RoomController rooms && rooms.GetRoom(station.GridPosition) == null;

    private readonly struct LocalForecast
    {
        internal readonly int Mode;
        internal readonly double Seconds;
        internal readonly int SourceBearing;
        internal readonly float PeakPressurePsi;

        internal LocalForecast(int mode, double seconds, float travelDirection, float height, long pass)
        {
            Mode = mode;
            Seconds = Math.Max(0d, seconds);
            SourceBearing = TideSchedule.SourceBearing(travelDirection);
            PeakPressurePsi = TideSchedule.PressureForPass(pass) *
                TideSchedule.CrestDepthFraction(height, TideSchedule.SeaLevel, TideSchedule.HeightForPass(pass));
        }
    }

    private static bool TryGetLocalForecast(WeatherStation station, out LocalForecast forecast)
    {
        forecast = default;
        PublishedFrame published = Volatile.Read(ref currentFrame);
        if (published?.ForecastSettled != true)
            return false;

        TideSchedule.Frame frame = published.Value;
        float east = station.Position.x;
        float height = station.Position.y;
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
        if (StillInWake(sinceCrest))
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
            if (StillInWake(sincePrevious))
            {
                eventSeconds = -sincePrevious;
                return Unsafe;
            }
        }

        eventSeconds = TideSchedule.SecondsToNextCrest(frame, eastCoordinate);
        return eventSeconds <= LeadSeconds ? Incoming : Clear;
    }

    private static bool StillInWake(double sinceCrest) =>
        sinceCrest >= 0d && sinceCrest <= TideSchedule.TailSeconds + WakeMarginSeconds;

    public void Dispose()
    {
        Volatile.Write(ref currentFrame, null);
        patches.UnpatchSelf();
    }
}
