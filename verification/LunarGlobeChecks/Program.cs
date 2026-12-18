using System.IO;
using System.Windows.Media.Imaging;
using MillersTide;
using UnityEngine;
using static MillersTide.TideLunarGlobe;
using PixelFormats = System.Windows.Media.PixelFormats;

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}

CelestialChecks.Run();
var (points, uv, triangles) = BuildSphere();
Check(points.All(v => Math.Abs(v.sqrMagnitude - 1f) < 1e-6f), "Incorrect lunar radius");
Check(uv.Length == points.Length && uv.All(t => t.x is >= 0 and <= 1 && t.y is >= 0 and <= 1), "Invalid UV");
var ids = points.Distinct().Select((p, i) => (p, i)).ToDictionary(x => x.p, x => x.i);
var edges = new Dictionary<(int, int), int>();
void Edge(int a, int b)
{
    Check(MathF.Abs(uv[a].x - uv[b].x) < 0.01f, "Triangle spans the longitude seam");
    int i = ids[points[a]], j = ids[points[b]];
    var key = (Math.Min(i, j), Math.Max(i, j));
    edges[key] = edges.GetValueOrDefault(key) + 1;
}

for (int i = 0; i < triangles.Length; i += 3)
{
    int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
    var normal = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
    Check(Vector3.Dot(points[a], normal) > 0, "Degenerate or inverted lunar face");
    Edge(a, b);
    Edge(b, c);
    Edge(c, a);
}
Check(edges.Values.All(n => n == 2) && ids.Count - edges.Count + triangles.Length / 3 == 2,
    "Open edge or non-spherical topology");
Console.WriteLine($"PASS {triangles.Length / 3} outward faces on a closed unit sphere");

var visible = new int[triangles.Length];
foreach (var direction in new[] { Vector3.forward, Vector3.back, Vector3.up, Vector3.down,
    Vector3.left, Vector3.right, new Vector3(0.61f, 0.23f, -0.76f).normalized })
foreach (var distance in new[] { 1.05f, 2f, 19f })
{
    var eye = direction * distance;
    int size = SelectFrontFaces(eye, points, triangles, visible);
    Check(size > 0 && size < triangles.Length / 2, "Unexpected visible hemisphere size");
    for (int i = 0; i < size; i += 3)
    {
        var a = points[visible[i]];
        var b = points[visible[i + 1]];
        var c = points[visible[i + 2]];
        Check(Vector3.Dot(Vector3.Cross(b - a, c - a), eye - a) > 0, "Back face leaked during approach");
    }
}
Check(SelectFrontFaces(Vector3.zero, points, triangles, visible) == 0, "Visible shell from inside");
var noon = Shade(1f, 1f);
var dark = Shade(-1f, 1f);
Check(noon.r > 0.9f && noon.r - noon.b < 0.05f && dark.b > dark.g && dark.g > dark.r && dark.r > 0.1f,
    "Wrong daylight or planetshine");
Check(Shade(0.3f, 0f).r > Shade(0.3f, 0.4f).r && Shade(-1f, 0f).b > dark.b, "Missing lunar rim");
Check(Shade(-0.05f, 1f) == dark && Shade(0f, 1f).r > dark.r && Shade(0.06f, 1f).r > 0.4f,
    "Incorrect solar terminator");
Console.WriteLine("PASS near, orbital and distant visibility, terminator, planetshine and rim");

static (Color32[] pixels, int width, int height) Load(string name)
{
    var input = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, name)));
    var image = new FormatConvertedBitmap(input, PixelFormats.Bgra32, null, 0);
    int width = image.PixelWidth, height = image.PixelHeight;
    var bytes = new byte[width * height * 4];
    image.CopyPixels(bytes, width * 4, 0);
    var source = new Color32[width * height];
    for (int i = 0; i < source.Length; ++i)
    {
        int s = ((height - 1 - i / width) * width + i % width) * 4;
        source[i] = new Color32(bytes[s + 2], bytes[s + 1], bytes[s], bytes[s + 3]);
    }
    return (source, width, height);
}
var (source, width, height) = Load("TideMoon.png");
var map = LunarAlbedo.BakeSurface(source, width, height);
int w = (int)Math.Sqrt(2 * map.Length), h = w / 2;
if (args is ["--bake", var target])
{
    var bytes = new byte[map.Length * 4];
    for (int row = 0; row < h; row++)
    for (int col = 0; col < w; col++)
    {
        int i = (row * w + col) * 4;
        bytes[i] = bytes[i+1] = bytes[i+2] = map[(h-1-row) * w + col].r;
        bytes[i+3] = 255;
    }
    Save(target, w, h, bytes);
    return;
}
var (packaged, packedWidth, packedHeight) = Load("LunarGlobe.png");
Check(packedWidth == w && packedHeight == h && map.SequenceEqual(packaged),
    "Packaged lunar globe is stale. Regenerate with --bake.");
