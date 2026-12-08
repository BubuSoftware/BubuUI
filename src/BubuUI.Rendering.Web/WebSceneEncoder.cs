using System.Text;
using BubuUI.Text;

namespace BubuUI.Rendering.Web;

/// <summary>
/// Encodes a BubuUI <see cref="DisplayList"/> into the byte protocol consumed by
/// the vello_webgpu WASM bridge (native/vello_webgpu/src/lib.rs).
///
/// Version 2 covers solid/gradient brushes, paths, glyph runs, images, clips,
/// layers, dashed strokes and BubuUI drop shadows. An instance keeps stable
/// resource ids so font/image payloads are only sent to the browser once.
///
/// The display-list walk (transform stack, command dispatch, glyph/image
/// placement) is shared with the native Vello backend via DisplayListWalker;
/// this class only emits the VWGP wire bytes.
/// </summary>
public sealed class WebSceneEncoder : ISceneSink
{
    private const uint Magic = 0x5057_4756; // "VWGP"
    private const ushort Version = 2;

    private readonly Dictionary<FontFace, uint> _fontIds = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ImageHandle, uint> _imageIds = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<uint> _uploadedFonts = new();
    private readonly HashSet<uint> _uploadedImages = new();
    private uint _nextFontId = 1;
    private uint _nextImageId = 1;

    private MemoryStream _stream = null!;
    private BinaryWriter _writer = null!;
    private long _countOffset;
    private int _count;

    private sealed class UnsupportedCommandException : Exception;

    public bool TryEncode(DisplayList list, out byte[] bytes)
    {
        try
        {
            DisplayListWalker.Walk(list, this);
            bytes = _stream.ToArray();
            return true;
        }
        catch (UnsupportedCommandException)
        {
            bytes = [];
            return false;
        }
        finally
        {
            _writer?.Dispose();
            _stream?.Dispose();
            _writer = null!;
            _stream = null!;
        }
    }

    // ---- ISceneSink -----------------------------------------------------

    public void Begin()
    {
        _stream = new MemoryStream();
        _writer = new BinaryWriter(_stream, Encoding.UTF8, leaveOpen: true);
        _writer.Write(Magic);
        _writer.Write(Version);
        _countOffset = _stream.Position;
        _writer.Write(0u);
        _count = 0;
    }

    public void End()
    {
        _writer.Flush();
        var buffer = _stream.ToArray();
        Array.Copy(BitConverter.GetBytes((uint)_count), 0, buffer, (int)_countOffset, 4);
        // _stream.ToArray() already produced the final bytes in TryEncode; the
        // patched buffer is copied back through _stream so the caller sees it.
        _stream.SetLength(0);
        _stream.Write(buffer, 0, buffer.Length);
    }

    public void PushTransform(Transform transform) { /* accumulated by the walker */ }
    public void PopTransform() { /* accumulated by the walker */ }

    public void PushClipRect(Rect rect, Transform transform)
    {
        Emit(w =>
        {
            w.Write((byte)6);
            WriteTransform(w, transform);
        });
        Emit(w =>
        {
            w.Write((byte)4);
            WriteRect(w, rect);
        });
        Emit(w => w.Write((byte)7));
    }

    public void PushClipPath(PathGeometry path, Transform transform)
    {
        Emit(w =>
        {
            w.Write((byte)6);
            WriteTransform(w, transform);
        });
        Emit(w =>
        {
            w.Write((byte)15);
            WritePath(w, path);
        });
        Emit(w => w.Write((byte)7));
    }

    public void PopClip() => Emit(w => w.Write((byte)5));

    public void PushLayer(double opacity, LayerBlend blend)
        => Emit(w => WriteLayer(w, opacity, blend));

    public void PopLayer() => Emit(w => w.Write((byte)17));

    public void FillRect(Rect rect, Brush brush, Transform transform)
    {
        WritePaint(brush);
        Emit(w =>
        {
            w.Write((byte)6);
            WriteTransform(w, transform);
        });
        Emit(w =>
        {
            w.Write((byte)1);
            WriteRect(w, rect);
        });
        Emit(w => w.Write((byte)7));
    }

    public void FillRoundedRect(Rect rect, double radius, Brush brush, Transform transform)
    {
        WritePaint(brush);
        Emit(w =>
        {
            w.Write((byte)6);
            WriteTransform(w, transform);
        });
        Emit(w =>
        {
            w.Write((byte)2);
            WritePath(w, PathGeometry.RoundedRectangle(rect, radius));
        });
        Emit(w => w.Write((byte)7));
    }

    public void FillEllipse(Rect bounds, Brush brush, Transform transform)
    {
        WritePaint(brush);
        Emit(w =>
        {
            w.Write((byte)6);
            WriteTransform(w, transform);
        });
        Emit(w =>
        {
            w.Write((byte)2);
            WritePath(w, PathGeometry.Ellipse(bounds));
        });
        Emit(w => w.Write((byte)7));
    }

