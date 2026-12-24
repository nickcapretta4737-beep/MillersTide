using System.Diagnostics;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Util;
using MillersTide;

internal static partial class FloodFlowChecks
{
    // Run by TIDE_INGRESS_BENCH=1. Reset each pair outside the timed region
    // so the moving case never settles into another idle-room benchmark.
    internal static void MeasurePuddles()
    {
        var basin = new Basin(width: 24, length: 32, depth: 1, roof: true);
        var pairs = new List<(Atmosphere High, Atmosphere Low, GasMixture Full, GasMixture Empty)>();
        for (int x = 0; x < 24; x += 2)
        for (int z = 0; z < 32; z++)
        {
            var a = Cell(basin.At(x, 0, z), FloodLitres);
            var b = Cell(basin.At(x + 1, 0, z), 0d);
            pairs.Add((a, b, a.GasMixture, b.GasMixture));
        }
        var flow = new TideFloodFlow();
        Run("isolated");
        foreach (var pair in pairs)
        {
            Connect(pair.High, pair.Low);
            basin.World.AddDoor(pair.High.WorldGrid.Value.Middle(pair.Low.WorldGrid.Value));
        }
        Run("open doors");
        void Run(string label)
        {
            var elapsed = new double[35];
            for (int sample = -8; sample < elapsed.Length; sample++)
            {
                foreach (var pair in pairs)
                {
                    pair.High.GasMixture = pair.Full;
                    pair.Low.GasMixture = pair.Empty;
                }
                long start = Stopwatch.GetTimestamp();
                flow.Step(AtmosphericsController.World, basin.World, null);
                if (sample >= 0) elapsed[sample] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            Array.Sort(elapsed);
            Console.WriteLine($"BENCH {pairs.Count} {label}, median {elapsed[17]:F3}ms, " +
                $"receiver {pairs.Sum(p => Litres(p.Low)):F3} L");
        }
    }
}
