using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace MillersTide;

// Two camera-specific draws in hull space. Leave the distant stars fixed.
internal sealed class TideFlightDust : IDisposable
{
    internal const int Count = 144;
    private const int TrailStep = 4;
    private const int Quads = Count + Count / TrailStep;
    private const float BeltFade = 1f / 45f;
    private const float MaxSpeed = 24f;
    private static readonly Vector3 Axis = new(.042f, 1f, -.025f);

    // Progress is per leg and replicated at half precision. Interpolate
    // only distance already reported by the ship, including between packets.
    internal struct Motion
    {
        private bool sampled, passedNode;
        private float previous, pending, fade;
        internal bool Vertical { get; private set; }
        internal float Distance { get; private set; }
        internal float Speed { get; private set; }
        internal float Intensity => fade * Math.Min(Math.Abs(Speed) * .65f, 1f);

        // Fade rocks at the actual start and stop only. Both sides of a
        // waypoint share the same belt, even on a frame at exactly 0 or 1.
        internal float BeltProgress(bool finalLeg) =>
            Math.Clamp(previous, passedNode ? BeltFade : 0f, finalLeg ? 1f : 1f - BeltFade);

        internal bool Advance(float progress, float dt)
        {
            if (!(progress >= 0f && progress <= 1f && dt > 0f))
            {
                this = default;
                return false;
            }
            float delta = progress - previous;
            const float maxStep = .2f;
            // Replication can skip the end of one leg and the start of the
            // next. Keep the same field and the unfinished motion in flight.
            if (delta <= maxStep - 1f)
            {
                delta += 1f;
                passedNode = true;
            }
            if (!sampled || Vertical || delta < 0f || delta > maxStep)
            {
                this = new Motion { sampled = true, previous = progress };
                return false;
            }
            previous = progress;
            return Step(delta * 2400f, dt);
        }

        // The pad legs report altitude even when the physical hull has
        // reached its height limit. Keep the sign, including on an abort.
        internal bool AdvanceVertical(float altitude, float dt)
        {
            if (!float.IsFinite(altitude) || altitude < 0f)
            {
                this = default;
                return false;
            }
            if (!(dt > 0f) || !float.IsFinite(dt)) return false;
            float delta = altitude - previous;
            if (!Vertical || Math.Abs(delta) > 1024f)
            {
                this = new Motion { sampled = true, Vertical = true, previous = altitude };
                return false;
            }
            previous = altitude;
            // Drop unfinished travel on reversal so the field turns with
            // the ship. A 200 m/s burn passes the cabin at a visible 20 m/s.
            if (delta * pending < 0f) pending = 0f;
            return Step(delta * .1f, dt);
        }

        private bool Step(float distance, float dt)
        {
            dt = Math.Min(dt, .05f);
            // A very short route or a delayed update must not turn the
            // foreground into a tunnel of streaks.
            pending = Math.Clamp(pending + distance, -8f, 8f);
            float step = Math.Clamp(pending * (1f - MathF.Exp(-6f * dt)), -MaxSpeed * dt, MaxSpeed * dt);
            pending -= step;
            if (Math.Abs(pending) < .001f) pending = 0f;
            Distance += step;
            Speed = step / dt;
            fade = Math.Abs(Speed) < .01f ? 0f : Math.Min(1f, fade + 5f * dt);
            return Intensity > .01f;
        }
    }

    internal readonly struct Mote
    {
        private readonly Vector3 center;
        private readonly float span, phase;
        internal readonly float Size;
        internal readonly Color32 Tint;

        internal Mote(System.Random random, int i)
        {
            float angle = i * 2.3999632f + (float)random.NextDouble() * .55f;
            float radius = 10f + 34f * (float)random.NextDouble();
            center = new Vector3(radius * MathF.Cos(angle), 0f, radius * MathF.Sin(angle));
            span = 70f + 24f * (float)random.NextDouble();
            phase = (float)random.NextDouble();
            Size = (float)random.NextDouble();
            byte alpha = (byte)(112f + 98f * Size);
            Tint = i % 7 == 0 ? new Color32(255, 234, 207, alpha) : new Color32(196, 222, 255, alpha);
        }

        internal Vector3 Position(float distance, out float visibility)
        {
            float y = phase - distance / span;
            y -= MathF.Floor(y) + .5f;
            float edge = Math.Min(1f, (.5f - MathF.Abs(y)) * 9f);
            visibility = edge * edge * (3f - 2f * edge);
            return center + Axis * (y * span);
        }
    }

