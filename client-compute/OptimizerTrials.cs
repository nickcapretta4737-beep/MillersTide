using System;
using System.Text;

namespace ComputeShaders;

// The caller supplies only groups eligible under the current sustained
// load, before applying Suppressed. Evidence means recent work while on.
internal sealed class OptimizerTrials
{
    internal const int Machines = 1, Batches = 2, Parts = 4, Sun = 8, Visibility = 16, Lamps = 32;
    private const int All = Machines | Batches | Parts | Sun | Visibility | Lamps;
    private static readonly string[] Names = { "Machine animations", "Repeated structures", "Small part shadows",
        "Sun shadows", "GPU visibility", "Lamp shadows" };
    // Measure the optional visibility helper before its parent wherever possible.
    private static readonly int[] Order = { 1, 4, 0, 2, 3, 5 };
    private enum Verdict { Pending, Faster, Slower, Equivalent, Uncertain }
    private struct Result
    {
        internal Verdict Outcome;
        internal int Rounds, Misses;
        internal double On, Off;
        internal bool WithVisibility;
    }

    private readonly Result[] results = new Result[6];
    private readonly float[] samples = new float[256];
    private readonly double[] windows = new double[4];
    private int previousMask, previousContext, group, phase, count, done, finishedMask;
    private double settle, duration, observed, noise;

    internal int TrialMask { get; private set; }
    internal bool Testing => TrialMask != 0;
    internal bool WantsSample(int eligibleMask) => Testing || (eligibleMask & All & ~Suppressed & ~finishedMask) != 0;
    internal int Disabled { get; private set; }
    private bool Off => Testing && (phase == 1 || phase == 2);
    internal int Suppressed
    {
        get
        {
            int mask = Disabled | (Off ? TrialMask : 0);
            return (mask & Machines) == 0 ? mask : mask | Visibility;
        }
    }

    internal string Status
    {
        get
        {
            if (Testing) return $"Testing {Names[group]} • {(Off ? "off" : "on")} {phase + 1}/4";
            if (done == 0) return "Automatic tests idle";
            int disabled = 0;
            foreach (var r in results) if (r.Outcome is Verdict.Slower or Verdict.Equivalent) ++disabled;
            return $"Checked {done} • {disabled} switched off";
        }
    }

    internal string Report
    {
        get
        {
            var text = new StringBuilder(Status);
            text.AppendLine().Append("Trimmed frame times in ms. A positive difference means slower frames with the change enabled.");
            for (int i = 0; i < results.Length; ++i)
            {
                var r = results[i];
                text.AppendLine().Append(Names[i]);
                if (r.WithVisibility) text.Append(" with GPU visibility");
                string outcome = r.Outcome switch
                {
                    Verdict.Faster => "faster, kept on",
                    Verdict.Slower => "slower, switched off",
                    Verdict.Equivalent => "no measurable benefit, switched off",
                    Verdict.Uncertain => "inconclusive, unchanged",
                    _ => TrialMask == (1 << i) ? "testing" : "no completed test"
                };
                text.Append(" • ").Append(outcome);
                if (r.Rounds > 0)
                    text.Append($" • on {r.On:F2}, off {r.Off:F2}, difference {r.On - r.Off:+0.00;-0.00;0.00} ms");
                text.Append($" • {r.Rounds} accepted {(r.Rounds == 1 ? "round" : "rounds")}");
                if ((1 << i) == Visibility && (Disabled & Machines) != 0)
                    text.Append(" • inactive with machine animations off");
            }
            return text.ToString();
        }
    }

