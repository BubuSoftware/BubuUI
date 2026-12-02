using BubuUI.Controls;
using BubuUI.Rendering;
using Xunit;

namespace BubuUI.Rendering.Tests;

public class PanelBackgroundTests
{
    [Theory]
    [InlineData(typeof(StackPanel))]
    [InlineData(typeof(WrapPanel))]
    [InlineData(typeof(Grid))]
    [InlineData(typeof(VirtualizingStackPanel))]
    public void PanelBackgroundPrecedesChildAndUsesArrangedBounds(Type panelType)
    {
        using var root = new StackPanel { Padding = 12 };
        var panel = (Panel)Activator.CreateInstance(panelType)!;
        panel.Background = new UiColor(255, 0, 0, 128);
        panel.CornerRadius = 8;
        panel.Height = 80;
        if (panel is VirtualizingStackPanel virtualPanel)
        {
            virtualPanel.ItemCount = 1;
            virtualPanel.ItemFactory = _ => new Border { Background = new UiColor(0, 255, 0), Height = 20 };
        }
        else panel.Children.Add(new Border { Background = new UiColor(0, 255, 0), Height = 20 });
        root.Children.Add(panel);
        using var host = new HeadlessRoot(root);
        host.UpdateLayout();

        var fills = new ElementPainter().Build(root, host.AvailableSize).Commands.OfType<FillRoundedRect>().ToArray();
        Assert.Equal(2, fills.Length);
        Assert.Equal(panel.FinalRect, fills[0].Rect);
        Assert.Equal(8, fills[0].Radius);
        Assert.Equal(new Color(255, 0, 0, 128), Assert.IsType<SolidColorBrush>(fills[0].Brush).Color);
        Assert.Equal(new Color(0, 255, 0), Assert.IsType<SolidColorBrush>(fills[1].Brush).Color);
    }

    [Fact]
    public void VisuallyTransparentPanelDoesNotPaintBackground()
    {
        using var root = new TransparentPanel { Background = new UiColor(255, 0, 0) };
        using var host = new HeadlessRoot(root);
        host.UpdateLayout();
        Assert.Empty(new ElementPainter().Build(root, host.AvailableSize).Commands.OfType<FillRoundedRect>());
    }

    [Fact]
    public void TemplatedPanelDoesNotPaintBackgroundTwice()
    {
        using var root = new StackPanel
        {
            Background = new UiColor(255, 0, 0, 128),
            Template = new FuncControlTemplate<StackPanel>(owner => new TemplateInstance(
                new Border { Background = owner.Background }))
        };
        using var host = new HeadlessRoot(root);
        host.UpdateLayout();
        var fill = Assert.Single(new ElementPainter().Build(root, host.AvailableSize).Commands.OfType<FillRoundedRect>());
        Assert.Equal(new Color(255, 0, 0, 128), Assert.IsType<SolidColorBrush>(fill.Brush).Color);
    }

    private sealed class TransparentPanel : StackPanel
    {
        public override bool IsVisualTransparent => true;
    }
}
