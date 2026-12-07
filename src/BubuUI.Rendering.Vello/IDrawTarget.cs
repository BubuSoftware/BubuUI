// Abstraction over a vello-csharp drawing surface (CPU RenderContext or GPU GpuScene).
// Lets VelloSceneRenderer translate a DisplayList once and target either backend.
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

/// <summary>A drawing target shared by the CPU and GPU backends.</summary>
internal interface IDrawTarget : IDisposable
{
    void Reset();
    void SetTransform(VelloAffine transform);
    void ResetTransform();
    void SetPaint(VColor color);
    void SetPaint(VGradient gradient);
    void SetStroke(VStroke stroke);
    void SetBlendMode(VBlendMode mode);
    void SetFillRule(VFillRule rule);
    void FillRect(VRect rect);
    void FillPath(VPath path);
    void StrokeRect(VRect rect);
    void StrokePath(VPath path);
    void FillBlurredRoundedRect(VRect rect, float radius, float stdDev);
    void PushClipRect(VRect rect);
    void PushClipPath(VPath path);
    void PopClip();
    void PushLayer(VBlendMode blendMode, float opacity);
    void PopLayer();

    /// <summary>Fills a glyph run; returns skipped glyph count.</summary>
    int FillGlyphs(FontData font, float fontSize, ReadOnlySpan<Glyph> glyphs, VelloAffine transform);

    /// <summary>True when image brushes can be painted by this target.</summary>
    bool SupportsImages { get; }
    void SetPaint(VBrush image, float alpha);
}
