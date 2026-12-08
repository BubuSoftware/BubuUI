using BubuUI.Text;

namespace BubuUI.Rendering;

/// <summary>
/// The single traversal of a <see cref="DisplayList"/>. Owns the transform
/// stack and the accumulated transform, so every backend sink receives the
/// same world-space values for the same command sequence.
/// </summary>
/// <remarks>
/// This is the "Vello 之上" unified layer: element tree → painter → DisplayList
/// is shared, and from DisplayList to the first backend decision is shared too.
/// Only the final emit step differs per sink.
/// </remarks>
public static class DisplayListWalker
{
    public static void Walk(DisplayList list, ISceneSink sink)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(sink);

        sink.Begin();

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
                    sink.PushClipRect(clip.Rect, transform);
                    break;
                case PushClipPath clipPath:
                    sink.PushClipPath(clipPath.Path, transform);
                    break;
                case PopClip:
                    sink.PopClip();
                    break;

                case PushLayer layer:
                    sink.PushLayer(layer.Opacity, layer.Blend);
                    break;
                case PopLayer:
                    sink.PopLayer();
                    break;

                case FillRect fill:
                    sink.FillRect(fill.Rect, fill.Brush, transform);
                    break;
                case FillRoundedRect rounded:
                    sink.FillRoundedRect(rounded.Rect, rounded.Radius, rounded.Brush, transform);
                    break;
                case FillEllipse ellipse:
                    sink.FillEllipse(ellipse.Bounds, ellipse.Brush, transform);
                    break;
                case StrokeRect strokeRect:
                    sink.StrokeRect(strokeRect.Rect, strokeRect.Brush, strokeRect.Width, transform);
                    break;
                case FillPath fillPath:
                    sink.FillPath(fillPath.Path, fillPath.Brush, transform);
                    break;
                case StrokePath strokePath:
                    sink.StrokePath(
                        strokePath.Path, strokePath.Brush, strokePath.Width,
                        strokePath.DashPattern, strokePath.DashPhase, transform);
                    break;

                case DrawGlyphs glyphs:
                    if (glyphs.Glyphs.Glyphs.Count == 0) break;
                    sink.DrawGlyphs(
                        glyphs.Font, glyphs.Glyphs, glyphs.Brush,
                        GlyphTransform(glyphs, transform), glyphs.Opacity);
                    break;

                case DrawImage image:
                    sink.DrawImage(
                        image.Image, image.Destination,
                        ImagePlacement(image, transform), image.Opacity);
                    break;

                case DropShadow shadow:
                    sink.DropShadow(
                        shadow.Rect, shadow.CornerRadius, shadow.BlurRadius,
                        shadow.Offset, shadow.Color, transform);
                    break;

                default:
                    sink.Unknown(command);
                    break;
            }
        }

        sink.End();
    }

    /// <summary>Origin × local transform × world transform, matching both backends' prior math.</summary>
    private static Transform GlyphTransform(DrawGlyphs glyphs, Transform world)
    {
        var result = Transform.Translation(glyphs.Origin.X, glyphs.Origin.Y);
        if (glyphs.Transform is { } local) result *= local;
        return result * world;
    }

    /// <summary>Scale × translation × world, matching both backends' prior math.</summary>
    private static Transform ImagePlacement(DrawImage image, Transform world) =>
        Transform.Scale(
            image.Destination.Width / image.Image.Width,
            image.Destination.Height / image.Image.Height)
        * Transform.Translation(image.Destination.X, image.Destination.Y)
        * world;
}

/// <summary>Backend-neutral helpers for the repeated scalar/geometry math.</summary>
public static class ScenePrimitives
{
    /// <summary>Glyph run positions in font units, with pen advance accumulated.</summary>
    public static PositionedGlyph[] PositionGlyphs(ShapedBuffer glyphs)
    {
        var result = new PositionedGlyph[glyphs.Glyphs.Count];
        double penX = 0;
        for (var i = 0; i < result.Length; i++)
        {
            var g = glyphs.Glyphs[i];
            result[i] = new PositionedGlyph(g.GlyphId, (float)(penX + g.XOffset), (float)-g.YOffset);
            penX += g.XAdvance;
        }
        return result;
    }

    /// <summary>Convert straight-alpha RGBA to premultiplied RGBA (vello pixmap/image convention).</summary>
    public static byte[] PremultiplyAlpha(ImageHandle image)
    {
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
        return premul;
    }
}

/// <summary>A glyph placed at its pen position; shared by all backends.</summary>
public readonly record struct PositionedGlyph(uint GlyphId, float X, float Y);
