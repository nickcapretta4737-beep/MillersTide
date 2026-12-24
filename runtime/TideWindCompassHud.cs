using System;
using System.Globalization;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MillersTide;

internal sealed class TideWindCompassHud : IDisposable
{
    private const int IconResolution = 48;
    private const float IconSize = 20f;
    private const float IconGap = 6f;
    private static readonly string[] Cardinals = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
    private static readonly Rect DialUvs = new(0f, 0f, 0.5f, 1f);
    private static readonly Rect NeedleUvs = new(0.5f, 0f, 0.5f, 1f);
    private readonly GUIContent label = new();
    private Texture2D atlas;
    private GUIStyle measuredStyle;
    private int lastHeading = int.MinValue;
    private int lastSpeed;
    private bool lastGale;
    private float labelWidth;

    internal void Draw(Rect row, Vector3 downwind, GUIStyle statusStyle, float speed, bool gale)
    {
        int heading = Heading(downwind);
        int displayedSpeed = Mathf.RoundToInt(gale ? speed : speed * 10f);
        if (heading != lastHeading || lastSpeed != displayedSpeed || lastGale != gale ||
            !ReferenceEquals(measuredStyle, statusStyle))
        {
            label.text = heading < 0 && displayedSpeed == 0 ? "0.0 m/s  •  CALM" :
                gale ? $"DAWN GALE  •  {displayedSpeed} m/s  •  {FormatHeading(heading)}" :
                $"{(displayedSpeed / 10f).ToString("F1", CultureInfo.InvariantCulture)} m/s  •  {FormatHeading(heading)}";
            lastSpeed = displayedSpeed;
            lastGale = gale;
            labelWidth = Mathf.Ceil(statusStyle.CalcSize(label).x);
            lastHeading = heading;
            measuredStyle = statusStyle;
        }

        float size = Mathf.Min(IconSize, row.height);
        float contentWidth = size + IconGap + labelWidth;
        if (heading < 0 || size < 12f || contentWidth > row.width)
        {
            GUI.Label(row, label, statusStyle);
            return;
        }

        atlas ??= CreateAtlas();
        float left = row.center.x - contentWidth * 0.5f;
        var icon = new Rect(left, row.center.y - size * 0.5f, size, size);
        GUI.DrawTextureWithTexCoords(icon, atlas, DialUvs, alphaBlend: true);

        Matrix4x4 matrix = GUI.matrix;
        try
        {
            GUIUtility.RotateAroundPivot(heading, icon.center);
            GUI.DrawTextureWithTexCoords(icon, atlas, NeedleUvs, alphaBlend: true);
        }
        finally
        {
            GUI.matrix = matrix;
        }

        var text = new Rect(icon.xMax + IconGap, row.y, labelWidth, row.height);
        GUI.Label(text, label, statusStyle);
    }

    internal static int Heading(Vector3 downwind)
    {
        float east = -downwind.x;
        float north = -downwind.z;
        if (float.IsNaN(east) || float.IsNaN(north) || float.IsInfinity(east) || float.IsInfinity(north) ||
            Mathf.Max(Mathf.Abs(east), Mathf.Abs(north)) < 0.0001f)
            return -1;

        // Stationeers' compass reads north at -Z and east at -X. The input already points downwind.
        float angle = Mathf.Atan2(east, north) * Mathf.Rad2Deg;
        return Mathf.FloorToInt(angle + 360.5f) % 360;
    }

    internal static string FormatHeading(int heading)
    {
        if (heading < 0)
            return "WIND UNAVAILABLE";

        string cardinal = Cardinals[(heading + 22) / 45 % Cardinals.Length];
        return "WIND TO " + cardinal + " " + heading.ToString("000", CultureInfo.InvariantCulture) + "°";
    }

    private static Texture2D CreateAtlas()
    {
        int width = 2 * IconResolution;
        var pixels = new Color32[width * IconResolution];
        for (int y = 0; y < IconResolution; y++)
        {
            for (int x = 0; x < IconResolution; x++)
            {
                // The static dial's north mark and the needle point toward the top of the texture.
                float u = (2f * x + 1f) / IconResolution - 1f;
                float v = (2f * y + 1f) / IconResolution - 1f;
                float horizontal = Mathf.Abs(u);
                float vertical = Mathf.Abs(v);
                float radius = Mathf.Sqrt(u * u + v * v);
                float rim = Mathf.Clamp01((0.072f - Mathf.Abs(radius - 0.75f)) * 22f) * 0.55f;
                float northMark = BoxCoverage(horizontal, v, 0.088f, 0.65f, 0.96f);
                float otherMarks = Mathf.Max(BoxCoverage(horizontal, -v, 0.055f, 0.64f, 0.82f),
                    BoxCoverage(vertical, horizontal, 0.055f, 0.64f, 0.82f));
                float dialOpacity = Mathf.Max(rim, Mathf.Max(northMark, 0.62f * otherMarks));
                int index = y * width + x;
                pixels[index] = new Color32(161, 192, 211, ToByte(dialOpacity));

                float headEdge = Mathf.Min(v - 0.08f, Mathf.Min(0.60f - v, (0.60f - v) * 0.50f - horizontal));
                float tip = Mathf.Clamp01((headEdge + 0.022f) * 24f);
                float tail = BoxCoverage(horizontal, v, 0.086f, -0.49f, 0.18f);
                pixels[index + IconResolution] = tip >= tail
                    ? new Color32(146, 233, 252, ToByte(tip))
                    : new Color32(106, 168, 195, ToByte(0.86f * tail));
            }
        }

        var texture = new Texture2D(width, IconResolution, TextureFormat.RGBA32, false)
        {
            name = "Miller's Tide wind compass",
            hideFlags = HideFlags.HideAndDontSave,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    private static float BoxCoverage(float absoluteAcross, float along, float halfWidth, float start, float end)
    {
        float inside = Mathf.Min(halfWidth - absoluteAcross, Mathf.Min(along - start, end - along));
        return Mathf.Clamp01((inside + 0.022f) * 24f);
    }

    private static byte ToByte(float alpha) => (byte)Mathf.RoundToInt(alpha * 255f);

    public void Dispose()
    {
        Object.Destroy(atlas);
        atlas = null;
    }
}
