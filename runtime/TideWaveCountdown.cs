using System;

namespace MillersTide;

internal readonly struct TideWaveCountdown
{
    internal enum Stage { Syncing, Incoming, Crest, Wake }
    internal const double WarningSeconds = 90d;
    private const double PulsePeriod = 3d;
    internal readonly Stage Phase;
    internal readonly double Seconds;

    private TideWaveCountdown(Stage phase, double seconds)
    {
        Phase = phase;
        Seconds = seconds;
    }

    internal static TideWaveCountdown At(TideSchedule.Frame frame, float east, bool ready)
    {
        if (!ready) return default;
        double since = TideSchedule.SecondsSinceCrest(frame, east);
        // The next-crest forecast rolls over as soon as the front passes. Keep the
        // current wave on the display until its tail has cleared this location.
        if (since >= 0d && since < TideSchedule.TailSecondsForPass(frame.Pass))
            return since < TideSchedule.CrestContactSeconds
                ? new(Stage.Crest, 0d)
                : new(Stage.Wake, TideSchedule.TailSecondsForPass(frame.Pass) - since);

        double next = TideSchedule.SecondsToNextCrest(frame, east);
        return next > 0d && TideSchedule.IsFinite(next) ? new(Stage.Incoming, next) : default;
    }

    internal bool Warning => Phase == Stage.Incoming && Seconds < WarningSeconds;

    internal string Caption => Phase switch
    {
        Stage.Crest => "WAVE IMPACT",
        Stage.Wake => "WAKE ENDS IN",
        _ => "WAVE IN"
    };

    internal string TimeText() => Phase == Stage.Syncing ? "--:--" : FormatSeconds((long)Math.Ceiling(Seconds));

    internal static string FormatSeconds(long whole)
    {
        return $"{whole / 60:00}:{whole % 60:00}";
    }

    internal float RedIntensity(double realTime)
    {
        if (Phase is Stage.Crest or Stage.Wake) return 0.8f;
        if (!Warning) return 0f;
        // Keep a muted red even at the low point. Player movement and clock
        // corrections can change the ETA but should never speed up the pulse.
        double fade = Math.Min(1d, WarningSeconds - Seconds);
        double cycle = 0.8d - 0.2d * Math.Cos(realTime * (2d * Math.PI / PulsePeriod));
        return (float)(fade * cycle);
    }
}

// Place both counters above the forecast on narrow screens. During descent
// and in orbit only the personal timer is visible, centered at the top.
internal readonly struct TideCountdownLayout
{
    internal const float Top = 12f, Height = 70f;
    internal readonly float TimerWidth, ImmunityX, WaveX, StatusX, StatusY, StatusWidth;

    internal TideCountdownLayout(float screenWidth, bool forecast, bool immune)
    {
        const float gap = 8f;
        float available = Math.Max(0f, screenWidth - 20f);
        bool pair = forecast && immune;
        TimerWidth = Math.Min(136f, pair ? Math.Max(0f, (available - gap) / 2f) : available);
        float timers = pair ? TimerWidth * 2 + gap : TimerWidth;
        StatusWidth = forecast ? Math.Min(550f, available) : 0f;
        float row = timers + gap + StatusWidth;
        bool stacked = !forecast || row > available;
        float left = (screenWidth - (stacked ? timers : row)) / 2f;
        ImmunityX = left;
        StatusX = stacked ? (screenWidth - StatusWidth) / 2f : left + (immune ? TimerWidth + gap : 0f);
        StatusY = stacked ? Top + Height + gap : Top;
        WaveX = stacked ? left + timers - TimerWidth : StatusX + StatusWidth + gap;
    }
}