    public void StrokeRect(Rect rect, Brush brush, double width, Transform transform)
    {
        WritePaint(brush);
        Emit(w =>
        {
            w.Write((byte)6);
            WriteTransform(w, transform);
        });
        Emit(w =>
        {
            w.Write((byte)3);
            WritePath(w, PathGeometry.Rectangle(rect));
            w.Write(width);
        });
        Emit(w => w.Write((byte)7));
    }

    public void FillPath(PathGeometry path, Brush brush, Transform transform)
    {
        WritePaint(brush);
        Emit(w =>
        {
            w.Write((byte)14);
            w.Write(path.FillRule == FillRule.EvenOdd ? (byte)1 : (byte)0);
        });
        Emit(w =>
        {
            w.Write((byte)6);
            WriteTransform(w, transform);
        });
        Emit(w =>
        {
            w.Write((byte)2);
            WritePath(w, path);
        });
        Emit(w => w.Write((byte)7));
    }

    public void StrokePath(
        PathGeometry path, Brush brush, double width,
        IReadOnlyList<double>? dashPattern, double dashPhase, Transform transform)
    {
        WritePaint(brush);
        Emit(w =>
        {
            w.Write((byte)6);
            WriteTransform(w, transform);
        });
        Emit(w =>
        {
            if (dashPattern is { Count: > 0 } dashes)
            {
                w.Write((byte)24);
                WritePath(w, path);
                w.Write(width);
                w.Write((uint)dashes.Count);
                w.Write(dashPhase);
                foreach (var dash in dashes) w.Write(dash);
            }
            else
            {
                w.Write((byte)3);
                WritePath(w, path);
                w.Write(width);
            }
        });
        Emit(w => w.Write((byte)7));
    }

    public void DrawGlyphs(
        FontFace font, ShapedBuffer glyphs, Brush brush,
        Transform glyphTransform, double opacity)
    {
        WritePaint(brush);
        Emit(w =>
        {
            w.Write((byte)6);
            WriteTransform(w, glyphTransform);
        });
        var opacityLayer = opacity < 0.999999;
        if (opacityLayer) Emit(w => WriteLayer(w, opacity, LayerBlend.Normal));
        WriteGlyphRun(font, glyphs);
        if (opacityLayer) Emit(w => w.Write((byte)17));
        Emit(w => w.Write((byte)7));
    }

    public void DrawImage(ImageHandle image, Rect destination, Transform placement, double opacity)
    {
        var imageId = GetImageId(image);
        if (_uploadedImages.Add(imageId)) WriteImageUpload(imageId, image);
        Emit(w =>
        {
            w.Write((byte)6);
            WriteTransform(w, placement);
        });
        var imageLayer = opacity < 0.999999;
        if (imageLayer) Emit(w => WriteLayer(w, opacity, LayerBlend.Normal));
        Emit(w =>
        {
            w.Write((byte)21);
            w.Write(imageId);
        });
        Emit(w =>
        {
            w.Write((byte)25);
            WriteRect(w, new Rect(0, 0, image.Width, image.Height));
        });
        if (imageLayer) Emit(w => w.Write((byte)17));
        Emit(w => w.Write((byte)7));
    }

    public void DropShadow(
        Rect rect, double cornerRadius, double blurRadius,
        Point offset, Color color, Transform transform)
    {
        Emit(w =>
        {
            w.Write((byte)6);
            WriteTransform(w, transform);
        });
        Emit(w =>
        {
            w.Write((byte)23);
            WriteRect(w, rect);
            w.Write(cornerRadius);
            w.Write(blurRadius);
            w.Write(offset.X);
            w.Write(offset.Y);
            WriteColor(w, color);
        });
        Emit(w => w.Write((byte)7));
    }

    public void Unknown(DrawCommand command) => throw new UnsupportedCommandException();

    // ---- VWGP emit helpers ----------------------------------------------

    private void Emit(Action<BinaryWriter> write)
    {
        write(_writer);
        _count++;
    }