Check(map.All(c => c.a == 255 && c.r == c.g && c.g == c.b && c.r > 10), "Halo or tint in lunar map");
Check(map.Max(c => c.r) > 230 && map.Min(c => c.r) < 85, "Lost lunar relief");
foreach (int row in new[] { 0, h - 1 })
{
    var pole = map.Skip(row * w).Take(w).Select(c => c.r);
    Check(pole.Max() - pole.Min() < 25, "Visible pole seam");
}
double seam = 0;
for (int y = 0; y < h; y++) seam += Math.Abs(map[y * w].r - map[(y + 1) * w - 1].r);
Check(seam / h < 10, "Mismatched longitude seam");
Console.WriteLine($"PASS {w} by {h} crater map using packaged TideMoon.png, mean seam delta {seam / h:F2}");

static void Save(string path, int width, int height, byte[] pixels)
{
    var preview = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
    var encoder = new PngBitmapEncoder();
    encoder.Frames.Add(BitmapFrame.Create(preview));
    using var stream = File.Create(path);
    encoder.Save(stream);
}

static Color Sample(Color32[] texture, int width, int height, float u, float v)
{
    float x = (u + 1f) * width - 0.5f, y = Math.Clamp(v * height - 0.5f, 0f, height - 1f);
    int a = (int)x % width, b = (a + 1) % width;
    int low = (int)y * width, high = Math.Min((int)y + 1, height - 1) * width;
    return Color.Lerp(Color.Lerp(texture[low + a], texture[low + b], x - (int)x),
        Color.Lerp(texture[high + a], texture[high + b], x - (int)x), y - (int)y);
}

// Optional orthographic study of the albedo and phase function.
if (args is ["--phases", var phases])
{
    const int tile = 512, stride = tile * 3 * 4;
    var pixels = new byte[tile * 2 * stride];
    Vector3[] eyes = [Vector3.back, Vector3.right, Vector3.forward, Vector3.down, Vector3.left, Vector3.up];
    for (int k = 0; k < eyes.Length; k++)
    {
        var view = eyes[k];
        var right = Vector3.Cross(view, view.y == 0f ? Vector3.up : Vector3.forward);
        var up = Vector3.Cross(right, view);
        float phase = k * Mathf.PI / (eyes.Length - 1);
        var sun = view * MathF.Cos(phase) + (right * 0.8f + up * 0.6f) * MathF.Sin(phase);
        for (int row = 0; row < tile; ++row)
        for (int col = 0; col < tile; ++col)
        {
            float x = (col - 255.5f) / 240f, y = (255.5f - row) / 240f;
            float d = 1f - x * x - y * y;
            int dest = (k / 3 * tile + row) * stride + (k % 3 * tile + col) * 4;
            Color32 color = new(5, 10, 24, 255);
            if (d > 0f)
            {
                float z = MathF.Sqrt(d);
                Vector3 normal = right * x + up * y + view * z;
                float u = MathF.Atan2(normal.x, normal.z) / MathF.Tau;
                float v = MathF.Asin(normal.y) / MathF.PI + 0.5f;
                color = Shade(Vector3.Dot(normal, sun), z) * Sample(map, w, h, u, v).r;
            }
            pixels[dest] = color.b;
            pixels[dest + 1] = color.g;
            pixels[dest + 2] = color.r;
            pixels[dest + 3] = 255;
        }
    }
    Save(phases, tile * 3, tile * 2, pixels);
}

