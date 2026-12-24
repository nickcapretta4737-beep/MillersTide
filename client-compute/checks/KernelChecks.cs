using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEngine;

// Test the shader bytecode and dispatch in the built plug-in, without a Unity scene.
internal sealed class KernelChecks
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private delegate double Dispatch(int pass, int quality, int width, int height, Vector4[] args, byte[] pixels);
    private readonly Dispatch dispatch;
    private int quality, runs, timings;

    private KernelChecks(Dispatch dispatch) => this.dispatch = dispatch;

    internal static void Run(Assembly assembly, int driver)
    {
        Type device = assembly.GetType("ComputeShaders.ComputeDevice", true);
        IDisposable Open()
        {
            var gpu = (IDisposable)Activator.CreateInstance(device, true);
            try
            {
                device.GetMethod("Open", Instance).Invoke(gpu, [driver]);
                return gpu;
            }
            catch
            {
                gpu.Dispose();
                throw;
            }
        }

        using (var gpu = Open())
        {
            var verify = new KernelChecks(device.GetMethod("Run", Instance).CreateDelegate<Dispatch>(gpu));
            for (verify.quality = 1; verify.quality <= 3; verify.quality++)
            {
                verify.Water();
                verify.Sky();
                verify.Particles();
                verify.Orbit();
                verify.WorldColor();
                verify.Visibility();
            }
            Console.WriteLine($"All 12 map passes at 3 levels, 3 world color presets and visibility grids. {verify.runs} dispatches, {verify.timings} valid GPU timestamps.");
        }
        // The compatibility renderer owns a different binding layout.
        using var legacy = Open();
        Benchmark(assembly.GetType("ComputeShaders.Lighting", true), legacy);
    }

    private byte[] Render(int pass, Vector4[] args, int w = 128, int h = 64)
    {
        var pixels = new byte[w * h * 4];
        double time = dispatch(pass, quality, w, h, args, pixels);
        Check(double.IsFinite(time) && (time == -1 || time >= 0), $"Invalid pass {pass} timestamp");
        if (time >= 0) timings++;
        runs++;
        return pixels;
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    private static double Mean(byte[] pixels, int channel, float start = 0, float end = 1)
    {
        int first = (int)(pixels.Length / 4 * start), stop = (int)(pixels.Length / 4 * end);
        long sum = 0;
        for (int n = first; n < stop; n++) sum += pixels[4 * n + channel];
        return sum / (double)(stop - first);
    }

    private void Water()
    {
        var v = new Vector4[11];
        v[0] = new(16, 1, 1, 0);
        v[1] = new(0, .5f, .866f, 1);
        v[2] = new(-.95f, .31f, 0, 0);
        v[4] = new(.5f, .9f, 1.75f, 44);
        v[5] = new(1, 0, 0, 0);
        v[6] = new(0, .866f, -.5f, 0);
        for (int pass = 10; pass <= 13; ++pass)
        {
            int side = 128 << (quality - 1);
            int w = pass == 11 ? 2 * side : side;
            int h = pass == 11 ? 64 + 64 * quality : pass == 13 ? side / 2 : side;
            byte[] Draw() => Render(pass, v, w, h);
            v[0] = new(16, 1, 1, 0);
            var a = Draw();
            v[0].x += .25f;
            Check(!a.SequenceEqual(Draw()), $"Frozen water pass {pass}");
            if (pass < 12) Check(Mean(a, 3) == 255, "Unexpected holes in water");
            if (pass == 10) Check(Mean(a, 2) is > 72 and < 92, "Ocean tint");
            if (pass == 11)
            {
                double hollow = Mean(a, 0, .31f, .47f);
                Check(Mean(a, 0, .09f, .18f) > 2 * hollow && Mean(a, 0, .58f, .65f) > 2 * hollow, "Missing bow or lip");
                v[0].w = 1;
                Check(Mean(Draw(), 0) < .5 * Mean(a, 0), "Daylit crest at night");
            }
            if (pass == 12)
            {
                Check(Mean(a, 3, .5f) > Mean(a, 3, 0, .5f), "Reversed disk reflection");
                v[1].w = 0;
                v[2].w = 1;
                var moon = Draw();
                int left = 0, right = 0;
                for (int i = 0; i < w * h; i++)
                    if (i % w < w / 2) left += moon[4 * i + 3]; else right += moon[4 * i + 3];
                Check(left > 2 * right, "Missing or reversed moonlight");
                v[2].w = 0;
                v[3] = new(0, .5f, .866f, 1);
                Check(Mean(Draw(), 3) > Mean(a, 3), "Dark lightning");
                v[5] = new(0, 1, 0, 0);
                Check(Mean(Draw(), 3) == 0, "Unexpected reflection");
                v[7] = new(4, 1, .2f, .9f);
                Check(Mean(Draw(), 3) > 0, "Dark wake");
                v[5].y = 0;
                Check(Mean(Draw(), 3) == 0, "Unexpected bioluminescence");
            }
            if (pass == 13) Check(Mean(a, 3) is > 10 and < 90, "Shore foam opacity");
        }
    }

    private void Sky()
    {
        Vector4[] v = [
            new(.6f, .8f, 0, 31.5f), new(10, 22, -44, 1), new(0, 0, .15f, 0), new(250, 4500, 0, 1),
            new(1, .75f, .42f, 0), default, new(10, 22, -44, 800), new(0, 0, 1, 4), new(-.8f, .6f, 0, 1), new(1, 0, 0, 0)];
        var clouds = Render(20, v);
        Check(Mean(clouds, 3, 0, .5f) == 0 && Mean(clouds, 3, .5f) > 0, "Cloud hemisphere");
        var air = Render(21, v);
        Check(Mean(air, 3, .5f) > Mean(air, 3, 0, .5f), "Sky scattering");
        foreach (int pass in new[] { 22, 23 })
        {
            if (pass == 23) v[6].w = 28;
            var mask = Render(pass, v, 128, 128);
            Check(mask[3] == 255 && mask[^1] == 255 && Mean(mask, 3) < 255, $"Missing light mask {pass}");
        }
        var rays = Render(24, v);
        Check(Mean(rays, 3) > 0, "Missing light shafts");
        for (int i = 3; i < rays.Length; i += 4) Check(rays[i] <= 97, "Opaque light shafts");
    }

    private void Particles()
    {
        var v = new Vector4[64];
        v[0] = new(0, 25, 0, 1);
        v[1] = new(0, 0, 1, 1);
        v[2] = new(1, 0, 0, 1.78f);
        v[3] = v[4] = new(0, 1, 0, 1);

        byte[] Test(int pass, params int[] expected)
        {
            var pixels = Render(pass, v, 128, 16);
            var words = MemoryMarshal.Cast<byte, uint>(pixels.AsSpan());
            Check(words[0] == BitConverter.SingleToUInt32Bits(1) && words[2] == BitConverter.SingleToUInt32Bits(25),
                "Particle timestamp or origin");
            var styles = new SortedSet<int>();
            for (int i = 4; i < words.Length; i += 4)
            {
                if ((words[i + 3] >> 24) == 0)
                {
                    Check((words[i] | words[i + 1] | words[i + 2] | words[i + 3]) == 0, "Stale culled particle");
                    continue;
                }
                styles.Add((int)(words[i + 1] >> 29));
                Check(((words[i + 1] >> 16) & 8191) != 0, "Zero particle radius");
            }
            Check(styles.SequenceEqual(expected), $"Unexpected particle styles {string.Join(",", styles)}");
            return pixels;
        }

        v[5] = new(0, 1, 0, 42);
        Test(30, 1);
        v[5].w = 0;
        Test(30);
        v[16] = new(0, 25, 80, 20);
        Check(Test(31, 4).SequenceEqual(Test(31, 4)), "Moving asteroid rubble");
        foreach (float z in new[] { -80f, 1500f, 8f })
        {
            v[16].z = z;
            Test(31);
        }
        v[5] = new(1, 0, 0, 0);
        v[16] = new(0, 29, 12, .8f);
        v[17] = new(17, 1, 0, 0);
        Test(30, 0);
        v[17].x = 47;
        Test(30);
        v[5] = default;
        v[7] = new(0, 24, 12, .16f);
        v[8] = new(0, 1, 0, .2f);
        Test(30, 3);
        v[7].w = 2;
        Test(30);
        v[5] = new(0, 0, 1, 18);
        v[6] = new(0, 1, 175, 46);
        v[9] = new(0, 1, 18, 0);
        Test(30, 2);
    }

    private void Orbit()
    {
        Vector4[] v = [new(0, 1, 0, 1), new(0, 1, 0, 16), new(2, 2, 2, 0)];
        var globe = Render(40, v, 127, 65);
        Check(Mean(globe, 3, 0, .2f) > Mean(globe, 3, .8f), "Globe night side");
        v[1].w += 4;
        Check(!globe.SequenceEqual(Render(40, v, 127, 65)), "Static orbital clouds");
        v[0].w = 0;
        Check(Mean(Render(40, v, 127, 65), 3, .8f) > Mean(globe, 3, .8f), "Eclipse");
    }

    private void Visibility()
    {
        var v = new Vector4[15];
        v[0] = new(1,0,0,1);
        v[1] = new(0,1,0,1);
        v[2] = new(0,0,1,0);
        static int Cell(int x,int y,int z) => x + 32*y + 1024*z;
        byte[] clear = Render(60,v,128,64);
        for (int k=3; k<v.Length; k++) v[k] = new(5,5,5,5);
        byte[] wall = Render(60,v,128,64);
        for (int i=0; i<wall.Length; i++)
        {
            int x = Math.Abs((i%32)*4-62), y = Math.Abs(((i/32)%32)*4-62), z=(i/1024)*4-62;
            bool side=Math.Max(x,y)>Math.Max(z,0)+20;
            Check(clear[i]==(side ? 1 : 0), "Visibility cell order / frustum");
            Check(wall[i]==(side ? 1 : (z>=14 && x<z && y<z ? 2 : 0)), "Terrain coverage");
        }
        v[7].w=0; // A single missing sample (x=3, y=2) must keep the central cell visible.
        var gap=Render(60,v,128,64);
        Check(gap[Cell(16,16,27)]==0 && wall[Cell(16,16,27)]==2, "Opening did not invalidate coverage");
        v[0] = new(0,0,-1,1);
        v[2] = new(1,0,0,0);
        v[7].w=5;
        var turned=Render(60,v,128,64);
        Check(turned[Cell(27,16,16)]==2 && turned[Cell(16,16,27)]==1,"Camera rotation");
    }

    private void WorldColor()
    {
        var lut = Render(50, [], 256, 16);
        static int Offset(int r, int g, int b) => 4 * (r + 16 * g + 256 * b);
        int Gray(int level) => lut[Offset(level, level, level)];

        // Check every ramp along each axis, including near-saturated colors.
        // Strictly increasing channels rule out clipping and flat spots.
        for (int b = 0; b < 16; b++)
        for (int g = 0; g < 16; g++)
        for (int r = 0; r < 16; r++)
        {
            int i = Offset(r, g, b);
            Check(lut[i + 3] == 255, "World color alpha");
            if (r > 0) Check(lut[i] > lut[i - 4], "World color red ramp");
            if (g > 0) Check(lut[i + 1] > lut[i + 1 - 64], "World color green ramp");
            if (b > 0) Check(lut[i + 2] > lut[i + 2 - 1024], "World color blue ramp");
            if (r == g && g == b)
                Check(lut[i] == lut[i + 1] && lut[i] == lut[i + 2], "World color gray cast");
        }
        Check(Gray(0) == 0 && Gray(15) == 255, "World color black or white point");
        if (quality == 1)
        {
            Check(Gray(2) is > 34 and <= 44 && Gray(13) is >= 211 and < 221, "Natural shadow and highlight detail");
            Check(Gray(10) - Gray(5) > 85, "Natural midtone contrast");
        }
        else if (quality == 2)
        {
            Check(Gray(2) >= 50 && Gray(4) >= 90 && Gray(13) == 221, "Shadow detail or bright panel visibility");
        }
        else
        {
            int warm = Offset(10, 7, 5);
            Check(lut[warm] - lut[warm + 2] is > 90 and < 110, "Vivid midtone chroma");
            Check(Gray(11) - Gray(4) > 119, "Vivid contrast");
        }
    }

    // Compare the same shading work, with the map's precomputed CPU normals.
    // Include the D3D dispatch, staging copy, map and readback. Neither side
    // includes Unity texture upload, draw, startup or thread scheduling.
    private static void Benchmark(Type lighting, IDisposable gpu)
    {
        var render = gpu.GetType().GetMethod("Render", Instance);
        var sun = new Vector3(1, .83f, 0).normalized;
        var view = Vector3.forward;
        var half = (sun + view).normalized;
        foreach ((int w, int h) in new[] { (96, 48), (512, 256) })
        {
            var normals = new Vector3[w * h];
            var cpu = new Color32[w * h];
            var pixels = new byte[w * h * 4];
            for (int i = 0; i < normals.Length; ++i)
            {
                float theta = Mathf.PI * (1 - (i / w + .5f) / h);
                float phi = 2 * Mathf.PI * (i % w + .5f) / w;
                normals[i] = new(Mathf.Sin(theta) * Mathf.Cos(phi), Mathf.Cos(theta), Mathf.Sin(theta) * Mathf.Sin(phi));
            }
            object request = Activator.CreateInstance(lighting, Instance, null, [w, h, sun, view, 0f], null);
            object[] arguments = [request, pixels];
            double a = Median(() =>
            {
                for (int i = 0; i < normals.Length; i++)
                    cpu[i] = Reference.LightTexel(Vector3.Dot(normals[i], sun), Vector3.Dot(normals[i], view),
                        Vector3.Dot(normals[i], half), 1f);
            });
            double b = Median(() => render.Invoke(gpu, arguments));
            var reference = MemoryMarshal.AsBytes(cpu.AsSpan());
            for (int i = 0; i < pixels.Length; ++i)
                Check(Math.Abs(reference[i] - pixels[i]) <= 1, "Benchmark lighting mismatch");
            Console.WriteLine($"LightTexel {w}x{h} median CPU {a:F3} ms, D3D11 including readback {b:F3} ms.");
        }

        static double Median(Action body)
        {
            body();
            body();
            var samples = new double[7];
            for (int i = 0; i < samples.Length; i++)
            {
                long start = Stopwatch.GetTimestamp();
                body();
                samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            Array.Sort(samples);
            return samples[samples.Length / 2];
        }
    }
}