    private void WritePaint(Brush brush)
    {
        switch (brush)
        {
            case SolidColorBrush solid:
                Emit(w =>
                {
                    w.Write((byte)22);
                    WriteColor(w, solid.Color);
                });
                return;
            case LinearGradient linear:
                Emit(w =>
                {
                    w.Write((byte)9);
                    w.Write(linear.Start.X);
                    w.Write(linear.Start.Y);
                    w.Write(linear.End.X);
                    w.Write(linear.End.Y);
                    w.Write(ExtendCode(linear.Extend));
                    WriteStops(w, linear.Stops);
                });
                return;
            case RadialGradient radial:
                Emit(w =>
                {
                    w.Write((byte)10);
                    w.Write(radial.Center.X);
                    w.Write(radial.Center.Y);
                    w.Write((float)radial.Radius);
                    w.Write(ExtendCode(radial.Extend));
                    WriteStops(w, radial.Stops);
                });
                return;
            case SweepGradient sweep:
                Emit(w =>
                {
                    w.Write((byte)11);
                    w.Write(sweep.Center.X);
                    w.Write(sweep.Center.Y);
                    w.Write((float)sweep.StartAngle);
                    w.Write((float)sweep.EndAngle);
                    w.Write(ExtendCode(sweep.Extend));
                    WriteStops(w, sweep.Stops);
                });
                return;
            default:
                throw new UnsupportedCommandException();
        }
    }

    private void WriteGlyphRun(FontFace font, ShapedBuffer command)
    {
        var fontId = GetFontId(font);
        if (_uploadedFonts.Add(fontId))
        {
            Emit(w =>
            {
                w.Write((byte)18);
                w.Write(fontId);
                w.Write((uint)Math.Max(font.FaceIndex, 0));
                var data = font.Data.Span;
                w.Write((uint)data.Length);
                w.Write(data);
            });
        }
        Emit(w =>
        {
            w.Write((byte)19);
            w.Write(fontId);
            w.Write((float)command.FontSize);
            var positioned = ScenePrimitives.PositionGlyphs(command);
            w.Write((uint)positioned.Length);
            foreach (var glyph in positioned)
            {
                w.Write(glyph.GlyphId);
                w.Write(glyph.X);
                w.Write(glyph.Y);
            }
        });
    }

    private void WriteImageUpload(uint textureId, ImageHandle image)
    {
        Emit(w =>
        {
            w.Write((byte)20);
            w.Write(textureId);
            w.Write((uint)image.Width);
            w.Write((uint)image.Height);
            var premul = ScenePrimitives.PremultiplyAlpha(image);
            w.Write((uint)premul.Length);
            w.Write(premul);
        });
    }

    private uint GetFontId(FontFace font)
    {
        if (_fontIds.TryGetValue(font, out var id)) return id;
        id = _nextFontId++;
        _fontIds[font] = id;
        return id;
    }

    private uint GetImageId(ImageHandle image)
    {
        if (_imageIds.TryGetValue(image, out var id)) return id;
        id = _nextImageId++;
        _imageIds[image] = id;
        return id;
    }

    private static void WriteColor(BinaryWriter writer, Color color)
    {
        writer.Write(color.R / 255f);
        writer.Write(color.G / 255f);
        writer.Write(color.B / 255f);
        writer.Write(color.A / 255f);
    }

    private static void WriteStops(BinaryWriter writer, IReadOnlyList<GradientStop> stops)
    {
        writer.Write((uint)stops.Count);
        foreach (var stop in stops)
        {
            writer.Write((float)stop.Offset);
            WriteColor(writer, stop.Color);
        }
    }

    private static byte ExtendCode(GradientExtend extend) => extend switch
    {
        GradientExtend.Repeat => 1,
        GradientExtend.Reflect => 2,
        _ => 0,
    };

    private static void WriteLayer(BinaryWriter writer, double opacity, LayerBlend blend)
    {
        writer.Write((byte)16);
        writer.Write((float)Math.Clamp(opacity, 0, 1));
        writer.Write(BlendCode(blend));
    }

    private static byte BlendCode(LayerBlend blend) => blend switch
    {
        LayerBlend.Multiply => 1,
        LayerBlend.Screen => 2,
        LayerBlend.Overlay => 3,
        LayerBlend.Darken => 4,
        LayerBlend.Lighten => 5,
        LayerBlend.Difference => 6,
        LayerBlend.Plus => 7,
        _ => 0,
    };

    private static void WriteRect(BinaryWriter writer, Rect rect)
    {
        writer.Write(rect.Left);
        writer.Write(rect.Top);
        writer.Write(rect.Right);
        writer.Write(rect.Bottom);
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
                    // PathSegment stores the end point in X0/Y0 and the control point in X1/Y1.
                    // The VWGP wire format follows BezPath: control first, end second.
                    writer.Write(segment.X1);
                    writer.Write(segment.Y1);
                    writer.Write(segment.X0);
                    writer.Write(segment.Y0);
                    break;
                case PathVerb.CubicTo:
                    // X1/Y1 = first control, X2/Y2 = second control, X0/Y0 = end point.
                    writer.Write(segment.X1);
                    writer.Write(segment.Y1);
                    writer.Write(segment.X2);
                    writer.Write(segment.Y2);
                    writer.Write(segment.X0);
                    writer.Write(segment.Y0);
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
