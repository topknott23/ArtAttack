using System.Globalization;
using System.Runtime.InteropServices;
using ArtAttack.Shared.Models;

namespace ArtAttack.Client.Services;

/// <summary>
/// Pure C# WebGL2 geometry generator.
/// Triangulates normalized strokes into smooth round-capped line segments and joints
/// packed as interleaved float32 vertices: [x_ndc, y_ndc, r, g, b, a].
/// </summary>
public static class WebGlGeometryBuilder
{
    private const int CapSegments = 10;

    public static byte[] BuildVertexBuffer(
        IReadOnlyList<DrawingStroke> strokes,
        DrawingStroke? activeStroke,
        string backgroundHex,
        float aspectRatio)
    {
        var vertices = new List<float>(4096);
        var bg = ParseHexColor(backgroundHex);

        foreach (var stroke in strokes)
            AppendStroke(vertices, stroke, bg, aspectRatio);

        if (activeStroke is not null)
            AppendStroke(vertices, activeStroke, bg, aspectRatio);

        if (vertices.Count == 0)
            return Array.Empty<byte>();

        var floatArray = vertices.ToArray();
        return MemoryMarshal.AsBytes(floatArray.AsSpan()).ToArray();
    }

    public static (float R, float G, float B) ParseHexColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return (1f, 1f, 1f);
        var clean = hex.Trim().TrimStart('#');
        if (clean.Length == 6 &&
            byte.TryParse(clean[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) &&
            byte.TryParse(clean[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) &&
            byte.TryParse(clean[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
        {
            return (r / 255f, g / 255f, b / 255f);
        }
        return (0.07f, 0.09f, 0.15f);
    }

    private static void AppendStroke(
        List<float> v,
        DrawingStroke stroke,
        (float R, float G, float B) bgColor,
        float aspectRatio)
    {
        if (stroke.Points.Count == 0) return;

        var (r, g, b) = stroke.IsEraser ? bgColor : ParseHexColor(stroke.ColorHex);
        // Radius in NDC x-space (normalized width 0..1 maps to NDC width 2.0)
        float radiusX = Math.Clamp(stroke.BrushSize, 0.002f, 0.08f);
        float radiusY = radiusX * aspectRatio;

        if (stroke.Points.Count == 1)
        {
            var p = ToNdc(stroke.Points[0]);
            AddCircle(v, p.X, p.Y, radiusX, radiusY, r, g, b);
            return;
        }

        // First cap
        var first = ToNdc(stroke.Points[0]);
        AddCircle(v, first.X, first.Y, radiusX, radiusY, r, g, b);

        for (int i = 0; i < stroke.Points.Count - 1; i++)
        {
            var a = ToNdc(stroke.Points[i]);
            var c = ToNdc(stroke.Points[i + 1]);

            // Compute perpendicular vector in isotropic (aspect-corrected) space
            float dx = c.X - a.X;
            float dy = (c.Y - a.Y) / aspectRatio;
            float len = MathF.Sqrt(dx * dx + dy * dy);
            if (len < 0.00001f) continue;

            float nx = -dy / len;
            float ny = dx / len;

            float ox = nx * radiusX;
            float oy = ny * radiusY;

            // Quad = 2 triangles
            AddVertex(v, a.X + ox, a.Y + oy, r, g, b);
            AddVertex(v, a.X - ox, a.Y - oy, r, g, b);
            AddVertex(v, c.X + ox, c.Y + oy, r, g, b);

            AddVertex(v, c.X + ox, c.Y + oy, r, g, b);
            AddVertex(v, a.X - ox, a.Y - oy, r, g, b);
            AddVertex(v, c.X - ox, c.Y - oy, r, g, b);

            // Round joint / end cap
            AddCircle(v, c.X, c.Y, radiusX, radiusY, r, g, b);
        }
    }

    private static void AddCircle(
        List<float> v,
        float cx,
        float cy,
        float rx,
        float ry,
        float r,
        float g,
        float b)
    {
        const float step = MathF.Tau / CapSegments;
        for (int i = 0; i < CapSegments; i++)
        {
            float a1 = i * step;
            float a2 = (i + 1) * step;

            AddVertex(v, cx, cy, r, g, b);
            AddVertex(v, cx + MathF.Cos(a1) * rx, cy + MathF.Sin(a1) * ry, r, g, b);
            AddVertex(v, cx + MathF.Cos(a2) * rx, cy + MathF.Sin(a2) * ry, r, g, b);
        }
    }

    private static (float X, float Y) ToNdc(StrokePoint p) =>
        (p.X * 2f - 1f, 1f - p.Y * 2f);

    private static void AddVertex(List<float> v, float x, float y, float r, float g, float b)
    {
        v.Add(x);
        v.Add(y);
        v.Add(r);
        v.Add(g);
        v.Add(b);
        v.Add(1f);
    }
}
