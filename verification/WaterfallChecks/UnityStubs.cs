namespace UnityEngine;

internal record struct Vector2(float x, float y);
internal record struct Color32(byte r, byte g, byte b, byte a);

internal record struct Vector3(float x, float y, float z)
{
    public static Vector3 up => new(0f, 1f, 0f);
    public static Vector3 right => new(1f, 0f, 0f);
    public static Vector3 forward => new(0f, 0f, 1f);
    public float sqrMagnitude => x * x + y * y + z * z;
    public static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
    public static Vector3 Cross(Vector3 a, Vector3 b) => new(a.y * b.z - a.z * b.y,
        a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
    public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
    public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
    public static Vector3 operator *(Vector3 a, float s) => new(a.x * s, a.y * s, a.z * s);
}

internal static class Mathf
{
    internal static float Min(float a, float b) => MathF.Min(a, b);
    internal static float Max(float a, float b) => MathF.Max(a, b);
    internal static float Sqrt(float x) => MathF.Sqrt(x);
    internal static float Exp(float x) => MathF.Exp(x);
    internal static float Abs(float x) => MathF.Abs(x);
    internal static float Sin(float x) => MathF.Sin(x);
    internal static float Repeat(float x, float period) => x - MathF.Floor(x / period) * period;
    internal static int FloorToInt(float x) => (int)MathF.Floor(x);
    internal static int RoundToInt(float x) => (int)MathF.Round(x);
    internal static float Clamp(float x, float min, float max) => Math.Clamp(x, min, max);
    internal static float Clamp01(float x) => Math.Clamp(x, 0f, 1f);
    internal static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
}
