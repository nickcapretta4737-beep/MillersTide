using UnityEngine;
using UnityEngine.UI;

namespace MillersTide;

internal sealed class TideMenuGlyph : MaskableGraphic
{
    internal enum Mark { Wave, New, Load, Tutorials, Join, Workshop, Scenarios, Settings, Appearance, Arrow, Check }

    private Mark mark;
    private readonly Vector2[] points = new Vector2[72];
    private int count;
    private Vector2 origin;
    private float scale, pixel;

    internal static TideMenuGlyph Add(Transform parent, Mark mark, Color color)
    {
        var go = new GameObject("Miller's Tide " + mark, typeof(RectTransform), typeof(CanvasRenderer));
        go.SetActive(false);
        go.transform.SetParent(parent, false);
        var glyph = go.AddComponent<TideMenuGlyph>();
        glyph.mark = mark;
        glyph.color = color;
        glyph.raycastTarget = false;
        go.SetActive(true);
        return glyph;
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Rect rect = rectTransform.rect;
        float size = Mathf.Min(rect.width, rect.height);
        if (size <= 0f) return;
        // Draw in a square with the origin at top left, preserving the artwork's aspect.
        scale = size / (mark == Mark.Wave ? 96f : mark == Mark.Arrow ? 16f : 32f);
        pixel = 1f / Mathf.Max(0.01f, canvas ? canvas.scaleFactor : 1f);
        origin = rect.center + new Vector2(-size, size) * 0.5f;

        switch (mark)
        {
            case Mark.Wave:
                // The arc breaks at the waterline. A second swell wraps under the curl.
                Arc(mesh, 48, 48, 42, 165, 375, 3.2f);
                Disk(mesh, 32, 29, 8.5f);
                Disk(mesh, 54, 20, 1.7f);
                Disk(mesh, 65, 26, 1.15f);
                Begin(9, 66);
                Curve(29, 65, 32, 36, 56, 36);
                Curve(67, 36, 75, 43, 78, 53);
                Curve(61, 42, 48, 61, 65, 67);
                Curve(71, 69, 80, 68, 87, 65);
                Stroke(mesh, 4.6f);
                Begin(15, 75);
                Curve(30, 74, 36, 56, 48, 51);
                Curve(41, 68, 57, 80, 78, 75);
                Stroke(mesh, 3.6f);
                Begin(26, 83);
                Curve(32, 81, 36, 77, 39, 74);
                Curve(45, 83, 55, 86, 65, 86);
                Stroke(mesh, 3.2f);
                break;
            case Mark.New:
                Arc(mesh, 16, 16, 12, 0, 360);
                Line(mesh, 10, 16, 22, 16);
                Line(mesh, 16, 10, 16, 22);
                break;
            case Mark.Load:
                Begin(4, 26); To(4, 6); To(13, 6); To(16, 9); To(26, 9); To(26, 13);
                Stroke(mesh);
                Begin(4, 26); To(8, 13); To(29, 13); To(25, 26);
                Stroke(mesh, closed: true);
                break;
            case Mark.Tutorials:
                Begin(16, 9);
                Curve(12, 6, 8, 6, 3, 6);
                To(3, 24);
                Curve(8, 24, 12, 24, 16, 27);
                Curve(20, 24, 24, 24, 29, 24);
                To(29, 6);
                Curve(24, 6, 20, 6, 16, 9);
                Stroke(mesh);
                Line(mesh, 16, 9, 16, 27);
                break;
            case Mark.Join:
                Arc(mesh, 16, 16, 12.5f, 0, 360);
                Begin(16, 3.5f);
                Curve(8, 10, 8, 22, 16, 28.5f);
                Curve(24, 22, 24, 10, 16, 3.5f);
                Stroke(mesh);
                Line(mesh, 4, 16, 28, 16);
                break;
            case Mark.Workshop:
                Begin(16, 3); To(28, 10); To(28, 23); To(16, 30); To(4, 23); To(4, 10);
                Stroke(mesh, closed: true);
                Begin(4, 10); To(16, 17); To(28, 10);
                Stroke(mesh);
                Line(mesh, 16, 17, 16, 29);
                break;
            case Mark.Scenarios:
                Arc(mesh, 16, 16, 12.5f, 0, 360);
                Begin(22, 10); To(18.5f, 18.5f); To(10, 22); To(13.5f, 13.5f);
                Stroke(mesh, closed: true);
                Line(mesh, 13.5f, 13.5f, 18.5f, 18.5f);
                break;
            case Mark.Settings:
                Slider(mesh, 11, 6);
                Slider(mesh, 21, 16);
                Slider(mesh, 13, 26);
                break;
            case Mark.Appearance:
                Arc(mesh, 16, 10, 6, 0, 360);
                Begin(5, 28);
                Curve(5, 17, 27, 17, 27, 28);
                Stroke(mesh);
                break;
            case Mark.Check:
                Begin(3, 16); To(12, 25); To(29, 6);
                Stroke(mesh, 5f);
                break;
            case Mark.Arrow:
                Begin(5.5f, 2.5f); To(11, 8); To(5.5f, 13.5f);
                Stroke(mesh, 1.7f);
                break;
        }
    }

