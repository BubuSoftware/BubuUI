using System;
using System.IO;
using System.Text;

namespace BubuUI.Rendering.Web;

/// <summary>
/// Encodes a BubuUI <see cref="DisplayList"/> into the byte protocol consumed by
/// the vello_webgpu WASM bridge (native/vello_webgpu/src/lib.rs).
/// Returns false when the list contains commands the v1 protocol cannot express;
/// the caller should then use another presenter (e.g. CPU) for that frame.
/// </summary>
public static class WebSceneEncoder
{
    private const uint Magic = 0x5057_4756; // "VWGP"
    private const ushort Version = 1;

    public static bool TryEncode(DisplayList list, out byte[] bytes)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(Magic);
        writer.Write(Version);
        var countOffset = stream.Position;
        writer.Write(0u);

        int count = 0;
        foreach (var command in list.Commands)
        {
            switch (command)
            {
                case FillRect fill:
                    if (!TryColor(fill.Brush, out var rectColor)) return Fail(out bytes);
                    writer.Write((byte)1);
                    WriteRect(writer, fill.Rect);
                    WriteColor(writer, rectColor);
                    break;
                case FillRoundedRect rounded:
                    if (!TryColor(rounded.Brush, out var roundColor)) return Fail(out bytes);
                    writer.Write((byte)2);
                    WriteRectPath(writer, rounded.Rect, rounded.Radius);
                    WriteColor(writer, roundColor);
                    break;
                case FillEllipse ellipse:
                    if (!TryColor(ellipse.Brush, out var ellipseColor)) return Fail(out bytes);
                    writer.Write((byte)2);
                    WriteEllipsePath(writer, ellipse.Bounds);
                    WriteColor(writer, ellipseColor);
                    break;
                case StrokeRect strokeRect:
                    if (!TryColor(strokeRect.Brush, out var strokeColor)) return Fail(out bytes);
                    writer.Write((byte)3);
                    WriteRectPath(writer, strokeRect.Rect, 0);
                    writer.Write((double)strokeRect.Width);
                    WriteColor(writer, strokeColor);
                    break;
                case FillPath fillPath:
                    if (!TryColor(fillPath.Brush, out var fillColor)) return Fail(out bytes);
                    writer.Write((byte)2);
                    WritePath(writer, fillPath.Path);
                    WriteColor(writer, fillColor);
                    break;
                case StrokePath strokePath:
                    if (!TryColor(strokePath.Brush, out var pathColor)) return Fail(out bytes);
                    writer.Write((byte)3);
                    WritePath(writer, strokePath.Path);
                    writer.Write((double)strokePath.Width);
                    WriteColor(writer, pathColor);
                    break;
                case PushClip clip:
                    writer.Write((byte)4);
                    WriteRect(writer, clip.Rect);
                    break;
                case PopClip:
                    writer.Write((byte)5);
                    break;
                case PushTransform transform:
                    writer.Write((byte)6);
                    WriteTransform(writer, transform.Transform);
                    break;
                case PopTransform:
                    writer.Write((byte)7);
                    break;
                default:
                    // Gradients, glyph runs, images, shadows and layers need a
                    // later protocol version. Let the host fall back for now.
                    return Fail(out bytes);
            }
            count++;
        }

