using System.Globalization;

namespace BubuUI.Elements;

/// <summary>Shared colors for the inspector diagram and the application overlay.</summary>
public static class BoxModelColors
{
    public static UiColor Margin => new(246, 218, 177);
    public static UiColor Border => new(245, 233, 166);
    public static UiColor Padding => new(198, 225, 184);
    public static UiColor Content => new(177, 210, 235);
}

/// <summary>Layout values in logical pixels. Decorative strokes do not consume border space.</summary>
public readonly record struct BoxModelMetrics(double Margin, double Border, double PaddingX, double PaddingY,
    double Width, double Height)
{
    public double ContentWidth => Math.Max(0, Width - 2 * (Border + PaddingX));
    public double ContentHeight => Math.Max(0, Height - 2 * (Border + PaddingY));
    public static BoxModelMetrics From(Element element)
    {
        var padding = element is Panel panel ? panel.Padding : 0;
        var (x, y) = element switch
        {
            Button button => (button.EffectiveHorizontalPadding, button.EffectiveVerticalPadding),
            TextBox text => (text.HorizontalPadding, text.VerticalPadding),
            _ => (padding, padding),
        };
        return new(element.Margin, element is Border border ? border.BorderThickness : 0, x, y,
            element.FinalRect.Width, element.FinalRect.Height);
    }
}

/// <summary>A schematic box model for inspecting an element without modifying its layout.</summary>
public class BoxModelView : Element
{
    private Element? _target;
    public Element? Target
    {
        get => _target;
        set
        {
            if (_target is not null) _target.PropertyChanged -= TargetChanged;
            _target = value;
            if (_target is not null) _target.PropertyChanged += TargetChanged;
            InvalidateRender();
        }
    }
    public BoxModelMetrics? Metrics => Target is { IsDisposed: false } target ? BoxModelMetrics.From(target) : null;
    private void TargetChanged(Element element, StyledProperty property) => InvalidateRender();
    protected internal override Size MeasureCore(Size available) => new(Math.Min(available.Width, 600), 264);
    public override void Render(IElementDrawingContext context)
    {
        var ink = new UiColor(34, 44, 56);
        context.Text("Box model · logical px", new(8, 4), 12, ink);
        if (Metrics is not { } metrics) return;
        var w = Math.Max(0, FinalRect.Width - 16);
        if (w < 210) return;
        var outer = new Rect(8, 28, w, 208);
        Layer(outer, BoxModelColors.Margin, "margin", metrics.Margin, metrics.Margin);
        var border = Inset(outer, 24);
        Layer(border, BoxModelColors.Border, "border", metrics.Border, metrics.Border);
        var padding = Inset(border, 24);
        Layer(padding, BoxModelColors.Padding, "padding", metrics.PaddingX, metrics.PaddingY);
        var content = Inset(padding, 24);
        context.FillRectangle(content, BoxModelColors.Content);
        context.StrokeRectangle(content, new UiColor(103, 143, 171));
        Center("content", content.X + content.Width / 2, content.Y + 8, 11);
        Center($"{N(metrics.ContentWidth)} × {N(metrics.ContentHeight)}", content.X + content.Width / 2, content.Y + 28, 14);
        context.Text($"Border box: {N(metrics.Width)} × {N(metrics.Height)}  ·  schematic, not to scale", new(8, 244), 11, ink);

        void Layer(Rect rect, UiColor fill, string label, double x, double y)
        {
            context.FillRectangle(rect, fill);
            context.StrokeRectangle(rect, new UiColor(126, 140, 151));
            context.Text(label, new(rect.X + 7, rect.Y + 5), 11, ink);
            Center(N(y), rect.X + rect.Width / 2, rect.Y + 5, 11);
            Center(N(y), rect.X + rect.Width / 2, rect.Bottom - 19, 11);
            Center(N(x), rect.X + 12, rect.Y + rect.Height / 2 - 7, 10);
            Center(N(x), rect.Right - 12, rect.Y + rect.Height / 2 - 7, 10);
        }
        void Center(string text, double x, double y, double size)
        {
            var width = TextMeasurer.Current.Measure(text, size).Width;
            context.Text(text, new(x - width / 2, y), size, ink);
        }
    }
    private static Rect Inset(Rect rect, double value) => new(rect.X + value, rect.Y + value,
        Math.Max(0, rect.Width - value * 2), Math.Max(0, rect.Height - value * 2));
    private static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    protected override void OnDispose() { Target = null; base.OnDispose(); }
}