    internal void Tick(float dt, int eligibleMask, int evidenceMask, int context, bool stable, int effectiveTarget = 0)
    {
        int eligible = eligibleMask & All;
        if ((eligible & Machines) == 0) eligible &= ~Visibility;
        if (!stable || !(dt > 0 && dt <= .25f) || eligible == 0 ||
            eligible != previousMask || context != previousContext)
        {
            // Never combine windows from different views, tiers or load
            // states. Interruptions do not count against a feature.
            previousMask = eligible;
            previousContext = context;
            Cancel();
            return;
        }
        if (settle > 0)
        {
            settle -= dt;
            return;
        }
        if (!Testing)
        {
            int candidates = eligible & evidenceMask & ~Suppressed;
            foreach (int index in Order)
            {
                if ((candidates & (1 << index)) == 0 || results[index].Outcome != Verdict.Pending) continue;
                group = index;
                TrialMask = 1 << group;
                noise = 0;
                results[group].WithVisibility = TrialMask == Machines && (eligible & ~Disabled & Visibility) != 0;
                Begin(0);
                break;
            }
            return;
        }

        duration += dt;
        if ((evidenceMask & TrialMask) != 0) observed += dt;
        samples[count++ % samples.Length] = dt * 1000f;
        if (duration < 1.25 || (count < 12 && duration < 2.5)) return;
        if (count < 12 || (!Off && observed < duration * .5))
        {
            // An idle or non-restoring optimizer cannot be assessed. Allow
            // one retry but never disable anything on the basis of inactivity.
            if (++results[group].Misses >= 2) Finish(Verdict.Uncertain, phase >= 2 ? 1 : 0);
            else Cancel();
            return;
        }

        int n = Math.Min(count, samples.Length);
        Array.Sort(samples, 0, n);
        int trim = n / 10;
        double sum = 0;
        for (int i = trim; i < n - trim; ++i) sum += samples[i];
        windows[phase] = sum / (n - 2 * trim);
        noise = Math.Max(noise, samples[3 * n / 4] - samples[n / 4]);
        if (phase < 3) Begin(phase + 1);
        // A frame limiter or a recovered scene can hide any real savings.
        // Leave this adjustment eligible for a later, genuinely slow view.
        else if (effectiveTarget > 0 &&
            Math.Max(Math.Max(windows[0], windows[1]), Math.Max(windows[2], windows[3])) <=
                1000d / (.97 * effectiveTarget)) Cancel();
        else Finish(Decide(), 2);
    }

    // ON, OFF, OFF, ON reverses the comparison order and gives a single
    // continuous off interval. Ignore renderer and worker startup frames.
    private void Begin(int next)
    {
        phase = next;
        count = 0;
        duration = observed = 0;
        settle = next == 2 ? 0 : next == 3 && (TrialMask == Visibility || results[group].WithVisibility) ? 1.5 : .65;
    }

    private Verdict Decide()
    {
        double first = windows[0] - windows[1], second = windows[3] - windows[2];
        double baseline = (windows[1] + windows[2]) * .5;
        double drift = Math.Max(Math.Abs(windows[0] - windows[3]), Math.Abs(windows[1] - windows[2]));
        if (noise > baseline * .20 || drift > baseline * .06) return Verdict.Uncertain;
        double margin = Math.Max(.15, Math.Max(baseline * .012, noise * .5));
        if (first < -margin && second < -margin) return Verdict.Faster;
        if (first > margin && second > margin) return Verdict.Slower;
        // A noisy tie is not evidence of equivalence. Only retire an
        // ineffective feature when both paired differences are tiny.
        double tie = Math.Max(.06, baseline * .005);
        return noise <= baseline * .03 && drift <= baseline * .015 &&
            Math.Abs(first) <= tie && Math.Abs(second) <= tie ? Verdict.Equivalent : Verdict.Uncertain;
    }

    private void Finish(Verdict verdict, int rounds)
    {
        ref Result result = ref results[group];
        result.Outcome = verdict;
        result.Rounds = rounds;
        if (rounds > 0)
        {
            result.On = rounds == 2 ? (windows[0] + windows[3]) * .5 : windows[0];
            result.Off = rounds == 2 ? (windows[1] + windows[2]) * .5 : windows[1];
        }
        if (verdict is Verdict.Slower or Verdict.Equivalent) Disabled |= TrialMask;
        finishedMask |= TrialMask;
        ++done;
        Cancel();
    }

    private void Cancel()
    {
        TrialMask = 0;
        phase = count = 0;
        settle = 1.5;
    }

    internal void Reset()
    {
        Cancel();
        previousMask = previousContext = Disabled = done = finishedMask = 0;
        Array.Clear(results, 0, results.Length);
    }
}
