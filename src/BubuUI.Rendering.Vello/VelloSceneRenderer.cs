// BubuUI DisplayList -> vello-csharp RenderContext translation.
// This is the single translation layer shared by the CPU and surface backends.
using BubuUI.Rendering;
using Vello;
using Vello.Native;
using VRect = Vello.Native.VelloRect;

using VColor = Vello.VelloColor;
using VGradient = Vello.Gradient;
using VBrush = Vello.ImageBrush;
using VPixmap = Vello.Pixmap;
using VPath = Vello.PathBuilder;
using VStroke = Vello.StrokeStyle;
using VMix = Vello.MixMode;
using VCompose = Vello.ComposeMode;
using VBlendMode = Vello.BlendMode;
using VExtend = Vello.GradientExtend;
using VFillRule = Vello.FillRule;

namespace BubuUI.Rendering.Vello;

/// <summary>
/// Executes a <see cref="DisplayList"/> directly into a vello-csharp
/// <see cref="RenderContext"/>. Owns native font/image caches, so it is disposable.
/// </summary>
public sealed class VelloSceneRenderer : IDisposable
{
    private readonly Dictionary<FontFace, FontData> _fonts = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ImageHandle, CachedImage> _images = new(ReferenceEqualityComparer.Instance);

    private sealed class CachedImage(VBrush brush, VPixmap pixmap) : IDisposable
    {
        public VBrush Brush { get; } = brush;
        public void Dispose() { Brush.Dispose(); pixmap.Dispose(); }
    }

    /// <summary>
    /// Applies a brush as the current paint. Returns a gradient that must be
    /// disposed after the draw call (null for solid/image brushes).
    /// </summary>
    private static VGradient? ApplyPaint(IDrawTarget ctx, Brush brush)
    {
        switch (brush)
        {
            case SolidColorBrush solid:
                ctx.SetPaint(ToColor(solid.Color));
                return null;
            case LinearGradient linear:
            {
                var g = VGradient.Linear(linear.Start.X, linear.Start.Y, linear.End.X, linear.End.Y, ToExtend(linear.Extend));
                AddStops(g, linear.Stops);
                ctx.SetPaint(g);
                return g;
            }
            case RadialGradient radial:
            {
                var g = VGradient.Radial(new VelloPoint(radial.Center.X, radial.Center.Y), radial.Radius, ToExtend(radial.Extend));
                AddStops(g, radial.Stops);
                ctx.SetPaint(g);
                return g;
            }
            case SweepGradient sweep:
            {
                var g = VGradient.Sweep(new VelloPoint(sweep.Center.X, sweep.Center.Y), sweep.StartAngle, sweep.EndAngle, ToExtend(sweep.Extend));
                AddStops(g, sweep.Stops);
                ctx.SetPaint(g);
                return g;
            }
            default:
                throw new NotSupportedException($"unsupported brush: {brush.GetType().Name}");
        }
    }

    /// <summary>CPU entry point retained for offscreen backends.</summary>
    public void Render(DisplayList list, RenderContext ctx, Size targetSize)
    {
        using var target = new CpuDrawTarget(ctx);
        Render(list, target, targetSize);
    }

    /// <summary>Headless GPU entry point: translate into a vello_gpu scene.</summary>
    public void Render(DisplayList list, GpuScene scene, Size targetSize)
    {
        using var target = new GpuDrawTarget(scene, 0);
        Render(list, target, targetSize);
    }

    /// <summary>Translate the display list into either a CPU or GPU drawing target.</summary>
    internal void Render(DisplayList list, IDrawTarget ctx, Size targetSize)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(ctx);
        ctx.Reset();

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
                    ApplyTransform(ctx, transform);
                    ctx.PushClipRect(ToRect(clip.Rect));
                    ctx.ResetTransform();
                    break;
                case PushClipPath clipPath:
                    ApplyTransform(ctx, transform);
                    using (var p = ToPath(clipPath.Path)) ctx.PushClipPath(p);
                    ctx.ResetTransform();
                    break;
                case PopClip:
                    ctx.PopClip();
                    break;

                case PushLayer layer:
                    ctx.PushLayer(
                        blendMode: ToBlendMode(layer.Blend),
                        opacity: (float)Math.Clamp(layer.Opacity, 0, 1));
                    break;
                case PopLayer:
                    ctx.PopLayer();
                    break;

