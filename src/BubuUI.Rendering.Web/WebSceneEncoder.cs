using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BubuUI.Rendering.Web;

/// <summary>
/// Encodes a BubuUI <see cref="DisplayList"/> into the byte protocol consumed by
/// the vello_webgpu WASM bridge (native/vello_webgpu/src/lib.rs).
///
/// Version 2 covers solid/gradient brushes, paths, glyph runs, images, clips,
/// layers, dashed strokes and BubuUI drop shadows. An instance keeps stable
/// resource ids so font/image payloads are only sent to the browser once.
/// </summary>
public sealed class WebSceneEncoder
{
    private const uint Magic = 0x5057_4756; // "VWGP"
    private const ushort Version = 2;

    private readonly Dictionary<FontFace, uint> _fontIds = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ImageHandle, uint> _imageIds = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<uint> _uploadedFonts = new();
    private readonly HashSet<uint> _uploadedImages = new();
    private uint _nextFontId = 1;
    private uint _nextImageId = 1;
    private int _count;

    public bool TryEncode(DisplayList list, out byte[] bytes)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(Magic);
        writer.Write(Version);
        var countOffset = stream.Position;
        writer.Write(0u);

        _count = 0;
        var transform = Transform.Identity;
        var stack = new Stack<Transform>();

        foreach (var command in list.Commands)
        {
            switch (command)
            {
                case PushTransform push:
                    stack.Push(transform);
                    transform = push.Transform * transform;
                    break;
                case PopTransform:
                    transform = stack.Count > 0 ? stack.Pop() : Transform.Identity;
                    break;

                case PushClip clip:
                    Emit(writer, w =>
                    {
                        w.Write((byte)6);
                        WriteTransform(w, transform);
                    });
                    Emit(writer, w =>
                    {
                        w.Write((byte)4);
                        WriteRect(w, clip.Rect);
                    });
                    Emit(writer, w => w.Write((byte)7));
                    break;
                case PushClipPath clipPath:
                    Emit(writer, w =>
                    {
                        w.Write((byte)6);
                        WriteTransform(w, transform);
                    });
                    Emit(writer, w =>
                    {
                        w.Write((byte)15);
                        WritePath(w, clipPath.Path);
                    });
                    Emit(writer, w => w.Write((byte)7));
                    break;
                case PopClip:
                    Emit(writer, w => w.Write((byte)5));
                    break;

                case PushLayer layer:
                    Emit(writer, w =>
                    {
                        w.Write((byte)16);
                        w.Write((float)Math.Clamp(layer.Opacity, 0, 1));
                        w.Write(BlendCode(layer.Blend));
                    });
                    break;
                case PopLayer:
                    Emit(writer, w => w.Write((byte)17));
                    break;

                case FillRect fill:
                    if (!WritePaint(writer, fill.Brush)) return Fail(out bytes);
                    Emit(writer, w =>
                    {
                        w.Write((byte)6);
                        WriteTransform(w, transform);
                    });
                    Emit(writer, w =>
                    {
                        w.Write((byte)1);
                        WriteRect(w, fill.Rect);
                    });
                    Emit(writer, w => w.Write((byte)7));
                    break;
                case FillRoundedRect rounded:
                    if (!WritePaint(writer, rounded.Brush)) return Fail(out bytes);
                    Emit(writer, w =>
                    {
                        w.Write((byte)6);
                        WriteTransform(w, transform);
                    });
                    Emit(writer, w =>
                    {
                        w.Write((byte)2);
                        WritePath(w, PathGeometry.RoundedRectangle(rounded.Rect, rounded.Radius));
                    });
                    Emit(writer, w => w.Write((byte)7));
                    break;
                case FillEllipse ellipse:
                    if (!WritePaint(writer, ellipse.Brush)) return Fail(out bytes);
                    Emit(writer, w =>
                    {
                        w.Write((byte)6);
                        WriteTransform(w, transform);
                    });
                    Emit(writer, w =>
                    {
                        w.Write((byte)2);
                        WritePath(w, PathGeometry.Ellipse(ellipse.Bounds));
                    });
                    Emit(writer, w => w.Write((byte)7));
                    break;
                case StrokeRect strokeRect:
                    if (!WritePaint(writer, strokeRect.Brush)) return Fail(out bytes);
                    Emit(writer, w =>
                    {
                        w.Write((byte)6);
                        WriteTransform(w, transform);
                    });
                    Emit(writer, w =>
                    {
                        w.Write((byte)3);
                        WritePath(w, PathGeometry.Rectangle(strokeRect.Rect));
                        w.Write(strokeRect.Width);
                    });
                    Emit(writer, w => w.Write((byte)7));
                    break;
                case FillPath fillPath:
                    if (!WritePaint(writer, fillPath.Brush)) return Fail(out bytes);
                    Emit(writer, w =>
                    {
                        w.Write((byte)14);
                        w.Write(fillPath.Path.FillRule == FillRule.EvenOdd ? (byte)1 : (byte)0);
                    });
                    Emit(writer, w =>
                    {
                        w.Write((byte)6);
                        WriteTransform(w, transform);
                    });
                    Emit(writer, w =>
                    {
                        w.Write((byte)2);
                        WritePath(w, fillPath.Path);
                    });
                    Emit(writer, w => w.Write((byte)7));
                    break;
                case StrokePath strokePath:
                    if (!WritePaint(writer, strokePath.Brush)) return Fail(out bytes);
                    Emit(writer, w =>
                    {
                        w.Write((byte)6);
                        WriteTransform(w, transform);
                    });
                    Emit(writer, w =>
                    {
                        var dashes = strokePath.DashPattern;
                        if (dashes is { Count: > 0 })
                        {
                            w.Write((byte)24);
                            WritePath(w, strokePath.Path);
                            w.Write(strokePath.Width);
                            w.Write((uint)dashes.Count);
                            w.Write(strokePath.DashPhase);
                            foreach (var dash in dashes) w.Write(dash);
                        }
                        else
                        {
                            w.Write((byte)3);
                            WritePath(w, strokePath.Path);
                            w.Write(strokePath.Width);
                        }
                    });
                    Emit(writer, w => w.Write((byte)7));
                    break;

                case DrawGlyphs glyphs:
                    if (!WritePaint(writer, glyphs.Brush)) return Fail(out bytes);
                    if (glyphs.Glyphs.Glyphs.Count == 0) break;
                    var glyphTransform = Transform.Translation(glyphs.Origin.X, glyphs.Origin.Y);
                    if (glyphs.Transform is { } local) glyphTransform *= local;
                    glyphTransform *= transform;
                    Emit(writer, w =>
                    {
                        w.Write((byte)6);
                        WriteTransform(w, glyphTransform);
                    });
                    var opacityLayer = glyphs.Opacity < 0.999999;
                    if (opacityLayer) Emit(writer, w => WriteLayer(w, glyphs.Opacity, LayerBlend.Normal));
                    WriteGlyphRun(writer, glyphs);
                    if (opacityLayer) Emit(writer, w => w.Write((byte)17));
                    Emit(writer, w => w.Write((byte)7));
                    break;

                case DrawImage image:
                    var imageId = GetImageId(image.Image);
                    if (_uploadedImages.Add(imageId)) WriteImageUpload(writer, imageId, image.Image);
                    var placement = Transform.Scale(
                                        image.Destination.Width / image.Image.Width,
                                        image.Destination.Height / image.Image.Height)
                                    * Transform.Translation(image.Destination.X, image.Destination.Y)
                                    * transform;
                    Emit(writer, w =>
                    {
                        w.Write((byte)6);
                        WriteTransform(w, placement);
                    });
                    var imageLayer = image.Opacity < 0.999999;
                    if (imageLayer) Emit(writer, w => WriteLayer(w, image.Opacity, LayerBlend.Normal));
                    Emit(writer, w =>
                    {
                        w.Write((byte)21);
                        w.Write(imageId);
                    });
                    Emit(writer, w =>
                    {
                        w.Write((byte)25);
                        WriteRect(w, new Rect(0, 0, image.Image.Width, image.Image.Height));
                    });
                    if (imageLayer) Emit(writer, w => w.Write((byte)17));
                    Emit(writer, w => w.Write((byte)7));
                    break;

                case DropShadow shadow:
                    Emit(writer, w =>
                    {
                        w.Write((byte)6);
                        WriteTransform(w, transform);
                    });
                    Emit(writer, w =>
                    {
                        w.Write((byte)23);
                        WriteRect(w, shadow.Rect);
                        w.Write(shadow.CornerRadius);
                        w.Write(shadow.BlurRadius);
                        w.Write(shadow.Offset.X);
                        w.Write(shadow.Offset.Y);
                        WriteColor(w, shadow.Color);
                    });
                    Emit(writer, w => w.Write((byte)7));
                    break;

                default:
                    return Fail(out bytes);
            }
        }