    private void Slider(VertexHelper mesh, float x, float y)
    {
        Line(mesh, 4, y, x - 3, y);
        Arc(mesh, x, y, 3, 0, 360);
        Line(mesh, x + 3, y, 28, y);
    }

    private void Line(VertexHelper mesh, float x, float y, float u, float v)
    {
        Begin(x, y);
        To(u, v);
        Stroke(mesh);
    }

    private void Begin(float x, float y)
    {
        count = 0;
        To(x, y);
    }

    private void To(float x, float y) => points[count++] = new Vector2(x, y);

    private void Curve(float x1, float y1, float x2, float y2, float x3, float y3)
    {
        Vector2 a = points[count - 1], b = new(x1, y1), c = new(x2, y2), d = new(x3, y3);
        for (int i = 1; i <= 14; i++)
        {
            float t = i / 14f, s = 1f - t;
            points[count++] = s * s * s * a + 3f * s * t * (s * b + t * c) + t * t * t * d;
        }
    }

    private void Arc(VertexHelper mesh, float x, float y, float r, float start, float end, float width = 2f)
    {
        count = 0;
        bool closed = end - start == 360f;
        const int steps = 48;
        for (int i = 0; i < (closed ? steps : steps + 1); i++)
        {
            float angle = Mathf.Lerp(start, end, i / (float)steps) * Mathf.Deg2Rad;
            To(x + r * Mathf.Cos(angle), y + r * Mathf.Sin(angle));
        }
        Stroke(mesh, width, closed);
    }

    private Vector2 Position(Vector2 p) => origin + new Vector2(p.x, -p.y) * scale;

    // Share the miter at each bend so translucent edges never double up. Fade
    // over one screen pixel, independent of the menu's reference resolution.
    private void Stroke(VertexHelper mesh, float width = 2f, bool closed = false)
    {
        float core = Mathf.Max(0f, (width * scale - pixel) * 0.5f);
        float edge = core + pixel;
        Color ink = color;
        ink.a *= Mathf.Clamp01(width * scale / pixel);
        Color clear = ink;
        clear.a = 0f;
        int first = mesh.currentVertCount;
        for (int i = 0; i < count; i++)
        {
            Vector2 p = Position(points[i]);
            Vector2 before = (p - Position(points[(i + count - 1) % count])).normalized;
            Vector2 after = (Position(points[(i + 1) % count]) - p).normalized;
            if (!closed && i == 0) before = after;
            if (!closed && i == count - 1) after = before;
            Vector2 tangent = (before + after) / Mathf.Max(0.32f, 1f + Vector2.Dot(before, after));
            Vector2 n = new(-tangent.y, tangent.x);
            int k = mesh.currentVertCount;
            mesh.AddVert(p - n * edge, clear, Vector2.zero);
            mesh.AddVert(p - n * core, ink, Vector2.zero);
            mesh.AddVert(p + n * core, ink, Vector2.zero);
            mesh.AddVert(p + n * edge, clear, Vector2.zero);
            if (i == 0 && !closed) continue;
            int previous = i == 0 ? first + (count - 1) * 4 : k - 4;
            for (int j = 0; j < 3; j++)
            {
                mesh.AddTriangle(previous + j, k + j + 1, k + j);
                mesh.AddTriangle(previous + j, previous + j + 1, k + j + 1);
            }
        }
    }

    private void Disk(VertexHelper mesh, float x, float y, float radius)
    {
        Vector2 p = Position(new Vector2(x, y));
        int center = mesh.currentVertCount;
        Color clear = color;
        clear.a = 0;
        mesh.AddVert(p, color, Vector2.zero);
        for (int i = 0; i <= 32; i++)
        {
            float angle = i * Mathf.PI / 16f;
            Vector2 n = new(Mathf.Cos(angle), -Mathf.Sin(angle));
            int k = mesh.currentVertCount;
            mesh.AddVert(p + n * (radius * scale - pixel * 0.5f), color, Vector2.zero);
            mesh.AddVert(p + n * (radius * scale + pixel * 0.5f), clear, Vector2.zero);
            if (i == 0) continue;
            mesh.AddTriangle(center, k - 2, k);
            mesh.AddTriangle(k - 2, k - 1, k);
            mesh.AddTriangle(k, k - 1, k + 1);
        }
    }
}