// Perspective CPU preview of the visible lunar triangles at Endurance.
// This models the mesh and the two textures, without native scene effects.
if (args is ["--preview", var path])
{
    Vector3 anchor = new(1f, 2001f, 1f);
    var moon = TideLunarProjection.From(anchor);
    Check(moon.Opacity == 1f && moon.Radius > 0f, "Endurance has no orbital globe");
    Vector3 eye = (anchor - moon.Center) / moon.Radius;
    Vector3 forward = -eye.normalized, right = Vector3.Cross(Vector3.up, forward).normalized;
    Vector3 up = Vector3.Cross(forward, right);
    Vector3 sun = new Vector3(0.95f, 0.23f, -0.14f).normalized;
    var (stars, sw, sh) = Load("MidnightSky.png");
    const int cols = 3200, rows = 1800;
    float focal = 0.5f * rows / MathF.Tan(17f * Mathf.Deg2Rad);
    var buffer = new Color32[cols * rows];
    Parallel.For(0, rows, row =>
    {
        for (int col = 0; col < cols; col++)
        {
            var ray = (forward * focal + right * (col + 0.5f - cols / 2) + up * (rows / 2 - row - 0.5f)).normalized;
            float longitude = MathF.Atan2(ray.x, ray.z) - 20f * sun.x * Mathf.Deg2Rad;
            buffer[row * cols + col] = Sample(stars, sw, sh, 0.5f + longitude / MathF.Tau, 0.5f + MathF.Asin(ray.y) / MathF.PI);
        }
    });
    var screen = new Vector3[points.Length];
    var tint = new Color[points.Length];
    for (int i = 0; i < points.Length; i++)
    {
        Vector3 p = points[i], local = p - eye;
        float invZ = 1f / Vector3.Dot(local, forward);
        screen[i] = new Vector3(cols / 2f + focal * Vector3.Dot(local, right) * invZ,
            rows / 2f - focal * Vector3.Dot(local, up) * invZ, invZ);
        tint[i] = (Color32)Shade(Vector3.Dot(p, sun), Vector3.Dot(p, -local.normalized));
    }
    int count = SelectFrontFaces(eye, points, triangles, visible);
    static float EdgeAt(Vector3 a, Vector3 b, float x, float y) => (b.x - a.x) * (y - a.y) - (b.y - a.y) * (x - a.x);
    for (int i = 0; i < count; i += 3)
    {
        int ia = visible[i], ib = visible[i + 1], ic = visible[i + 2];
        var a = screen[ia];
        var b = screen[ib];
        var c = screen[ic];
        int l = (int)Math.Min(a.x, Math.Min(b.x, c.x)), r = (int)Math.Max(a.x, Math.Max(b.x, c.x));
        int t = (int)Math.Min(a.y, Math.Min(b.y, c.y)), d = (int)Math.Max(a.y, Math.Max(b.y, c.y));
        for (int y = t; y <= d; ++y)
        for (int x = l; x <= r; ++x)
        {
            float p = EdgeAt(b, c, x + 0.5f, y + 0.5f) * a.z;
            float q = EdgeAt(c, a, x + 0.5f, y + 0.5f) * b.z;
            float s = EdgeAt(a, b, x + 0.5f, y + 0.5f) * c.z;
            if (p < 0f || q < 0f || s < 0f) continue;
            var coord = (uv[ia] * p + uv[ib] * q + uv[ic] * s) / (p + q + s);
            float albedo = Sample(map, w, h, coord.x, coord.y).r;
            buffer[y * cols + x] = (tint[ia] * p + tint[ib] * q + tint[ic] * s) * (albedo / (p + q + s));
        }
    }
    var pixels = new byte[rows * cols];
    for (int row = 0; row < rows; row += 2)
    for (int col = 0; col < cols; col += 2)
    {
        int i = row * cols + col, dest = row * cols + col * 2;
        Color color = ((Color)buffer[i] + buffer[i + 1] + buffer[i + cols] + buffer[i + cols + 1]) * 0.25f;
        Color32 value = color;
        pixels[dest] = value.b;
        pixels[dest + 1] = value.g;
        pixels[dest + 2] = value.r;
        pixels[dest + 3] = 255;
    }
    Save(path, cols / 2, rows / 2, pixels);
    Console.WriteLine($"Endurance preview at radius {moon.Radius} m and distance {(anchor - moon.Center).magnitude:F1} m");
}

namespace MillersTide
{
    // Rendering requires a native Unity context. Only run the pure geometry,
    // color and texture calculations against the installed engine types.
    internal static class TideSkyClouds
    {
        internal static Texture2D LoadTexture(string root, string path, string name, bool readable) =>
            throw new NotSupportedException();
    }
}
