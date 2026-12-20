using System.Diagnostics;
using System.Reflection;
using UnityEngine;

if (args[0] == "compile")
{
    ShaderCompiler.Compile(args[1], args[2]);
    return;
}
if (args[0] is not ("hardware" or "warp"))
    throw new ArgumentException("Use compile, hardware or warp.");
var assembly = Assembly.LoadFrom(args[1]);
var type = assembly.GetType("ComputeShaders.OrbitalLighting", true);
var shade = type.GetMethod("TryShade");
var failed = type.GetProperty("Failed");
var failure = type.GetProperty("Failure");
var worker = type.GetField("worker", BindingFlags.Instance | BindingFlags.NonPublic);
var ctor = type.GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(int)], null);
using var client = (IDisposable)(args[0] == "hardware" ? Activator.CreateInstance(type) : ctor.Invoke([5]));
var render = shade.CreateDelegate<Shade>(client);
int checkedPixels = 0, maxDifference = 0;
var up = Vector3.up;
var sample = new Color32[1];
Require(!render(null, 1, 1, up, up, 0), "No buffer");
Require(!render(sample, 2049, 1, up, up, 0), "Oversize");
Require(!render(sample, 0, 1, up, up, 0), "Empty");
Require(!render(sample, 1, 2, up, up, 0), "Wrong size");
Require(!render(sample, 1, 1, Vector3.positiveInfinity, up, 0), "Invalid light");
Require(!render(sample, 1, 1, up, up, float.NaN), "Invalid eclipse");
Require(worker.GetValue(client) == null, "Invalid requests must leave device asleep");
Run(512, 256, up, up, 0);
Run(512, 256, Vector3.right, -Vector3.right, 1);
Run(512, 256, new Vector3(1, -1, 2).normalized, new Vector3(0, 2, 1).normalized, 0.53f);
Run(96, 48, Vector3.zero, up, 0);
Run(1, 1, Vector3.forward, up, 0);
Run(97, 53, Vector3.back, Vector3.down, 1);
Run(53, 97, Vector3.left, Vector3.right, 0.1f);

// A continuous stream of different inputs must eventually yield the newest one.
var superseded = new Color32[512 * 256];
for (int i = 0; i < 128; i++)
    Require(!render(superseded, 512, 256, up, Vector3.forward, i / 128f), "Stale response");
Run(512, 256, Vector3.forward, up, 0.9f);
Require(superseded.All(p => p.a == 0), "Abandoned caller buffer was modified");
Require(!render(sample, 1, 1, up, up, 0), "Dispose while request is pending");
Stop(client);
Require(!render(sample, 1, 1, up, up, 0), "Disposed worker responded");

// A null adapter with the UNKNOWN driver type must fail device initialization.
using var unsupported = (IDisposable)ctor.Invoke([0]);
var fallback = shade.CreateDelegate<Shade>(unsupported);
Require(!fallback(sample, 1, 1, up, up, 0), "Failure should preserve fallback");
Require(SpinWait.SpinUntil(() => (bool)failed.GetValue(unsupported), 5000), "No failure notification");
Require(!fallback(sample, 1, 1, up, up, 0) && sample[0].a == 0, "Failure touched output");
Stop(unsupported);
KernelChecks.Run(assembly, args[0] == "hardware" ? 1 : 5);
Console.WriteLine($"{args[0]} passed. {checkedPixels:N0} pixels checked, max channel error {maxDifference}/255.");

void Stop(IDisposable instance)
{
    instance.Dispose();
    instance.Dispose();
    Require(((Thread)worker.GetValue(instance)).Join(5000), "Worker did not terminate");
}

void Run(int w, int h, Vector3 sun, Vector3 view, float eclipse)
{
    var output = new Color32[w * h];
    Require(!render(output, w, h, sun, view, eclipse), "Fresh request returned a stale result");
    var timer = Stopwatch.StartNew();
    while (!render(output, w, h, sun, view, eclipse))
    {
        Require(!(bool)failed.GetValue(client), $"Worker failed. {failure.GetValue(client)}");
        Require(timer.ElapsedMilliseconds < 10000, "Timed out waiting for readback");
        Thread.Sleep(1);
    }
    float intensity = sun.sqrMagnitude > 0.5f ? 1f - 0.87f * eclipse : 0f;
    Vector3 reflected = (sun + view).normalized;
    for (int y = 0; y < h; y++)
    {
        float theta = Mathf.PI * (1f - (y + 0.5f) / h);
        for (int x = 0; x < w; x++)
        {
            float phi = 2f * Mathf.PI * (x + 0.5f) / w;
            Vector3 normal = new(Mathf.Sin(theta) * Mathf.Cos(phi), Mathf.Cos(theta), Mathf.Sin(theta) * Mathf.Sin(phi));
            Color32 cpu = Reference.LightTexel(Vector3.Dot(normal, sun), Vector3.Dot(normal, view),
                Vector3.Dot(normal, reflected), intensity);
            Color32 actual = output[y * w + x];
            int difference = Math.Max(Math.Max(Math.Abs(cpu.r - actual.r), Math.Abs(cpu.g - actual.g)),
                Math.Max(Math.Abs(cpu.b - actual.b), Math.Abs(cpu.a - actual.a)));
            if (difference > 1)
                throw new Exception($"Mismatch at ({x},{y}) in {w}x{h}. Expected {cpu}, got {actual}.");
            maxDifference = Math.Max(maxDifference, difference);
            checkedPixels++;
        }
    }
}

static void Require(bool valid, string message)
{
    if (!valid)
        throw new Exception(message);
}

internal delegate bool Shade(Color32[] pixels, int width, int height, Vector3 sun, Vector3 view, float eclipse);
