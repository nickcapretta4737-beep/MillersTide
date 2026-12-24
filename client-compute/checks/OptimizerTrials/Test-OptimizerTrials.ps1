# Exercise the real trial controller with deterministic simulated frame times and scene changes.
$ErrorActionPreference = 'Stop'
$client = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$scratch = Join-Path $client 'obj/optimizer-trials-tests'
New-Item -ItemType Directory -Force -Path $scratch | Out-Null
@'
<configuration><packageSources><clear /></packageSources></configuration>
'@ | Set-Content -LiteralPath (Join-Path $scratch 'NuGet.Config') -Encoding utf8
@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <UseSharedCompilation>false</UseSharedCompilation>
    <NuGetAudit>false</NuGetAudit>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="../../OptimizerTrials.cs" />
    <Compile Include="Tests.cs" />
  </ItemGroup>
</Project>
'@ | Set-Content -LiteralPath (Join-Path $scratch 'OptimizerTrialsChecks.csproj') -Encoding utf8
@'
using System;
using System.Globalization;
using ComputeShaders;
using static ComputeShaders.OptimizerTrials;

internal static class Tests
{
    private const int All = Machines | Batches | Parts | Sun | Visibility | Lamps;
    private static readonly OptimizerTrials trials = new();
    private static int checks;
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name + Environment.NewLine + trials.Report);
        ++checks;
    }

    private static void Step(float dt, int eligible, int context = 1, bool stable = true)
        => trials.Tick(dt, eligible, eligible & ~trials.Suppressed, context, stable);

    private static void Run(int bit, float on, float off, int context = 1, bool spikes = false)
    {
        double seconds = 0;
        int frames = 0;
        while (seconds < 13)
        {
            float dt = (trials.Suppressed & bit) == 0 ? on : off;
            if (spikes && (++frames % 37 == 0)) dt = .165f;
            Step(dt, bit, context);
            seconds += dt;
        }
    }

    private static void StartOff(int bit, int context = 1)
    {
        for (int i = 0; i < 500 && (trials.Suppressed & bit) == 0; ++i) Step(.02f, bit, context);
        Check(trials.Testing && trials.TrialMask == bit && (trials.Suppressed & bit) != 0, "entered trial off");
        Check(trials.WantsSample(0), "trial stays live while intentionally off");
    }

    private static void Idle()
    {
        Check(!trials.Testing && trials.Suppressed == 0 && trials.Disabled == 0, "nothing initially blocked");
        Check(trials.WantsSample(All) && !trials.WantsSample(0), "only eligible groups requested");
        for (int i = 0; i < 5000; ++i) trials.Tick(.02f, All, 0, 1, true);
        Check(!trials.Testing && trials.Disabled == 0, "no testing without evidence");
        for (int i = 0; i < 5000; ++i) Step(.02f, All, stable:false);
        Check(!trials.Testing && trials.Suppressed == 0, "moving camera");
        for (int i = 0; i < 1000; ++i) Step(.02f, Visibility);
        Check(!trials.Testing && trials.Disabled == 0, "visibility requires machines");
        for (int i = 0; i < 1000; ++i) Step(.02f, 0);
        Check(!trials.Testing && trials.Disabled == 0, "no load");
    }

    private static void Outcomes()
    {
        trials.Reset();
        for (int i = 0; i < 600; ++i)
            trials.Tick(1f/60, Batches, Batches & ~trials.Suppressed, 1, true, 60);
        Check(trials.Disabled == 0 && trials.WantsSample(Batches), "tie at frame cap permits a future trial");
        trials.Tick(0, 0, 0, 0, false);
        for (int i = 0; i < 800; ++i)
            trials.Tick(trials.Suppressed == 0 ? 1f/60 : 1f/45, Batches, Batches & ~trials.Suppressed, 1, true, 60);
        Check(trials.Report.Contains("faster, kept on"), "reaching the cap on one side still identifies a benefit");
        trials.Reset();
        Run(Batches, 1f/50, 1f/60);
        Check(!trials.Testing && trials.Disabled == Batches && trials.Suppressed == Batches, "10 FPS regression");
        Check(!trials.WantsSample(Batches) && trials.WantsSample(Lamps), "skip measured groups");
        Check(trials.Report.Contains("on 20.00, off 16.67, difference +3.33 ms") &&
            trials.Report.Contains("2 accepted rounds") && trials.Report.Contains("slower, switched off"),
            "positive time loss and measured rounds");
        trials.Tick(0, 0, 0, 0, false);
        for (int i = 0; i < 500; ++i) Step(.02f, 0, 212, false);
        Check(trials.Disabled == Batches && trials.Report.Contains("+3.33 ms"), "F8 and recovery keep outcomes");
        Run(Batches, .01f, .04f, 42);
        Check(trials.Disabled == Batches && trials.Report.Contains("+3.33 ms"), "no cycling of resolved groups");

        trials.Reset();
        Check(trials.Suppressed == 0 && !trials.Report.Contains("+3.33 ms"), "new session clears findings");
        Run(Batches, 1f/60, 1f/50);
        Check(trials.Disabled == 0 && trials.Report.Contains("faster, kept on") &&
            trials.Report.Contains("difference -3.33 ms"), "clear improvement retained");
        trials.Reset();
        Run(Sun, .018f, .018f);
        Check(trials.Disabled == Sun && trials.Report.Contains("no measurable benefit"), "repeated precise tie");
        trials.Reset();
        Run(Parts, .015f, .020f, spikes:true);
        Check(!trials.Testing && trials.Disabled == 0 && trials.Report.Contains("faster, kept on"),
            "trimmed means resist occasional 165 ms hitches");
        trials.Reset();
        Run(Lamps, .10f, .115f);
        Check(trials.Disabled == 0 && trials.Report.Contains("faster, kept on"), "low baseline FPS");
        trials.Reset();
        Run(Machines, .003f, .0025f);
        Check(trials.Disabled == Machines && trials.Suppressed == (Machines | Visibility),
            "bounded high-rate windows and dependency suppression");
    }

    private static void Uncertainty()
    {
        trials.Reset();
        for (int f = 0; f < 1000; ++f)
            Step((f & 1) == 0 ? .016f : .024f, Parts);
        Check(trials.Disabled == 0 && trials.Report.Contains("inconclusive") &&
            trials.Report.Contains("2 accepted rounds"), "noisy tie retained with measured values");
        trials.Reset();
        StartOff(Sun);
        bool returned = false;
        for (int f = 0; f < 1000; ++f)
        {
            if (trials.Suppressed == 0) returned = true;
            Step(returned ? .012f : .016f, Sun);
        }
        Check(trials.Disabled == 0 && trials.Report.Contains("inconclusive") &&
            trials.Report.Contains("on 16.00, off 16.00"), "opposite paired results and scene drift");
        trials.Reset();
        for (int f = 0; f < 2000; ++f)
            trials.Tick(.02f, Lamps, trials.Testing ? 0 : Lamps, 1, true);
        Check(trials.Disabled == 0 && !trials.Testing && trials.Report.Contains("inconclusive") &&
            trials.Report.Contains("0 accepted rounds"), "idle after startup gives bounded retries only");
        trials.Reset();
        for (int f = 0; f < 400; ++f) Step(.24f, Machines);
        Check(trials.Disabled == 0 && !trials.Testing && trials.Report.Contains("inconclusive"),
            "too few frames cannot disable");
    }

    private static void Interruptions()
    {
        foreach (float dt in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, 1f })
        {
            trials.Reset();
            StartOff(Batches);
            Step(dt, Batches);
            Check(trials.Suppressed == 0 && !trials.Testing && trials.Disabled == 0,
                "paused, stalled or invalid frame cancels only temporary suppression");
        }
        trials.Reset();
        StartOff(Machines);
        Step(.02f, Machines, stable:false);
        Check(!trials.Testing && trials.Suppressed == 0, "motion aborts off interval");
        StartOff(Parts);
        Step(.02f, 0);
        Check(!trials.Testing && trials.Suppressed == 0, "load recovery");
        StartOff(Sun);
        Step(.02f, Sun | Parts);
        Check(!trials.Testing && trials.Suppressed == 0, "different active group set");
        StartOff(Lamps);
        Step(.02f, Lamps, 2);
        Check(!trials.Testing && trials.Suppressed == 0, "tier or scene change");
        Run(Lamps, .012f, .022f, 2);
        Check(trials.Report.Contains("on 12.00, off 22.00") && trials.Disabled == 0,
            "new scene uses only new observations");
        trials.Reset();
        for (int f = 0; f < 3000; ++f) Step(f % 100 < 50 ? .025f : .013f, All, f / 50);
        Check(!trials.Testing && trials.Disabled == 0, "varied short scenes produce no false decisions");
    }

    private static void Mixed()
    {
        trials.Reset();
        double elapsed = 0, lastSwitch = 0;
        int previous = 0, seen = 0, switches = 0;
        while (elapsed < 90)
        {
            int mask = All & ~trials.Suppressed;
            float ms = 25;
            if ((mask & Machines) != 0) ms -= 2;
            if ((mask & Batches) != 0) ms -= 1;
            if ((mask & Visibility) != 0) ms += 2;
            if ((mask & Sun) != 0) ms += 3;
            if ((mask & Lamps) != 0) ms -= 1.5f;
            float dt = ms / 1000f;
            Step(dt, All);
            elapsed += dt;
            if (trials.Suppressed != previous)
            {
                if (elapsed - lastSwitch < 1.2) throw new Exception("rapid visible changes");
                lastSwitch = elapsed;
                previous = trials.Suppressed;
                ++switches;
            }
            seen |= trials.TrialMask;
        }
        Check(seen == All && !trials.Testing && trials.Disabled == (Visibility | Sun | Parts),
            "six independent findings under stable load");
        Check(switches == 15 && trials.Status.Contains("Checked 6"), "single off interval per group and final decisions");
        Check(!trials.WantsSample(All), "stop camera checks after all groups finish");
        Check(trials.Report.Contains("GPU visibility • slower") && trials.Report.Contains("Lamp shadows • faster"),
            "group-specific report");
        trials.Reset();
        for (int f = 0; f < 2000; ++f)
        {
            int mask = (Machines | Visibility) & ~trials.Suppressed;
            float dt = mask == 0 ? .016f : (mask & Visibility) != 0 ? .018f : .020f;
            Step(dt, Machines | Visibility);
        }
        Check(trials.Disabled == Machines && trials.Suppressed == (Machines | Visibility) &&
            trials.Report.Contains("inactive with machine animations off"), "dependent helper follows disabled parent");
    }

    public static void Main()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Idle();
        Outcomes();
        Uncertainty();
        Interruptions();
        Mixed();
        trials.Reset();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int f = 0; f < 30000; ++f) Step(.012f, All);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(bytes == 0, "sampler allocated " + bytes + " bytes");
        Console.WriteLine($"{checks} optimizer trial checks passed. {bytes} steady managed bytes.");
    }
}
'@ | Set-Content -LiteralPath (Join-Path $scratch 'Tests.cs') -Encoding utf8
Push-Location -LiteralPath $scratch
try {
    dotnet restore OptimizerTrialsChecks.csproj --configfile NuGet.Config --verbosity quiet
    if ($LASTEXITCODE) { throw 'Offline SDK restore failed.' }
    dotnet run --project OptimizerTrialsChecks.csproj -c Release --no-restore
    if ($LASTEXITCODE) { throw 'Optimizer trial checks failed.' }
} finally { Pop-Location }