    // A deformed icosahedron with a different aspect ratio and mineral
    // tint per fragment. Keep the faces flat even on the nearest pieces.
    internal readonly struct Facet
    {
        internal readonly Vector3 A, B, C, Normal;
        internal readonly Color Albedo;

        internal Facet(Vector3 a, Vector3 b, Vector3 c, Color albedo)
        {
            A = a;
            B = b;
            C = c;
            Vector3 n = Vector3.Cross(b - a, c - a).normalized;
            Normal = Vector3.Dot(n, a) < 0f ? -n : n;
            Albedo = albedo;
        }
    }

    internal readonly struct Fragment
    {
        internal const int Count = 36;
        internal readonly Facet[] Faces;
        private readonly Vector3 center, axis;
        private readonly float phase, span, tumble;
        private readonly bool isolated;

        internal Fragment(System.Random random, int i)
        {
            float Sample() => (float)random.NextDouble();
            float angle = i * 2.3999632f + .55f * Sample();
            float distance = 48f + 95f * Sample();
            center = new Vector3(distance * MathF.Cos(angle), 0f, distance * MathF.Sin(angle));
            phase = Sample();
            span = 214f + 72f * Sample();
            axis = new Vector3(Sample() - .5f, Sample() - .5f, Sample() - .5f).normalized;
            tumble = .004f + .009f * Sample();
            isolated = i % 5 == 0;

            float size = Sample();
            float radius = .23f + 1.27f * size * size;
            float width = .65f + .35f * Sample(), depth = .63f + .37f * Sample();
            var points = new Vector3[12];
            points[0] = Vector3.up * radius;
            points[1] = Vector3.down * radius * (.8f + .2f * Sample());
            for (int j = 0; j < 10; j++)
            {
                float a = (j + Sample() * .12f) * (MathF.PI / 5f);
                points[j + 2] = new Vector3(.8944f * width * MathF.Cos(a), j % 2 == 0 ? .4472f : -.4472f,
                    .8944f * depth * MathF.Sin(a)) * (radius * (.84f + .16f * Sample()));
            }
            Color mineral = Color.Lerp(new Color(.63f, .66f, .71f), new Color(.75f, .60f, .48f), Sample());
            Color Albedo() => mineral * (.8f + .24f * Sample());
            Faces = new Facet[20];
            for (int j = 0; j < 10; j++)
            {
                var a = points[j + 2];
                var c = points[(j + 2) % 10 + 2];
                Faces[j] = new Facet(a, points[(j + 1) % 10 + 2], c, Albedo());
                Faces[j + 10] = new Facet(points[j % 2], a, c, Albedo());
            }
        }

        internal Vector3 Position(float distance, float progress, out float opacity)
        {
            float end = Math.Min(progress, 1f - progress);
            float belt = isolated ? 1f : Math.Clamp((.28f - end) * 8f, 0f, 1f);
            float y = phase - distance / span;
            y -= MathF.Floor(y) + .5f;
            float edge = Math.Clamp((.5f - MathF.Abs(y)) * 8f, 0f, 1f);
            opacity = edge * edge * (3f - 2f * edge) * belt * Math.Clamp(end / BeltFade, 0f, 1f);
            return center + Vector3.up * (y * span);
        }

        internal Quaternion Rotation(float distance)
        {
            float half = MathF.PI * phase + .5f * tumble * distance;
            Vector3 v = axis * MathF.Sin(half);
            return new Quaternion(v.x, v.y, v.z, MathF.Cos(half));
        }
    }

    private Motion motion;
    private Mote[] motes;
    private Vector3[] vertices;
    private Color32[] colors;
    private Mesh mesh;
    private Texture2D glow;
    private Material material;
    private Fragment[] fragments;
    private Vector3[] rockVertices;
    private Color32[] rockColors;
    private int[] rockIndices;
    private Mesh rocks;
    private Material stone;
    private int rockCount;
    private bool disabled;

    internal void Tick(Camera camera, Vector3 origin, float progress, bool travelling)
    {
        if (!travelling || disabled || !camera || camera.orthographic || !float.IsFinite(origin.sqrMagnitude))
        {
            Hide();
            return;
        }
        bool moving = motion.Advance(progress, Time.unscaledDeltaTime);
        if (motion.Distance <= 0f) return;
        Draw(camera, origin, moving, 1f);
    }