        writer.Flush();
        var buffer = stream.ToArray();
        Array.Copy(BitConverter.GetBytes((uint)_count), 0, buffer, countOffset, 4);
        bytes = buffer;
        return true;
    }

    private static bool Fail(out byte[] bytes)
    {
        bytes = [];
        return false;
    }

    private void Emit(BinaryWriter writer, Action<BinaryWriter> write)
    {
        write(writer);
        _count++;
    }

    private bool WritePaint(BinaryWriter writer, Brush brush)
    {
        switch (brush)
        {
            case SolidColorBrush solid:
                Emit(writer, w =>
                {
                    w.Write((byte)22);
                    WriteColor(w, solid.Color);
                });
                return true;
            case LinearGradient linear:
                Emit(writer, w =>
                {
                    w.Write((byte)9);
                    w.Write(linear.Start.X);
                    w.Write(linear.Start.Y);
                    w.Write(linear.End.X);
                    w.Write(linear.End.Y);
                    w.Write(ExtendCode(linear.Extend));
                    WriteStops(w, linear.Stops);
                });
                return true;
            case RadialGradient radial:
                Emit(writer, w =>
                {
                    w.Write((byte)10);
                    w.Write(radial.Center.X);
                    w.Write(radial.Center.Y);
                    w.Write((float)radial.Radius);
                    w.Write(ExtendCode(radial.Extend));
                    WriteStops(w, radial.Stops);
                });
                return true;
            case SweepGradient sweep:
                Emit(writer, w =>
                {
                    w.Write((byte)11);
                    w.Write(sweep.Center.X);
                    w.Write(sweep.Center.Y);
                    w.Write((float)sweep.StartAngle);
                    w.Write((float)sweep.EndAngle);
                    w.Write(ExtendCode(sweep.Extend));
                    WriteStops(w, sweep.Stops);
                });
                return true;
            default:
                return false;
        }
    }

    private void WriteGlyphRun(BinaryWriter writer, DrawGlyphs command)
    {
        var fontId = GetFontId(command.Font);
        if (_uploadedFonts.Add(fontId))
        {
            Emit(writer, w =>
            {
                w.Write((byte)18);
                w.Write(fontId);
                w.Write((uint)Math.Max(command.Font.FaceIndex, 0));
                var data = command.Font.Data.Span;
                w.Write((uint)data.Length);
                w.Write(data);
            });
        }
        Emit(writer, w =>
        {
            w.Write((byte)19);
            w.Write(fontId);
            w.Write((float)command.Glyphs.FontSize);
            w.Write((uint)command.Glyphs.Glyphs.Count);
            double penX = 0;
            foreach (var glyph in command.Glyphs.Glyphs)
            {
                w.Write((uint)glyph.GlyphId);
                w.Write((float)(penX + glyph.XOffset));
                w.Write((float)-glyph.YOffset);
                penX += glyph.XAdvance;
            }
        });
    }

    private void WriteImageUpload(BinaryWriter writer, uint textureId, ImageHandle image)
    {
        Emit(writer, w =>
        {
            w.Write((byte)20);
            w.Write(textureId);
            w.Write((uint)image.Width);
            w.Write((uint)image.Height);
            var src = image.Pixels.Span;
            var premul = new byte[image.Width * image.Height * 4];
            for (var i = 0; i < premul.Length; i += 4)
            {
                var a = src[i + 3];
                premul[i] = (byte)(src[i] * a / 255);
                premul[i + 1] = (byte)(src[i + 1] * a / 255);
                premul[i + 2] = (byte)(src[i + 2] * a / 255);
                premul[i + 3] = a;
            }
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
