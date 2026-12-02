using BubuUI.Controls;

namespace BubuUI.Rendering;

/// <summary>Enables a box-model overlay for custom runtime inspection tools.</summary>
public static class InspectionHighlight
{
    public static void SetTarget(Element root, Element? target)
    {
        ArgumentNullException.ThrowIfNull(root);
        ObjectDisposedException.ThrowIf(root.IsDisposed, root);
        if (target is not null)
        {
            ObjectDisposedException.ThrowIf(target.IsDisposed, target);
            var current = target;
            while (current is not null && !ReferenceEquals(current, root)) current = current.Parent;
            if (current is null) throw new ArgumentException("Target must belong to the inspected root.", nameof(target));
        }
        root.InspectionTarget = target;
    }
}

/// <summary>Geometry is resolved every frame so scrolling and relayout move the overlay.</summary>
internal readonly record struct BoxModelHighlight(Element Target, Rect Margin, Rect Border, Rect Padding, Rect Content, Rect Clip)
{
    internal Rect Bounds => Intersect(Margin, Clip);
    internal static BoxModelHighlight? Resolve(Element root, Size size)
    {
        if (root.InspectionTarget is not { IsDisposed: false, IsEffectivelyVisible: true } target) return null;
        var clip = new Rect(Point.Zero, size);
        var connected = false;
        for (var current = target; current is not null; current = current.Parent)
        {
            if (current is Popup { IsWindowHosted: true }) return null;
            if (!ReferenceEquals(current, target) && current.GetVisualChildrenClip() is { } local)
            {
                var origin = current.PointFromRoot(Point.Zero);
                clip = Intersect(clip, new(local.X - origin.X, local.Y - origin.Y, local.Width, local.Height));
            }
            if (ReferenceEquals(current, root)) { connected = true; break; }
        }
        if (!connected || target.FinalRect.Size.IsEmpty || clip.Size.IsEmpty) return null;
        var zero = target.PointFromRoot(Point.Zero);
        var border = new Rect(-zero.X, -zero.Y, target.FinalRect.Width, target.FinalRect.Height);
        var metrics = BoxModelMetrics.From(target);
        var marginSize = Math.Max(0, metrics.Margin);
        var margin = new Rect(border.X - marginSize, border.Y - marginSize, border.Width + 2 * marginSize, border.Height + 2 * marginSize);
        var padding = Inset(border, metrics.Border, metrics.Border);
        var content = Inset(padding, metrics.PaddingX, metrics.PaddingY);
        return new(target, margin, border, padding, content, clip);
    }

    internal void Paint(DisplayList list)
    {
        list.Add(new PushClip(Clip));
        Ring(Margin, Border, BoxModelColors.Margin);
        Ring(Border, Padding, BoxModelColors.Border);
        Ring(Padding, Content, BoxModelColors.Padding);
        Fill(Content, BoxModelColors.Content);
        // Outline the content, preserving the border band's own color even when it is one pixel wide.
        Ring(Content, Inset(Content, 1, 1), BoxModelColors.Content with { A = 220 });
        list.Add(new PopClip());

        void Fill(Rect rect, UiColor color)
        {
            if (!rect.Size.IsEmpty) list.Add(new FillRect(rect, new Color(color.R, color.G, color.B, color.A == 255 ? (byte)110 : color.A)));
        }
        void Ring(Rect outer, Rect inner, UiColor color)
        {
            Fill(new(outer.X, outer.Y, outer.Width, Math.Max(0, inner.Y - outer.Y)), color);
            Fill(new(outer.X, inner.Bottom, outer.Width, Math.Max(0, outer.Bottom - inner.Bottom)), color);
            Fill(new(outer.X, inner.Y, Math.Max(0, inner.X - outer.X), inner.Height), color);
            Fill(new(inner.Right, inner.Y, Math.Max(0, outer.Right - inner.Right), inner.Height), color);
        }
    }
    private static Rect Inset(Rect rect, double x, double y)
    {
        x = Math.Clamp(x, 0, rect.Width / 2);
        y = Math.Clamp(y, 0, rect.Height / 2);
        return new(rect.X + x, rect.Y + y, rect.Width - x * 2, rect.Height - y * 2);
    }
    private static Rect Intersect(Rect a, Rect b) => new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y),
        Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X)),
        Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y)));
}
