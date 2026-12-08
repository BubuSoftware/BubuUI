// BubuUI DisplayList -> vello-csharp RenderContext translation.
// Traversal is shared with the Web backend via DisplayListWalker; this file
// only owns the vello-specific emit step.
using BubuUI.Rendering;
using BubuUI.Text;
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
/// Executes a <see cref="DisplayList"/> into a vello-csharp draw target.
/// Owns native font/image caches, so it is disposable. The display-list walk
/// (transform stack, command dispatch, glyph/image placement) is shared with
/// the Web backend; only vello-specific conversions live here.
/// </summary>
public sealed class VelloSceneRenderer : IDisposable, ISceneSink
{
    private readonly Dictionary<FontFace, FontData> _fonts = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ImageHandle, CachedImage> _images = new(ReferenceEqualityComparer.Instance);
    private IDrawTarget? _ctx;

    private sealed class CachedImage(VBrush brush, VPixmap pixmap) : IDisposable
    {
        public VBrush Brush { get; } = brush;
        public void Dispose() { Brush.Dispose(); pixmap.Dispose(); }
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
        _ctx = ctx;
        try
        {
            DisplayListWalker.Walk(list, this);
        }
        finally
        {
            _ctx = null;
        }
    }

    private IDrawTarget Target => _ctx ?? throw new InvalidOperationException("No active draw target.");

    // ---- ISceneSink -----------------------------------------------------

    public void Begin() => Target.Reset();

    public void End() => Target.ResetTransform();

    public void PushTransform(Transform transform) { /* accumulated by the walker */ }
    public void PopTransform() { /* accumulated by the walker */ }

    public void PushClipRect(Rect rect, Transform transform)
    {
        var ctx = Target;
        ApplyTransform(ctx, transform);
        ctx.PushClipRect(ToRect(rect));
        ctx.ResetTransform();
    }

    public void PushClipPath(PathGeometry path, Transform transform)
    {
        var ctx = Target;
        ApplyTransform(ctx, transform);
        using (var p = ToPath(path)) ctx.PushClipPath(p);
        ctx.ResetTransform();
    }

    public void PopClip() => Target.PopClip();

    public void PushLayer(double opacity, LayerBlend blend)
        => Target.PushLayer(
            blendMode: ToBlendMode(blend),
            opacity: (float)Math.Clamp(opacity, 0, 1));

    public void PopLayer() => Target.PopLayer();

    public void FillRect(Rect rect, Brush brush, Transform transform)
    {
        var ctx = Target;
        ApplyTransform(ctx, transform);
        using (var g = ApplyPaint(ctx, brush))
            ctx.FillRect(ToRect(rect));
        ctx.ResetTransform();
    }

    public void FillRoundedRect(Rect rect, double radius, Brush brush, Transform transform)
    {
        var ctx = Target;
        ApplyTransform(ctx, transform);
        using (var path = RoundedRectPath(rect, radius))
        using (var g = ApplyPaint(ctx, brush))
            ctx.FillPath(path);
        ctx.ResetTransform();
    }

    public void FillEllipse(Rect bounds, Brush brush, Transform transform)
    {
        var ctx = Target;
        ApplyTransform(ctx, transform);
        using (var path = EllipsePath(bounds))
        using (var g = ApplyPaint(ctx, brush))
            ctx.FillPath(path);
        ctx.ResetTransform();
    }

    public void StrokeRect(Rect rect, Brush brush, double width, Transform transform)
    {
        var ctx = Target;
        ApplyTransform(ctx, transform);
        using (var g = ApplyPaint(ctx, brush))
        {
            ctx.SetStroke(new VStroke(width));
            ctx.StrokeRect(ToRect(rect));
        }
        ctx.ResetTransform();
    }

    public void FillPath(PathGeometry path, Brush brush, Transform transform)
    {
        var ctx = Target;
        ApplyTransform(ctx, transform);
        using (var p = ToPath(path))
        using (var g = ApplyPaint(ctx, brush))
        {
            SetFillRule(ctx, path.FillRule);
            ctx.FillPath(p);
        }
        ctx.ResetTransform();
    }

    public void StrokePath(
        PathGeometry path, Brush brush, double width,
        IReadOnlyList<double>? dashPattern, double dashPhase, Transform transform)
    {
        var ctx = Target;
        ApplyTransform(ctx, transform);
        using (var p = ToPath(path))
        using (var g = ApplyPaint(ctx, brush))
        {
            ctx.SetStroke(ToStrokeStyle(width, dashPattern, dashPhase));
            ctx.StrokePath(p);
        }
        ctx.ResetTransform();
    }

    // Mirrors the pre-refactor vello behavior: glyph-run Opacity was not
    // applied by this backend (the Web sink applies it as a layer). Kept as-is
    // to avoid a silent visual change in a structural refactor.
    public void DrawGlyphs(
        FontFace font, ShapedBuffer glyphs, Brush brush,
        Transform glyphTransform, double opacity)
    {
        var ctx = Target;
        var fontData = GetFont(font);
        var positioned = ScenePrimitives.PositionGlyphs(glyphs);
        var velloGlyphs = new global::Vello.Glyph[positioned.Length];
        for (var i = 0; i < positioned.Length; i++)
            velloGlyphs[i] = new global::Vello.Glyph(positioned[i].GlyphId, positioned[i].X, positioned[i].Y);

        using var g = ApplyPaint(ctx, brush);
        ctx.FillGlyphs(fontData, (float)glyphs.FontSize, velloGlyphs, ToAffine(glyphTransform));
    }

    public void DrawImage(ImageHandle image, Rect destination, Transform placement, double opacity)
    {
        var ctx = Target;
        var cache = GetImage(image);
        ApplyTransform(ctx, placement);

        if (!ctx.SupportsImages)
            throw new NotSupportedException("GPU target does not support image brushes yet.");
        var alpha = (float)Math.Clamp(opacity, 0, 1);
        ctx.SetPaint(cache.Brush, alpha);
        ctx.FillRect(new VRect(0, 0, image.Width, image.Height));
        cache.Brush.SetAlpha(1f);
        ctx.ResetTransform();
    }

    public void DropShadow(
        Rect rect, double cornerRadius, double blurRadius,
        Point offset, Color color, Transform transform)
    {
        var ctx = Target;
        ApplyTransform(ctx, transform);
        ctx.SetPaint(ToColor(color));
        ctx.FillBlurredRoundedRect(
            new VRect(
                rect.X + offset.X,
                rect.Y + offset.Y,
                rect.X + offset.X + rect.Width,
                rect.Y + offset.Y + rect.Height),
            (float)cornerRadius,
            // vello_cpu truncates its Gaussian at 2.5 sigma; scale sigma
            // so CSS blur-radius keeps the intended visible falloff.
            (float)(Math.Max(blurRadius, 0) * 0.6875));
        ctx.ResetTransform();
    }

    public void Unknown(DrawCommand command) { /* permissive: match previous behavior */ }

    // ---- vello-specific helpers -----------------------------------------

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
        pixmap.WriteData(ScenePrimitives.PremultiplyAlpha(image));
        var brush = VBrush.FromPixmap(pixmap);
        cached = new CachedImage(brush, pixmap);
        _images[image] = cached;
        return cached;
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

    private static VStroke ToStrokeStyle(double width, IReadOnlyList<double>? dashPattern, double dashPhase)
    {
        var style = new VStroke(width);
        if (dashPattern is { Count: > 0 } pattern)
            style = style with { Dashes = pattern.ToArray(), DashOffset = dashPhase };
        return style;
    }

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
