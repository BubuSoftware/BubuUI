using BubuUI.Elements;
using Xunit;

namespace BubuUI.Rendering.Tests;

public class InspectionHighlightTests
{
    [Fact]
    public void OverlayUsesBoxColorsWithoutChangingLayoutOrHitTesting()
    {
        using var root = new Canvas();
        var target = new Border { Width = 100, Height = 80, Margin = 10, Padding = 6, BorderThickness = 2 };
        Canvas.SetLeft(target, 30);
        Canvas.SetTop(target, 20);
        root.Children.Add(target);
        using var host = new HeadlessRoot(root);
        Layout(root);
        var bounds = target.FinalRect;
        var hit = host.HitTest(new Point(60, 50));
        InspectionHighlight.SetTarget(root, target);
        var list = new ElementPainter().Build(root, new(400, 300), 1.5);
        Assert.Empty(list.Validate());
        var fills = list.Commands.OfType<FillRect>().Where(c => c.Brush is SolidColorBrush { Color.A: 110 }).ToArray();
        foreach (var color in new[] { BoxModelColors.Margin, BoxModelColors.Border, BoxModelColors.Padding, BoxModelColors.Content })
            Assert.Contains(fills, c => c.Brush is SolidColorBrush b && b.Color == new Color(color.R, color.G, color.B, 110));
        Assert.Equal(bounds, target.FinalRect);
        Assert.Same(hit, host.HitTest(new Point(60, 50)));
        Assert.Single(root.Children);
    }

    [Fact]
    public void SelectionMoveResizeAndClearInvalidateOldAndNewOverlayBounds()
    {
        using var root = new Canvas();
        var first = new Border { Width = 60, Height = 40, Margin = 10 };
        var second = new Border { Width = 60, Height = 40, Margin = 10 };
        Canvas.SetLeft(second, 200);
        root.Children.Add(first);
        root.Children.Add(second);
        Layout(root);
        var painter = new ElementPainter();
        painter.BuildFrame(root, new(400, 300));
        Assert.True(painter.BuildFrame(root, new(400, 300)).Damage.IsEmpty);
        InspectionHighlight.SetTarget(root, first);
        Assert.False(painter.BuildFrame(root, new(400, 300)).Damage.IsEmpty);
        Assert.True(painter.BuildFrame(root, new(400, 300)).Damage.IsEmpty);
        InspectionHighlight.SetTarget(root, second);
        var moved = painter.BuildFrame(root, new(400, 300)).Damage;
        Assert.Contains(moved.Rects, r => r.Contains(new(1, 1)));
        Assert.Contains(moved.Rects, r => r.Contains(new(201, 1)));
        second.Padding = 8;
        Assert.False(painter.BuildFrame(root, new(400, 300)).Damage.IsEmpty);
        InspectionHighlight.SetTarget(root, null);
        Assert.False(painter.BuildFrame(root, new(400, 300)).Damage.IsEmpty);
        Assert.True(painter.BuildFrame(root, new(400, 300)).Damage.IsEmpty);
    }

    [Fact]
    public void OverlayRespectsAncestorViewportAndDisappearsForHiddenOrRemovedTargets()
    {
        using var root = new Canvas();
        var viewport = new ScrollViewer { Width = 100, Height = 60 };
        var target = new Border { Width = 100, Height = 160, Padding = 5 };
        viewport.Children.Add(target);
        root.Children.Add(viewport);
        Layout(root);
        InspectionHighlight.SetTarget(root, target);
        var painter = new ElementPainter();
        var list = painter.BuildFrame(root, new(400, 300)).List;
        var lastClip = list.Commands.OfType<PushClip>().Last();
        Assert.Equal(60, lastClip.Rect.Height);
        viewport.ScrollToVerticalOffset(30);
        Layout(root);
        Assert.False(painter.BuildFrame(root, new(400, 300)).Damage.IsEmpty);
        target.IsVisible = false;
        var hidden = painter.BuildFrame(root, new(400, 300));
        Assert.False(hidden.Damage.IsEmpty);
        Assert.DoesNotContain(hidden.List.Commands.OfType<FillRect>(), c => c.Brush is SolidColorBrush { Color.A: 110 });
        target.IsVisible = true;
        viewport.Children.Remove(target);
        var removed = painter.BuildFrame(root, new(400, 300));
        Assert.DoesNotContain(removed.List.Commands.OfType<FillRect>(), c => c.Brush is SolidColorBrush { Color.A: 110 });
        target.Dispose();
    }

    private static void Layout(Element root)
    {
        root.Measure(new(400, 300));
        root.Arrange(new(0, 0, 400, 300));
    }
}