                case FillRect fill:
                    ApplyTransform(ctx, transform);
                    using (var g = ApplyPaint(ctx, fill.Brush))
                        ctx.FillRect(ToRect(fill.Rect));
                    ctx.ResetTransform();
                    break;
                case FillRoundedRect fill:
                    ApplyTransform(ctx, transform);
                    using (var path = RoundedRectPath(fill.Rect, fill.Radius))
                    using (var g = ApplyPaint(ctx, fill.Brush))
                        ctx.FillPath(path);
                    ctx.ResetTransform();
                    break;
                case FillEllipse fill:
                    ApplyTransform(ctx, transform);
                    using (var path = EllipsePath(fill.Bounds))
                    using (var g = ApplyPaint(ctx, fill.Brush))
                        ctx.FillPath(path);
                    ctx.ResetTransform();
                    break;
                case StrokeRect stroke:
                    ApplyTransform(ctx, transform);
                    using (var g = ApplyPaint(ctx, stroke.Brush))
                    {
                        ctx.SetStroke(new VStroke(stroke.Width));
                        ctx.StrokeRect(ToRect(stroke.Rect));
                    }
                    ctx.ResetTransform();
                    break;
                case FillPath fill:
                    ApplyTransform(ctx, transform);
                    using (var path = ToPath(fill.Path))
                    using (var g = ApplyPaint(ctx, fill.Brush))
                    {
                        SetFillRule(ctx, fill.Path.FillRule);
                        ctx.FillPath(path);
                    }
                    ctx.ResetTransform();
                    break;
                case StrokePath stroke:
                    ApplyTransform(ctx, transform);
                    using (var path = ToPath(stroke.Path))
                    using (var g = ApplyPaint(ctx, stroke.Brush))
                    {
                        ctx.SetStroke(ToStrokeStyle(stroke));
                        ctx.StrokePath(path);
                    }
                    ctx.ResetTransform();
                    break;

                case DrawGlyphs glyphs:
                    DrawGlyphs(ctx, glyphs, transform);
                    break;

                case DrawImage image:
                    DrawImage(ctx, image, transform);
                    break;