        writer.Flush();
        var buffer = stream.ToArray();
        Array.Copy(BitConverter.GetBytes((uint)count), 0, buffer, countOffset, 4);
        bytes = buffer;
        return true;
    }

    private static bool Fail(out byte[] bytes)
    {
        bytes = [];
        return false;
    }

    private static bool TryColor(Brush brush, out Color color)
    {
        if (brush is SolidColorBrush solid)
        {
            color = solid.Color;
            return true;
        }
        color = default;
        return false;
    }

    private static void WriteColor(BinaryWriter writer, Color color)
    {
        writer.Write(color.R / 255f);
        writer.Write(color.G / 255f);
        writer.Write(color.B / 255f);
        writer.Write(color.A / 255f);
    }

    private static void WriteRect(BinaryWriter writer, Rect rect)
    {
        writer.Write((double)rect.Left);
        writer.Write((double)rect.Top);
        writer.Write((double)rect.Right);
        writer.Write((double)rect.Bottom);
    }

    private static void WriteRectPath(BinaryWriter writer, Rect rect, double radius)
    {
        writer.Write(6u + (radius > 0 ? 4u : 0u));
        writer.Write((byte)0); // MoveTo
        writer.Write((double)rect.Left + radius);
        writer.Write((double)rect.Top);
        writer.Write((byte)1); // LineTo
        writer.Write((double)rect.Right - radius);
        writer.Write((double)rect.Top);
        if (radius > 0)
        {
            writer.Write((byte)2);
            writer.Write((double)rect.Right);
            writer.Write((double)rect.Top);
            writer.Write((double)rect.Right);
            writer.Write((double)rect.Top + radius);
        }
        writer.Write((byte)1);
        writer.Write((double)rect.Right);
        writer.Write((double)rect.Bottom - radius);
        if (radius > 0)
        {
            writer.Write((byte)2);
            writer.Write((double)rect.Right);
            writer.Write((double)rect.Bottom);
            writer.Write((double)rect.Right - radius);
            writer.Write((double)rect.Bottom);
        }
        writer.Write((byte)1);
        writer.Write((double)rect.Left + radius);
        writer.Write((double)rect.Bottom);
        if (radius > 0)
        {
            writer.Write((byte)2);
            writer.Write((double)rect.Left);
            writer.Write((double)rect.Bottom);
            writer.Write((double)rect.Left);
            writer.Write((double)rect.Bottom - radius);
        }
        writer.Write((byte)1);
        writer.Write((double)rect.Left);
        writer.Write((double)rect.Top + radius);
        if (radius > 0)
        {
            writer.Write((byte)2);
            writer.Write((double)rect.Left);
            writer.Write((double)rect.Top);
            writer.Write((double)rect.Left + radius);
            writer.Write((double)rect.Top);
        }
        writer.Write((byte)4); // Close
    }

    private static void WriteEllipsePath(BinaryWriter writer, Rect rect)
    {
        double cx = (rect.Left + rect.Right) / 2, cy = (rect.Top + rect.Bottom) / 2;
        double rx = rect.Width / 2, ry = rect.Height / 2;
        double k = 0.5522847498307936;
        writer.Write(6u); // Move + 4 cubics + close
        writer.Write((byte)0);
        writer.Write(cx + rx);
        writer.Write(cy);
        Cubic(writer, cx + rx, cy + k * ry, cx + k * rx, cy + ry, cx, cy + ry);
        Cubic(writer, cx - k * rx, cy + ry, cx - rx, cy + k * ry, cx - rx, cy);
        Cubic(writer, cx - rx, cy - k * ry, cx - k * rx, cy - ry, cx, cy - ry);
        Cubic(writer, cx + k * rx, cy - ry, cx + rx, cy - k * ry, cx + rx, cy);
        writer.Write((byte)4);
    }

    private static void Cubic(BinaryWriter writer, double x1, double y1, double x2, double y2, double x3, double y3)
    {
        writer.Write((byte)3);
        writer.Write(x1);
        writer.Write(y1);
        writer.Write(x2);
        writer.Write(y2);
        writer.Write(x3);
        writer.Write(y3);
    }

    private static void WritePath(BinaryWriter writer, PathGeometry path)
    {
        writer.Write((uint)path.Segments.Count);
        foreach (var segment in path.Segments)
        {
            writer.Write(segment.Verb switch
            {
                PathVerb.MoveTo => (byte)0,
                PathVerb.LineTo => (byte)1,
                PathVerb.QuadraticTo => (byte)2,
                PathVerb.CubicTo => (byte)3,
                PathVerb.Close => (byte)4,
                _ => (byte)4,
            });
            switch (segment.Verb)
            {
                case PathVerb.MoveTo:
                case PathVerb.LineTo:
                    writer.Write(segment.X0);
                    writer.Write(segment.Y0);
                    break;
                case PathVerb.QuadraticTo:
                    writer.Write(segment.X0);
                    writer.Write(segment.Y0);
                    writer.Write(segment.X1);
                    writer.Write(segment.Y1);
                    break;
                case PathVerb.CubicTo:
                    writer.Write(segment.X0);
                    writer.Write(segment.Y0);
                    writer.Write(segment.X1);
                    writer.Write(segment.Y1);
                    writer.Write(segment.X2);
                    writer.Write(segment.Y2);
                    break;
            }
        }
    }

    private static void WriteTransform(BinaryWriter writer, Transform transform)
    {
        writer.Write((double)transform.M11);
        writer.Write((double)transform.M12);
        writer.Write((double)transform.M21);
        writer.Write((double)transform.M22);
        writer.Write((double)transform.M31);
        writer.Write((double)transform.M32);
    }
}