    internal void TickVertical(Camera camera, Vector3 origin, float altitude, float strength)
    {
        if (!(strength > 0f) || disabled || !camera || camera.orthographic || !float.IsFinite(origin.sqrMagnitude))
        {
            Hide();
            return;
        }
        if (motion.AdvanceVertical(altitude, Time.unscaledDeltaTime))
            Draw(camera, origin, true, Math.Min(strength, 1f));
    }

    private void Draw(Camera camera, Vector3 origin, bool moving, float strength)
    {
        int layer = TideVisuals.WorldLayer(camera.cullingMask);
        if (layer < 0 || (!mesh && !Initialize())) return;

        var view = camera.transform;
        Vector3 eye = view.position - origin;
        // Keep the rocks in place if the engines cut out partway through
        // a leg. Dust trails disappear as the last update settles.
        if (!motion.Vertical)
            DrawFragments(camera, layer, origin, eye, view.forward, motion.BeltProgress(TideDestinationView.FinalLeg));
        if (!moving) return;
        Vector3 right = view.right, up = view.up;
        float brightness = motion.Intensity * strength;
        float blur = Math.Abs(motion.Speed) / MaxSpeed;
        Vector3 tail = motion.Speed < 0f ? -Axis : Axis;
        for (int i = 0; i < Count; i++)
        {
            var mote = motes[i];
            Vector3 point = mote.Position(motion.Distance, out float edge);
            Vector3 ray = point - eye;
            float range = ray.magnitude;
            // Keep the nearest grains small and fade before they reach
            // the orbit camera. The cabin itself remains clear of dust.
            float radius = Math.Min(.12f, .013f + (.0012f + .0014f * mote.Size) * range);
            Color32 tint = mote.Tint;
            tint.a = (byte)(tint.a * brightness * edge * Math.Clamp((range - 3f) / 5f, 0f, 1f));
            Quad(i, point - up * radius, point + up * radius, right * radius, tint);
            if (i % TrailStep != 0) continue;
            // The upper half of the same soft spot tapers away from the
            // head. Real depth shortens the trail when viewed end-on.
            Vector3 side = Vector3.Cross(ray, tail).normalized;
            float length = Math.Min(.65f, .016f * range) * blur * (.6f + .4f * mote.Size);
            tint.a = (byte)(tint.a * .48f * blur);
            Quad(Count + i / TrailStep, point, point + tail * length, side * (radius * .68f), tint);
        }
        mesh.SetVertices(vertices, 0, vertices.Length, MeshUpdateFlags.DontRecalculateBounds);
        mesh.SetColors(colors, 0, colors.Length, MeshUpdateFlags.DontRecalculateBounds);
        Graphics.DrawMesh(mesh, Matrix4x4.Translate(origin), material, layer, camera, 0, null,
            ShadowCastingMode.Off, receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
    }

    private void DrawFragments(Camera camera, int layer, Vector3 origin, Vector3 eye, Vector3 forward, float progress)
    {
        Vector3 sun = OrbitalSimulation.IsValid ? OrbitalSimulation.WorldSunVector : Vector3.zero;
        sun = sun.sqrMagnitude > .0001f && float.IsFinite(sun.sqrMagnitude) ? sun.normalized : Vector3.up;
        bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
        int count = 0;
        foreach (var fragment in fragments)
        {
            Vector3 center = fragment.Position(motion.Distance, progress, out float opacity);
            if (opacity <= .003f || Vector3.Dot(forward, center - eye) < -1.5f) continue;
            Quaternion rotation = fragment.Rotation(motion.Distance);
            var inverse = new Quaternion(-rotation.x, -rotation.y, -rotation.z, rotation.w);
            Vector3 observer = inverse * (eye - center), light = inverse * sun;
            foreach (var face in fragment.Faces)
            {
                // The sprite shader is double-sided. Submit only the near
                // surface of each convex stone so the far side can't bleed through.
                if (Vector3.Dot(face.Normal, observer - face.A) <= 0f) continue;
                float amount = MathF.Sqrt(Math.Max(0f, Vector3.Dot(face.Normal, light)));
                var color = new Color(.108f, .128f, .17f) + face.Albedo * amount;
                color.a = opacity;
                rockColors[count] = rockColors[count + 1] = rockColors[count + 2] = linear ? color.linear : color;
                rockVertices[count++] = center + rotation * face.A;
                rockVertices[count++] = center + rotation * face.B;
                rockVertices[count++] = center + rotation * face.C;
            }
        }
        if (count == 0) return;
        if (count < rockCount) rocks.SetTriangles(Array.Empty<int>(), 0, calculateBounds: false);
        rocks.SetVertices(rockVertices, 0, count, MeshUpdateFlags.DontRecalculateBounds);
        rocks.SetColors(rockColors, 0, count, MeshUpdateFlags.DontRecalculateBounds);
        if (count != rockCount) rocks.SetTriangles(rockIndices, 0, count, 0, calculateBounds: false);
        rockCount = count;
        Graphics.DrawMesh(rocks, Matrix4x4.Translate(origin), stone, layer, camera, 0, null,
            ShadowCastingMode.Off, receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
    }

    private void Quad(int i, Vector3 start, Vector3 end, Vector3 side, Color32 tint)
    {
        int a = i * 4;
        vertices[a] = start - side;
        vertices[a + 1] = start + side;
        vertices[a + 2] = end + side;
        vertices[a + 3] = end - side;
        colors[a] = colors[a + 1] = colors[a + 2] = colors[a + 3] = tint;
    }

    private bool Initialize()
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported) { disabled = true; return false; }
        try
        {
            var random = new System.Random(13857);
            motes = new Mote[Count];
            for (int i = 0; i < Count; i++) motes[i] = new Mote(random, i);
            vertices = new Vector3[Quads * 4];
            colors = new Color32[vertices.Length];
            var uv = new Vector2[vertices.Length];
            var indices = new int[Quads * 6];
            for (int i = 0; i < Quads; i++)
            {
                int a = i * 4, j = i * 6;
                float v = i < Count ? 0f : .5f;
                uv[a] = new Vector2(0f, v);
                uv[a + 1] = new Vector2(1f, v);
                uv[a + 2] = Vector2.one;
                uv[a + 3] = Vector2.up;
                indices[j] = indices[j + 3] = a;
                indices[j + 1] = a + 1;
                indices[j + 2] = indices[j + 4] = a + 2;
                indices[j + 5] = a + 3;
            }
            const int size = 32;
            glow = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "Transit glow", hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x + .5f) * (2f / size) - 1f, v = (y + .5f) * (2f / size) - 1f;
                float r2 = u * u + v * v;
                byte alpha = (byte)(208f * MathF.Exp(-9f * r2) + 47f * MathF.Exp(-3.5f * r2));
                pixels[y * size + x] = new Color32(255, 255, 255, alpha);
            }
            glow.SetPixels32(pixels);
            glow.Apply(false, true);
            material = new Material(shader)
            {
                name = "Transit dust", hideFlags = HideFlags.HideAndDontSave,
                mainTexture = glow, renderQueue = (int)RenderQueue.Transparent - 12
            };
            mesh = new Mesh { name = "Transit dust", hideFlags = HideFlags.HideAndDontSave };
            mesh.MarkDynamic();
            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.SetTriangles(indices, 0, calculateBounds: false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100f);
            fragments = new Fragment[Fragment.Count];
            for (int i = 0; i < fragments.Length; i++) fragments[i] = new Fragment(random, i);
            rockVertices = new Vector3[Fragment.Count * 20 * 3];
            rockColors = new Color32[rockVertices.Length];
            rockIndices = new int[rockVertices.Length];
            for (int i = 0; i < rockIndices.Length; i++) rockIndices[i] = i;
            stone = new Material(shader)
            {
                name = "Transit fragments", hideFlags = HideFlags.HideAndDontSave,
                mainTexture = Texture2D.whiteTexture, renderQueue = (int)RenderQueue.Transparent - 16
            };
            rocks = new Mesh { name = "Transit fragments", hideFlags = HideFlags.HideAndDontSave };
            rocks.MarkDynamic();
            rocks.bounds = new Bounds(Vector3.zero, Vector3.one * 300f);
            return true;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Hide() => motion = default;

    public void Dispose()
    {
        if (disabled) return;
        disabled = true;
        Hide();
        if (mesh) UnityEngine.Object.Destroy(mesh);
        if (rocks) UnityEngine.Object.Destroy(rocks);
        if (material) UnityEngine.Object.Destroy(material);
        if (stone) UnityEngine.Object.Destroy(stone);
        if (glow) UnityEngine.Object.Destroy(glow);
    }
}