                case DropShadow shadow:
                    ApplyTransform(ctx, transform);
                    ctx.SetPaint(ToColor(shadow.Color));
                    ctx.FillBlurredRoundedRect(
                        new VRect(
                            shadow.Rect.X + shadow.Offset.X,
                            shadow.Rect.Y + shadow.Offset.Y,
                            shadow.Rect.X + shadow.Offset.X + shadow.Rect.Width,
                            shadow.Rect.Y + shadow.Offset.Y + shadow.Rect.Height),
                        (float)shadow.CornerRadius,
                        // vello_cpu truncates its Gaussian at 2.5 sigma; scale sigma
                        // so CSS blur-radius keeps the intended visible falloff.
                        (float)(Math.Max(shadow.BlurRadius, 0) * 0.6875));
                    ctx.ResetTransform();
                    break;
            }
        }
        ctx.ResetTransform();
    }

    private void DrawGlyphs(IDrawTarget ctx, DrawGlyphs command, Transform transform)
    {
        if (command.Glyphs.Glyphs.Count == 0) return;
        var font = GetFont(command.Font);

        var glyphs = new global::Vello.Glyph[command.Glyphs.Glyphs.Count];
        double penX = 0;
        for (var i = 0; i < glyphs.Length; i++)
        {
            var g = command.Glyphs.Glyphs[i];
            glyphs[i] = new global::Vello.Glyph(g.GlyphId, (float)(penX + g.XOffset), (float)-g.YOffset);
            penX += g.XAdvance;
        }

        var glyphOrigin = Transform.Translation(command.Origin.X, command.Origin.Y);
        if (command.Transform is { } local) glyphOrigin *= local;
        glyphOrigin *= transform;

        using var g2 = ApplyPaint(ctx, command.Brush);
        ctx.FillGlyphs(font, (float)command.Glyphs.FontSize, glyphs, ToAffine(glyphOrigin));
    }

    private void DrawImage(IDrawTarget ctx, DrawImage command, Transform transform)
    {
        var cache = GetImage(command.Image);
        var scale = Transform.Scale(
            command.Destination.Width / command.Image.Width,
            command.Destination.Height / command.Image.Height);
        var placement = scale
            * Transform.Translation(command.Destination.X, command.Destination.Y)
            * transform;
        ApplyTransform(ctx, placement);

        if (!ctx.SupportsImages)
            throw new NotSupportedException("GPU target does not support image brushes yet.");
        var alpha = (float)Math.Clamp(command.Opacity, 0, 1);
        ctx.SetPaint(cache.Brush, alpha);
        ctx.FillRect(new VRect(0, 0, command.Image.Width, command.Image.Height));
        cache.Brush.SetAlpha(1f);
        ctx.ResetTransform();
    }

    private FontData GetFont(FontFace face)
    {
        if (_fonts.TryGetValue(face, out var font)) return font;
        font = new FontData(face.Data.Span, (uint)Math.Max(face.FaceIndex, 0));
        _fonts[face] = font;
        return font;
    }

    private CachedImage GetImage(ImageHandle image)
    {
        if (_images.TryGetValue(image, out var cached)) return cached;
        var pixmap = new VPixmap(image.Width, image.Height);
        // BubuUI images are straight-alpha RGBA; vello_cpu pixmaps are premultiplied.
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
        pixmap.WriteData(premul);
        var brush = VBrush.FromPixmap(pixmap);
        cached = new CachedImage(brush, pixmap);
        _images[image] = cached;
        return cached;
    }

    private static void AddStops(VGradient gradient, IReadOnlyList<GradientStop> stops)
    {
        foreach (var s in stops) gradient.AddStop((float)s.Offset, ToColor(s.Color));
    }

    private static VColor ToColor(Color color) => new(color.R, color.G, color.B, color.A);

    private static void ApplyTransform(IDrawTarget ctx, Transform t)
        => ctx.SetTransform(ToAffine(t));

    private static VelloAffine ToAffine(Transform t)
        => new(t.M11, t.M12, t.M21, t.M22, t.M31, t.M32);

    private static VRect ToRect(Rect r)
        => new(r.X, r.Y, r.X + r.Width, r.Y + r.Height);

    private static void SetFillRule(IDrawTarget ctx, FillRule rule)
        => ctx.SetFillRule(rule == FillRule.EvenOdd ? VFillRule.EvenOdd : VFillRule.NonZero);

    private static VBlendMode ToBlendMode(LayerBlend blend)
    {
        if (blend == LayerBlend.Plus) return new VBlendMode(VMix.Normal, VCompose.Plus);
        var mix = blend switch
        {
            LayerBlend.Multiply => VMix.Multiply,
            LayerBlend.Screen => VMix.Screen,
            LayerBlend.Overlay => VMix.Overlay,
            LayerBlend.Darken => VMix.Darken,
            LayerBlend.Lighten => VMix.Lighten,
            LayerBlend.Difference => VMix.Difference,
            _ => VMix.Normal,
        };
        return new VBlendMode(mix, VCompose.SrcOver);
    }

    private static VStroke ToStrokeStyle(StrokePath stroke)
    {
        var style = new VStroke(stroke.Width);
        if (stroke.DashPattern is { Count: > 0 } pattern)
            style = style with { Dashes = pattern.ToArray(), DashOffset = stroke.DashPhase };
        return style;
    }

    private static VPath RectPath(Rect r) => new VPath()
        .MoveTo(r.X, r.Y).LineTo(r.X + r.Width, r.Y)
        .LineTo(r.X + r.Width, r.Y + r.Height).LineTo(r.X, r.Y + r.Height).Close();

    private static VPath RoundedRectPath(Rect r, double radius)
    {
        var rad = Math.Min(Math.Max(radius, 0), Math.Min(r.Width, r.Height) / 2);
        var p = new VPath();
        p.MoveTo(r.X + rad, r.Y);
        p.LineTo(r.X + r.Width - rad, r.Y);
        p.QuadTo(r.X + r.Width, r.Y, r.X + r.Width, r.Y + rad);
        p.LineTo(r.X + r.Width, r.Y + r.Height - rad);
        p.QuadTo(r.X + r.Width, r.Y + r.Height, r.X + r.Width - rad, r.Y + r.Height);
        p.LineTo(r.X + rad, r.Y + r.Height);
        p.QuadTo(r.X, r.Y + r.Height, r.X, r.Y + r.Height - rad);
        p.LineTo(r.X, r.Y + rad);
        p.QuadTo(r.X, r.Y, r.X + rad, r.Y);
        p.Close();
        return p;
    }

    private static VPath EllipsePath(Rect b)
    {
        var cx = b.X + b.Width / 2;
        var cy = b.Y + b.Height / 2;
        var rx = b.Width / 2;
        var ry = b.Height / 2;
        const double k = 0.5522847498307936;
        var p = new VPath();
        p.MoveTo(cx + rx, cy);
        p.CubicTo(cx + rx, cy + ry * k, cx + rx * k, cy + ry, cx, cy + ry);
        p.CubicTo(cx - rx * k, cy + ry, cx - rx, cy + ry * k, cx - rx, cy);
        p.CubicTo(cx - rx, cy - ry * k, cx - rx * k, cy - ry, cx, cy - ry);
        p.CubicTo(cx + rx * k, cy - ry, cx + rx, cy - ry * k, cx + rx, cy);
        p.Close();
        return p;
    }

    private static VPath ToPath(PathGeometry geometry)
    {
        var builder = new VPath();
        foreach (var segment in geometry.Segments)
        {
            switch (segment.Verb)
            {
                case PathVerb.MoveTo: builder.MoveTo(segment.X0, segment.Y0); break;
                case PathVerb.LineTo: builder.LineTo(segment.X0, segment.Y0); break;
                case PathVerb.QuadraticTo: builder.QuadTo(segment.X1, segment.Y1, segment.X0, segment.Y0); break;
                case PathVerb.CubicTo: builder.CubicTo(segment.X1, segment.Y1, segment.X2, segment.Y2, segment.X0, segment.Y0); break;
                case PathVerb.Close: builder.Close(); break;
            }
        }
        return builder;
    }

    private static VExtend ToExtend(GradientExtend extend) => extend switch
    {
        GradientExtend.Repeat => VExtend.Repeat,
        GradientExtend.Reflect => VExtend.Reflect,
        _ => VExtend.Pad,
    };

    public void Dispose()
    {
        foreach (var font in _fonts.Values) font.Dispose();
        _fonts.Clear();
        foreach (var image in _images.Values) image.Dispose();
        _images.Clear();
    }
}
