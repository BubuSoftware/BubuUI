using BubuUI.Text;

namespace BubuUI.Rendering;

/// <summary>
/// Backend-specific output for a shared <see cref="DisplayList"/> walk.
/// <para>
/// <see cref="DisplayListWalker"/> owns the command dispatch, the transform
/// stack, and the geometric primitives. A sink only decides how a semantic
/// operation is emitted to its target (vello-csharp draw calls, a binary wire
/// protocol, and so on). This is the seam that keeps the translation from
/// <see cref="DisplayList"/> to a real renderer single-sourced.
/// </para>
/// <para>
/// Transform arguments are already accumulated by the walker; sinks must not
/// maintain their own transform stack. Backend-specific conversions that are
/// genuinely different (shadow blur sigma, image alpha handling) stay in the
/// sink and are passed the raw semantic values.
/// </para>
/// </summary>
public interface ISceneSink
{
    /// <summary>Called once before the first command; use to reset/allocate target state.</summary>
    void Begin();

    /// <summary>Called once after the last command; use to flush/close the target.</summary>
    void End();

    void PushTransform(Transform transform);
    void PopTransform();

    void PushClipRect(Rect rect, Transform transform);
    void PushClipPath(PathGeometry path, Transform transform);
    void PopClip();

    void PushLayer(double opacity, LayerBlend blend);
    void PopLayer();

    void FillRect(Rect rect, Brush brush, Transform transform);
    void FillRoundedRect(Rect rect, double radius, Brush brush, Transform transform);
    void FillEllipse(Rect bounds, Brush brush, Transform transform);
    void StrokeRect(Rect rect, Brush brush, double width, Transform transform);
    void FillPath(PathGeometry path, Brush brush, Transform transform);
    void StrokePath(
        PathGeometry path, Brush brush, double width,
        IReadOnlyList<double>? dashPattern, double dashPhase, Transform transform);

    /// <summary>
    /// <paramref name="glyphTransform"/> is the accumulated transform for the
    /// run (origin × local × world), already computed by the walker. The sink
    /// only converts the glyph run to its backend representation.
    /// </summary>
    void DrawGlyphs(
        FontFace font, ShapedBuffer glyphs, Brush brush,
        Transform glyphTransform, double opacity);

    /// <summary>
    /// <paramref name="placement"/> is the accumulated image placement
    /// (scale × translation × world), already computed by the walker.
    /// </summary>
    void DrawImage(ImageHandle image, Rect destination, Transform placement, double opacity);

    void DropShadow(
        Rect rect, double cornerRadius, double blurRadius,
        Point offset, Color color, Transform transform);

    /// <summary>
    /// Called for a <see cref="DrawCommand"/> the walker does not recognize.
    /// Strict sinks (the Web wire protocol) throw; permissive sinks ignore.
    /// </summary>
    void Unknown(DrawCommand command);
}
