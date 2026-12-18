namespace UnityEngine;

internal static class Time { internal const float deltaTime = 1f / 60f; }
internal static class RenderSettings
{
    internal static float ambientIntensity = 0.1f;
    internal static Material skybox = new();
}
internal class Object
{
    private bool destroyed;
    public static implicit operator bool(Object value) => value != null && !value.destroyed;
    internal static void Destroy(Object value)
    {
        if (value == null) return;
        value.destroyed = true;
        if (value is GameObject entity) Destroy(entity.Light);
    }
}
internal sealed class Material : Object
{
    internal object shader = typeof(Material);
    private float exposure = 1f;
    private Color tint = new(0.3f, 0.4f, 0.6f);
    internal bool HasProperty(string name) => name is "_Exposure" or "_SkyTint";
    internal float GetFloat(string name) => exposure;
    internal void SetFloat(string name, float value) => exposure = value;
    internal Color GetColor(string name) => tint;
    internal void SetColor(string name, Color value) => tint = value;
}
internal sealed class Transform
{
    internal Vector3 position = new(0f, 24f, 0f);
    internal Quaternion rotation;
}
internal sealed class Camera : Object
{
    internal bool isActiveAndEnabled = true, orthographic;
    internal readonly Transform transform = new();
}
internal enum HideFlags { None, HideAndDontSave }
internal enum LightType { Point, Directional }
internal enum LightShadows { None }
internal sealed class GameObject : Object
{
    internal static readonly List<GameObject> Created = new();
    internal GameObject(string name) => Created.Add(this);
    internal HideFlags hideFlags;
    internal Light Light;
    internal T AddComponent<T>() where T : Light, new()
    {
        var light = new T { gameObject = this };
        Light = light;
        return light;
    }
}
internal class Light : Object
{
    internal GameObject gameObject;
    internal readonly Transform transform = new();
    internal LightType type;
    internal LightShadows shadows;
    internal bool enabled = true;
    internal int cullingMask = -1;
    internal float intensity;
    internal Color color = Color.white;
}
internal readonly record struct Quaternion(Vector3 Direction)
{
    internal static Quaternion LookRotation(Vector3 forward, Vector3 up) => new(forward.normalized);
}
internal readonly record struct Vector2(float x, float y)
{
    internal float sqrMagnitude => x * x + y * y;
    internal Vector2 normalized => sqrMagnitude == 0 ? default : new(x / MathF.Sqrt(sqrMagnitude), y / MathF.Sqrt(sqrMagnitude));
    public static Vector2 operator -(Vector2 a, Vector2 b) => new(a.x - b.x, a.y - b.y);
}
internal readonly record struct Vector3(float x, float y, float z)
{
    internal static Vector3 up => new(0, 1, 0);
    internal float sqrMagnitude => x * x + y * y + z * z;
    internal Vector3 normalized => sqrMagnitude > 0f ? this * (1f / MathF.Sqrt(sqrMagnitude)) : default;
    public static Vector3 operator *(Vector3 v, float k) => new(v.x * k, v.y * k, v.z * k);
    public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
}
internal enum ColorSpace { Linear, Gamma }
internal static class QualitySettings { internal static ColorSpace activeColorSpace; }
internal readonly record struct Color32(byte r, byte g, byte b, byte a)
{
    public static implicit operator Color(Color32 c) => new(c.r / 255f, c.g / 255f, c.b / 255f, c.a / 255f);
    internal static Color32 Lerp(Color32 from, Color32 to, float t) => new(
        (byte)Mathf.Lerp(from.r, to.r, t), (byte)Mathf.Lerp(from.g, to.g, t),
        (byte)Mathf.Lerp(from.b, to.b, t), (byte)Mathf.Lerp(from.a, to.a, t));
}
internal readonly record struct Color(float r, float g, float b, float a = 1f)
{
    internal static Color white => new(1, 1, 1);
    internal Color linear => new(Lin(r), Lin(g), Lin(b), a);
    private static float Lin(float x) => x <= 0.04045f ? x / 12.92f : MathF.Pow((x + 0.055f) / 1.055f, 2.4f);
    public static Color operator *(Color x, Color y) => new(x.r * y.r, x.g * y.g, x.b * y.b, x.a * y.a);
    internal static Color Lerp(Color first, Color second, float t) => new(
        Mathf.Lerp(first.r, second.r, t), Mathf.Lerp(first.g, second.g, t),
        Mathf.Lerp(first.b, second.b, t), Mathf.Lerp(first.a, second.a, t));
}
internal static class Mathf
{
    internal const float PI = MathF.PI;
    internal static float Sin(float x) => MathF.Sin(x);
    internal static float Cos(float x) => MathF.Cos(x);
    internal static float Abs(float x) => MathF.Abs(x);
    internal static int FloorToInt(float x) => (int)MathF.Floor(x);
    internal static float LerpUnclamped(float a, float b, float t) => a + (b - a) * t;
    internal static float Min(float a, float b) => MathF.Min(a, b);
    internal static float Max(float a, float b) => MathF.Max(a, b);
    internal static bool Approximately(float x, float y) => MathF.Abs(x - y) < 1e-6f;
    internal static float Clamp01(float t) => Math.Clamp(t, 0f, 1f);
    internal static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
    internal static float InverseLerp(float a, float b, float t) => a == b ? 0f : Clamp01((t - a) / (b - a));
    internal static float SmoothStep(float a, float b, float t)
    {
        t = Clamp01(t);
        return Lerp(a, b, t * t * (3f - 2f * t));
    }
    internal static float MoveTowards(float value, float target, float delta) =>
        MathF.Abs(target - value) <= delta ? target : value + MathF.CopySign(delta, target - value);
}
