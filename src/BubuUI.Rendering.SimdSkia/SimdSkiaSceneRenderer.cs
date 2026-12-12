using System.Runtime.InteropServices;
using BubuUI.Text;
using SkiaSharp;

namespace BubuUI.Rendering.SimdSkia;

/// <summary>
/// Translates a BubuUI <see cref="DisplayList"/> into SimdSkia canvas commands.
/// One instance can be reused; font objects are cached by <see cref="FontFace"/> identity.
/// </summary>
public sealed class SimdSkiaSceneRenderer : IDisposable
{
    private readonly Dictionary<FontFace, SKTypeface> _fonts = new(ReferenceEqualityComparer.Instance);
    private readonly SKAlphaType _alphaType;
    private bool _disposed;

    public SimdSkiaSceneRenderer(bool premultiplied = false)
        => _alphaType = premultiplied ? SKAlphaType.Premul : SKAlphaType.Unpremul;

    public void Render(DisplayList list, RenderTarget target)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(target);

        var info = new SKImageInfo(target.Width, target.Height, SKColorType.Rgba8888, _alphaType);
        var pinned = GCHandle.Alloc(target.Pixels, GCHandleType.Pinned);
        try
        {
            using var surface = SKSurface.Create(info, pinned.AddrOfPinnedObject(), target.Stride)
                ?? throw new InvalidOperationException("SimdSkia could not create a raster surface.");
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            Draw(canvas, list, target.Size);
            surface.Flush();
        }
        finally { pinned.Free(); }
    }

    private void Draw(SKCanvas canvas, DisplayList list, Size targetSize)
    {
        var transform = Transform.Identity;
        var transforms = new Stack<Transform>();

        foreach (var command in list.Commands)
        {
            switch (command)
            {
                case PushTransform push:
                    transforms.Push(transform);
                    transform = push.Transform * transform;
                    break;
                case PopTransform:
                    transform = transforms.Count > 0 ? transforms.Pop() : Transform.Identity;
                    break;

                case PushClip clip:
                    SetMatrix(canvas, transform);
                    canvas.Save();
                    canvas.ClipRect(ToRect(clip.Rect));
                    break;
                case PushClipPath clipPath:
                    SetMatrix(canvas, transform);
                    canvas.Save();
                    using (var path = ToPath(clipPath.Path))
                        canvas.ClipPath(path);
                    break;
                case PopClip:
                    canvas.Restore();
                    break;

                case PushLayer layer:
                    canvas.SetMatrix(SKMatrix.Identity);
                    using (var paint = LayerPaint(layer))
                        canvas.SaveLayer(paint);
                    break;
                case PopLayer:
                    canvas.Restore();
                    break;

                case FillRect fill:
                    SetMatrix(canvas, transform);
                    using (var shader = ToShader(fill.Brush))
                    using (var paint = CreatePaint(fill.Brush, shader, 1, 0, null, false))
                        canvas.DrawRect(ToRect(fill.Rect), paint);
                    break;
                case FillRoundedRect rounded:
                    SetMatrix(canvas, transform);
                    using (var shader = ToShader(rounded.Brush))
                    using (var paint = CreatePaint(rounded.Brush, shader, 1, 0, null, false))
                        canvas.DrawRoundRect(ToRect(rounded.Rect), (float)rounded.Radius, (float)rounded.Radius, paint);
                    break;
                case FillEllipse ellipse:
                    SetMatrix(canvas, transform);
                    using (var shader = ToShader(ellipse.Brush))
                    using (var paint = CreatePaint(ellipse.Brush, shader, 1, 0, null, false))
                        canvas.DrawOval(ToRect(ellipse.Bounds), paint);
                    break;
                case StrokeRect stroke:
                    SetMatrix(canvas, transform);
                    using (var shader = ToShader(stroke.Brush))
                    using (var paint = CreatePaint(stroke.Brush, shader, 1, stroke.Width, null, true))
                        canvas.DrawRect(ToRect(stroke.Rect), paint);
                    break;
                case FillPath fillPath:
                    SetMatrix(canvas, transform);
                    using (var shader = ToShader(fillPath.Brush))
                    using (var paint = CreatePaint(fillPath.Brush, shader, 1, 0, null, false))
                    using (var path = ToPath(fillPath.Path))
                        canvas.DrawPath(path, paint);
                    break;
                case StrokePath strokePath:
                    SetMatrix(canvas, transform);
                    using (var shader = ToShader(strokePath.Brush))
                    using (var effect = ToDash(strokePath.DashPattern, strokePath.DashPhase))
                    using (var paint = CreatePaint(strokePath.Brush, shader, 1, strokePath.Width, effect, true))
                    using (var path = ToPath(strokePath.Path))
                        canvas.DrawPath(path, paint);
                    break;

                case DrawGlyphs glyphs:
                    DrawGlyphs(canvas, glyphs, transform);
                    break;
                case DrawImage image:
                    DrawImage(canvas, image, transform);
                    break;
                case DropShadow shadow:
                    DrawShadow(canvas, shadow, transform);
                    break;
            }
        }
    }

    private void DrawGlyphs(SKCanvas canvas, DrawGlyphs command, Transform transform)
    {
        if (command.Glyphs.Glyphs.Count == 0) return;

        var glyphTransform = Transform.Translation(command.Origin.X, command.Origin.Y);
        if (command.Transform is { } local) glyphTransform *= local;
        glyphTransform *= transform;
        SetMatrix(canvas, glyphTransform);

        var shape = command.Glyphs;
        var ids = new ushort[shape.Glyphs.Count];
        var positions = new SKPoint[shape.Glyphs.Count];
        double penX = 0;
        for (int i = 0; i < ids.Length; i++)
        {
            var glyph = shape.Glyphs[i];
            ids[i] = glyph.GlyphId;
            positions[i] = new SKPoint((float)(penX + glyph.XOffset), (float)-glyph.YOffset);
            penX += glyph.XAdvance;
        }

        var typeface = GetTypeface(command.Font);
        using var font = new SKFont(typeface, (float)shape.FontSize);
        using var builder = new SKTextBlobBuilder();
        builder.AddPositionedRun(ids, font, positions);
        using var blob = builder.Build();
        if (blob is null) return;

        using var shader = ToShader(command.Brush, command.Opacity);
        using var paint = CreatePaint(command.Brush, shader, command.Opacity, 0, null, false);
        canvas.DrawText(blob, 0, 0, paint);
    }

    private static void DrawImage(SKCanvas canvas, DrawImage command, Transform transform)
    {
        var image = command.Image;
        var pinned = GCHandle.Alloc(image.Pixels.ToArray(), GCHandleType.Pinned);
        try
        {
            var info = new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            using var bitmap = new SKBitmap();
            if (!bitmap.InstallPixels(info, pinned.AddrOfPinnedObject(), image.Stride))
                throw new InvalidOperationException("SimdSkia could not wrap an image handle.");
            SetMatrix(canvas, transform);
            using var paint = new SKPaint
            {
                IsAntialias = true,
                Color = WithAlpha(SKColors.White, command.Opacity),
            };
            canvas.DrawBitmap(bitmap, ToRect(command.Destination), paint);
        }
        finally { pinned.Free(); }
    }

    private static void DrawShadow(SKCanvas canvas, DropShadow command, Transform transform)
    {
        SetMatrix(canvas, transform);
        var rect = ToRect(command.Rect);
        rect.Offset((float)command.Offset.X, (float)command.Offset.Y);
        using var path = new SKPath();
        path.AddRoundRect(rect, (float)command.CornerRadius, (float)command.CornerRadius);
        using var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, (float)Math.Max(command.BlurRadius / 2, 0.01));
        using var paint = new SKPaint
        {
            IsAntialias = true,
            Color = ToColor(command.Color),
            MaskFilter = blur,
        };
        canvas.DrawPath(path, paint);
    }

    private SKTypeface GetTypeface(FontFace face)
    {
        if (_fonts.TryGetValue(face, out var typeface)) return typeface;
        using var data = SKData.CreateCopy(face.Data.Span);
        typeface = SKTypeface.FromData(data, face.FaceIndex)
            ?? throw new InvalidOperationException($"SimdSkia could not load font '{face.Name}'.");
        _fonts[face] = typeface;
        return typeface;
    }

    private static void SetMatrix(SKCanvas canvas, Transform transform)
        => canvas.SetMatrix(new SKMatrix(
            transform.M11, transform.M21, transform.M31,
            transform.M12, transform.M22, transform.M32,
            0, 0, 1));

    private static SKPaint LayerPaint(PushLayer layer)
    {
        var alpha = (byte)Math.Clamp(Math.Round(layer.Opacity * 255), 0, 255);
        return new SKPaint
        {
            Color = new SKColor(255, 255, 255, alpha),
            BlendMode = MapBlend(layer.Blend),
            IsAntialias = true,
        };
    }

    private static SKBlendMode MapBlend(LayerBlend blend) => blend switch
    {
        LayerBlend.Multiply => SKBlendMode.Multiply,
        LayerBlend.Screen => SKBlendMode.Screen,
        LayerBlend.Overlay => SKBlendMode.Overlay,
        LayerBlend.Darken => SKBlendMode.Darken,
        LayerBlend.Lighten => SKBlendMode.Lighten,
        LayerBlend.Difference => SKBlendMode.Difference,
        LayerBlend.Plus => SKBlendMode.Plus,
        _ => SKBlendMode.SrcOver,
    };

    private static SKPaint CreatePaint(Brush brush, SKShader? shader, double opacity,
        double strokeWidth, SKPathEffect? effect, bool stroke)
    {
        var paint = new SKPaint
        {
            IsAntialias = true,
            Style = stroke ? SKPaintStyle.Stroke : SKPaintStyle.Fill,
            Shader = shader,
            PathEffect = effect,
        };
        if (stroke)
        {
            paint.StrokeWidth = (float)Math.Max(strokeWidth, 0);
            paint.StrokeCap = SKStrokeCap.Round;
            paint.StrokeJoin = SKStrokeJoin.Round;
        }
        paint.Color = shader is null
            ? WithAlpha(ToColor(Solid(brush)), opacity)
            : WithAlpha(SKColors.White, opacity);
        return paint;
    }

    private static SKShader? ToShader(Brush brush, double opacity = 1)
    {
        switch (brush)
        {
            case SolidColorBrush:
                return null;
            case LinearGradient linear:
            {
                var colors = ToColors(linear.Stops, opacity);
                var positions = ToPositions(linear.Stops);
                return SKShader.CreateLinearGradient(
                    ToPoint(linear.Start), ToPoint(linear.End), colors, positions, MapExtend(linear.Extend));
            }
            case RadialGradient radial:
            {
                var colors = ToColors(radial.Stops, opacity);
                var positions = ToPositions(radial.Stops);
                return SKShader.CreateRadialGradient(
                    ToPoint(radial.Center), (float)radial.Radius, colors, positions, MapExtend(radial.Extend));
            }
            case SweepGradient sweep:
            {
                var colors = ToColors(sweep.Stops, opacity);
                var positions = ToPositions(sweep.Stops);
                return SKShader.CreateSweepGradient(
                    ToPoint(sweep.Center), colors, positions, SKShaderTileMode.Clamp,
                    (float)(sweep.StartAngle * 180 / Math.PI),
                    (float)(sweep.EndAngle * 180 / Math.PI));
            }
            default:
                throw new NotSupportedException($"unsupported brush: {brush.GetType().Name}");
        }
    }

    private static SKColor[] ToColors(IReadOnlyList<GradientStop> stops, double opacity)
    {
        var colors = new SKColor[stops.Count];
        for (int i = 0; i < colors.Length; i++)
            colors[i] = ToColor(stops[i].Color, opacity);
        return colors;
    }

    private static float[] ToPositions(IReadOnlyList<GradientStop> stops)
    {
        var positions = new float[stops.Count];
        for (int i = 0; i < positions.Length; i++)
            positions[i] = (float)stops[i].Offset;
        return positions;
    }

    private static SKShaderTileMode MapExtend(GradientExtend extend) => extend switch
    {
        GradientExtend.Repeat => SKShaderTileMode.Repeat,
        GradientExtend.Reflect => SKShaderTileMode.Mirror,
        _ => SKShaderTileMode.Clamp,
    };

    private static SKPathEffect? ToDash(IReadOnlyList<double>? pattern, double phase)
    {
        if (pattern is not { Count: > 0 }) return null;
        var intervals = new float[pattern.Count];
        for (int i = 0; i < intervals.Length; i++) intervals[i] = (float)pattern[i];
        if (intervals.Length == 1) intervals = [intervals[0], intervals[0]];
        return SKPathEffect.CreateDash(intervals, (float)phase);
    }

    private static SKPath ToPath(PathGeometry geometry)
    {
        var path = new SKPath { FillType = geometry.FillRule == FillRule.EvenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding };
        foreach (var segment in geometry.Segments)
        {
            switch (segment.Verb)
            {
                case PathVerb.MoveTo: path.MoveTo((float)segment.X0, (float)segment.Y0); break;
                case PathVerb.LineTo: path.LineTo((float)segment.X0, (float)segment.Y0); break;
                case PathVerb.QuadraticTo:
                    path.QuadTo((float)segment.X1, (float)segment.Y1, (float)segment.X0, (float)segment.Y0);
                    break;
                case PathVerb.CubicTo:
                    path.CubicTo((float)segment.X1, (float)segment.Y1,
                        (float)segment.X2, (float)segment.Y2, (float)segment.X0, (float)segment.Y0);
                    break;
                case PathVerb.Close: path.Close(); break;
            }
        }
        return path;
    }

    private static Color Solid(Brush brush) => brush is SolidColorBrush solid
        ? solid.Color
        : Color.White;

    private static SKColor ToColor(Color color, double opacity = 1)
        => new(color.R, color.G, color.B, (byte)Math.Clamp(Math.Round(color.A * opacity), 0, 255));

    private static SKColor WithAlpha(SKColor color, double opacity)
        => new(color.Red, color.Green, color.Blue,
            (byte)Math.Clamp(Math.Round(color.Alpha * opacity), 0, 255));

    private static SKPoint ToPoint(Point point) => new((float)point.X, (float)point.Y);

    private static SKRect ToRect(Rect rect)
        => SKRect.Create((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var typeface in _fonts.Values) typeface.Dispose();
        _fonts.Clear();
    }
}
