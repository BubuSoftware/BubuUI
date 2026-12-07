// Concrete IDrawTarget implementations for CPU RenderContext and GPU GpuScene.
using Vello;
using Vello.Native;
using VRect = Vello.Native.VelloRect;
using VColor = Vello.VelloColor;
using VGradient = Vello.Gradient;
using VBrush = Vello.ImageBrush;
using VPath = Vello.PathBuilder;
using VStroke = Vello.StrokeStyle;
using VBlendMode = Vello.BlendMode;
using VFillRule = Vello.FillRule;

namespace BubuUI.Rendering.Vello;

/// <summary>CPU drawing target backed by a vello-csharp RenderContext.</summary>
internal sealed class CpuDrawTarget(RenderContext ctx) : IDrawTarget
{
    public RenderContext Context { get; } = ctx;

    public bool SupportsImages => true;

    public void Reset() => Context.Reset();

    public void SetTransform(VelloAffine t) =>
        Context.SetTransform(t.A, t.B, t.C, t.D, t.E, t.F);

    public void ResetTransform() => Context.ResetTransform();

    public void SetPaint(VColor color) => Context.SetPaint(color);

    public void SetPaint(VGradient gradient) => Context.SetPaint(gradient);

    public void SetPaint(VBrush image, float alpha)
    {
        image.SetAlpha(alpha);
        Context.SetPaint(image);
    }

    public void SetStroke(VStroke stroke) => Context.SetStroke(stroke);

    public void SetBlendMode(VBlendMode mode) => Context.SetBlendMode(mode);

    public void SetFillRule(VFillRule rule) => Context.SetFillRule(rule);

    public void FillRect(VRect rect) => Context.FillRect(rect);

    public void FillPath(VPath path) => Context.FillPath(path);

    public void StrokeRect(VRect rect) => Context.StrokeRect(rect);

    public void StrokePath(VPath path) => Context.StrokePath(path);

    public void FillBlurredRoundedRect(VRect rect, float radius, float stdDev) =>
        Context.FillBlurredRoundedRect(rect, radius, stdDev);

    public void PushClipRect(VRect rect) => Context.PushClipRect(rect);

    public void PushClipPath(VPath path) => Context.PushClipPath(path);

    public void PopClip() => Context.PopClip();

    public void PushLayer(VBlendMode blendMode, float opacity) => Context.PushLayer(blendMode: blendMode, opacity: opacity);

    public void PopLayer() => Context.PopLayer();

    public int FillGlyphs(FontData font, float fontSize, ReadOnlySpan<Glyph> glyphs, VelloAffine transform)
    {
        Context.SetTransform(transform.A, transform.B, transform.C, transform.D, transform.E, transform.F);
        using var run = new GlyphRun(font);
        run.SetFontSize(fontSize);
        var skipped = run.Fill(Context, glyphs, out _);
        Context.ResetTransform();
        return skipped;
    }

    public void Dispose()
    {
        // The RenderContext is owned by the calling backend; do not dispose it here.
    }
}

/// <summary>GPU drawing target backed by a vello-csharp GpuScene.</summary>
internal sealed class GpuDrawTarget(GpuScene scene, nint gpuResources) : IDrawTarget
{
    public GpuScene Scene { get; } = scene;

    public bool SupportsImages => false;

    public void Reset() => Scene.Reset();

    public void SetTransform(VelloAffine t) => Scene.SetTransform(t);

    public void ResetTransform() => Scene.ResetTransform();

    public void SetPaint(VColor color) => Scene.SetPaint(color);

    public void SetPaint(VGradient gradient) => Scene.SetPaint(gradient);

    public void SetPaint(VBrush image, float alpha) =>
        throw new NotSupportedException("GPU target does not support image brushes yet.");

    public void SetStroke(VStroke stroke) => Scene.SetStroke(stroke);

    public void SetBlendMode(VBlendMode mode) => Scene.SetBlendMode(mode);

    public void SetFillRule(VFillRule rule) => Scene.SetFillRule(rule);

    public void FillRect(VRect rect) => Scene.FillRect(rect);

    public void FillPath(VPath path) => Scene.FillPath(path);

    public void StrokeRect(VRect rect) => Scene.StrokeRect(rect);

    public void StrokePath(VPath path) => Scene.StrokePath(path);

    public void FillBlurredRoundedRect(VRect rect, float radius, float stdDev) =>
        Scene.FillBlurredRoundedRect(rect, radius, stdDev);

    public void PushClipRect(VRect rect) => Scene.PushClipRect(rect);

    public void PushClipPath(VPath path) => Scene.PushClipPath(path);

    public void PopClip() => Scene.PopClip();

    public void PushLayer(VBlendMode blendMode, float opacity)
    {
        Scene.PushBlendLayer(blendMode);
        Scene.PushOpacityLayer(opacity);
    }

    public void PopLayer()
    {
        Scene.PopLayer();
        Scene.PopLayer();
    }

    public int FillGlyphs(FontData font, float fontSize, ReadOnlySpan<Glyph> glyphs, VelloAffine transform)
    {
        Scene.SetTransform(transform);
        using var run = new GlyphRun(font);
        run.SetFontSize(fontSize);
        var skipped = run.FillToGpu(Scene, gpuResources, glyphs, out _);
        Scene.ResetTransform();
        return skipped;
    }

    public void Dispose()
    {
        // The GpuScene is owned by the surface renderer; do not dispose it here.
    }
}
