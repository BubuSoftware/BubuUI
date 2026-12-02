using BubuUI.Controls;
using BubuUI.Themes.Fluent;
using Xunit;

namespace BubuUI.Rendering.Tests;

public class FluentAppearanceOverrideTests
{
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void MenuItemHasPressedFeedbackAndDisabledItemsLoseHoverFill(bool dark)
    {
        var theme = dark ? FluentTheme.Dark : FluentTheme.Light;
        using var root = new Canvas { Width = 200, Height = 100 };
        var item = new MenuItem { Label = "Action", Width = 160, Height = 36 };
        root.Children.Add(item);
        new ElementPainter(theme).Prepare(root);
        using var host = new HeadlessRoot(root); host.UpdateLayout();
        host.PointerMove(new(20, 20)); host.UpdateLayout();
        Assert.Equal(ToUi(theme.ItemHoverBackground), item.Background);
        host.PointerPress(new(20, 20)); host.UpdateLayout();
        Assert.Equal(ToUi(theme.ItemPressedBackground), item.Background);
        Assert.Equal(ToUi(theme.PressedForeground), item.Foreground);
        item.IsEnabled = false; host.UpdateLayout();
        Assert.Equal(UiColor.Transparent, item.Background);
        Assert.Equal(ToUi(theme.DisabledForeground), item.Foreground);
    }

    private static readonly Size Surface = new(260, 180);
    private static readonly UiColor Red = new(220, 30, 50);
    private static readonly Color Ink = new(220, 30, 50);

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void SelectedListItemRespectsStyleAndLocalAppearanceAcrossThemeChanges(bool dark)
    {
        using var root = new Canvas { Width = Surface.Width, Height = Surface.Height };
        var item = new ListBoxItem { Width = 160, Height = 40, IsSelected = true };
        item.SetRuleValue(Element.BackgroundProperty, Red);
        item.SetRuleValue(Element.CornerRadiusProperty, 20d);
        root.Children.Add(item);
        var theme = dark ? FluentTheme.Dark : FluentTheme.Light;
        var painter = new ElementPainter(theme); painter.Prepare(root);
        using var host = new HeadlessRoot(root); host.UpdateLayout();

        AssertAppearance(painter.Build(root, Surface), new(0, 0, 160, 40), 20);
        PixelProbe.On(Render.Frame(painter.Build(root, Surface)))
            .At(20, 20, Ink).At(0, 0, theme.Surface).Verify();

        item.Background = new(10, 160, 60); item.CornerRadius = 12;
        painter.ReplaceTheme(dark ? FluentTheme.Light : FluentTheme.Dark);
        painter.Prepare(root); host.UpdateLayout();
        var list = painter.Build(root, Surface);
        Assert.Contains(list.Commands.OfType<FillRoundedRect>(), fill => fill.Rect == new Rect(0, 0, 160, 40) &&
            fill.Radius == 12 && fill.Brush is SolidColorBrush { Color: var color } && color == new Color(10, 160, 60));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void PopupRespectsBackgroundBorderAndCornerOverrides(bool dark)
    {
        using var root = new Canvas { Width = Surface.Width, Height = Surface.Height };
        var target = new Button { Width = 100, Height = 32 };
        var popup = new Popup
        {
            IsOpen = true, PlacementTarget = target, Background = Red, BorderBrush = new(20, 170, 80), CornerRadius = 16,
            Content = new Border { Width = 160, Height = 60, BorderThickness = 0 }
        };
        root.Children.Add(target); root.Children.Add(popup);
        var painter = new ElementPainter(dark ? FluentTheme.Dark : FluentTheme.Light); painter.Prepare(root);
        using var host = new HeadlessRoot(root); host.UpdateLayout();
        var list = painter.Build(root, Surface);
        AssertAppearance(list, new(0, 32, 160, 60), 16);
        Assert.Contains(list.Commands.OfType<StrokePath>(), stroke => stroke.Brush is SolidColorBrush { Color: var color } && color == new Color(20, 170, 80));
        PixelProbe.On(Render.Frame(list)).At(80, 60, Ink).Verify();
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ListItemDefaultBackgroundTracksSelectionPointerAndTheme(bool dark)
    {
        using var root = new Canvas { Width = Surface.Width, Height = Surface.Height };
        var item = new ListBoxItem { Width = 160, Height = 40 };
        root.Children.Add(item);
        var theme = dark ? FluentTheme.Dark : FluentTheme.Light;
        var painter = new ElementPainter(theme); painter.Prepare(root);
        using var host = new HeadlessRoot(root); host.UpdateLayout();
        Assert.Equal(ToUi(theme.ItemBackground), item.Background);
        host.PointerMove(new(20, 20)); host.UpdateLayout();
        Assert.Equal(ToUi(theme.ItemHoverBackground), item.Background);
        host.PointerPress(new(20, 20)); host.UpdateLayout();
        Assert.True(item.IsPressed);
        Assert.Equal(ToUi(theme.ItemPressedBackground), item.Background);
        item.IsSelected = true; host.UpdateLayout();
        Assert.Equal(ToUi(theme.ItemPressedBackground), item.Background);
        host.PointerRelease(new(20, 20)); host.UpdateLayout();
        Assert.False(item.IsPressed);
        var replacement = dark ? FluentTheme.Light : FluentTheme.Dark;
        painter.ReplaceTheme(replacement); painter.Prepare(root); host.UpdateLayout();
        Assert.Equal(ToUi(replacement.ControlAltPressedBackground), item.Background);
        host.Input.PointerLeave(); host.UpdateLayout();
        Assert.Equal(ToUi(replacement.SelectionBackground), item.Background);
        item.IsEnabled = false; host.UpdateLayout();
        Assert.Equal(ToUi(replacement.DisabledForeground), item.Foreground);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void SelectedTreeItemRespectsLocalAndAttachedBackgroundAcrossThemeChanges(bool dark)
    {
        using var root = new Canvas { Width = Surface.Width, Height = Surface.Height };
        var item = new TreeViewItem { Width = 160, Height = 40, IsSelected = true, Background = Red, CornerRadius = 12 };
        root.Children.Add(item);
        var painter = new ElementPainter(dark ? FluentTheme.Dark : FluentTheme.Light); painter.Prepare(root);
        using var host = new HeadlessRoot(root); host.UpdateLayout();
        AssertAppearance(painter.Build(root, Surface), new(0, 0, 160, item.HeaderHeight), 12);
        TestAppearance.SetBackground(item, new Color(10, 160, 60));
        painter.ReplaceTheme(dark ? FluentTheme.Light : FluentTheme.Dark);
        painter.Prepare(root); host.UpdateLayout();
        Assert.Contains(painter.Build(root, Surface).Commands.OfType<FillRoundedRect>(), fill =>
            fill.Rect == new Rect(0, 0, 160, item.HeaderHeight) && fill.Radius == 12 &&
            fill.Brush is SolidColorBrush { Color: var color } && color == new Color(10, 160, 60));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void TreeItemDefaultBackgroundTracksSelectionPointerAndTheme(bool dark)
    {
        using var root = new Canvas { Width = Surface.Width, Height = Surface.Height };
        var item = new TreeViewItem { Width = 160, Height = 40 };
        root.Children.Add(item);
        var theme = dark ? FluentTheme.Dark : FluentTheme.Light;
        var painter = new ElementPainter(theme); painter.Prepare(root);
        using var host = new HeadlessRoot(root); host.UpdateLayout();
        Assert.Equal(ToUi(theme.ItemBackground), item.Background);
        host.PointerMove(new(20, 20)); host.UpdateLayout();
        Assert.Equal(ToUi(theme.ItemHoverBackground), item.Background);
        host.PointerPress(new(20, 20)); host.UpdateLayout();
        Assert.True(item.IsPressed);
        Assert.Equal(ToUi(theme.ItemPressedBackground), item.Background);
        item.IsSelected = true; host.UpdateLayout();
        Assert.Equal(ToUi(theme.ItemPressedBackground), item.Background);
        host.PointerRelease(new(20, 20)); host.UpdateLayout();
        Assert.False(item.IsPressed);
        var replacement = dark ? FluentTheme.Light : FluentTheme.Dark;
        painter.ReplaceTheme(replacement); painter.Prepare(root); host.UpdateLayout();
        Assert.Equal(ToUi(replacement.ControlAltPressedBackground), item.Background);
        host.Input.PointerLeave(); host.UpdateLayout();
        Assert.Equal(ToUi(replacement.SelectionBackground), item.Background);
        Assert.Contains(painter.Build(root, Surface).Commands.OfType<FillRoundedRect>(), fill =>
            fill.Rect == new Rect(0, 0, 160, item.HeaderHeight) &&
            fill.Brush is SolidColorBrush { Color: var color } && color == replacement.SelectionBackground);
    }

    private static UiColor ToUi(Color color) => new(color.R, color.G, color.B, color.A);
    [Fact]
    public void SelectedTabHeaderUsesTheOwnersCornerRadius()
    {
        using var root = new Canvas { Width = Surface.Width, Height = Surface.Height };
        var tabs = new TabControl { Width = 160, Height = 100, CornerRadius = 12 };
        tabs.Children.Add(new TabItem { Header = "First" });
        root.Children.Add(tabs);
        var painter = new ElementPainter(FluentTheme.Light); painter.Prepare(root);
        using var host = new HeadlessRoot(root); host.UpdateLayout();
        Assert.Contains(painter.Build(root, Surface).Commands.OfType<FillRoundedRect>(), fill =>
            fill.Rect.Height == tabs.HeaderHeight && fill.Radius == 12 &&
            fill.Brush is SolidColorBrush { Color: var color } && color == FluentTheme.Light.SelectionBackground);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void CheckedToggleUsesTypedPropertiesForBothDefaultsAndOverrides(bool dark)
    {
        var theme = dark ? FluentTheme.Dark : FluentTheme.Light;
        using var button = new ToggleButton { Width = 120, Height = 36, Checked = true };
        var painter = new ElementPainter(theme); painter.Prepare(button);
        using var host = new HeadlessRoot(button); host.UpdateLayout();
        Assert.Equal(ToUi(theme.Accent), button.Background);
        Assert.Equal(ToUi(theme.OnAccent), button.Foreground);
        button.SetRuleValue(Element.BackgroundProperty, Red); host.UpdateLayout();
        Assert.Equal(Red, Assert.IsAssignableFrom<Border>(button.TemplateRoot).Background);
        button.Background = new(10, 160, 60);
        button.Foreground = Red;
        painter.ReplaceTheme(dark ? FluentTheme.Light : FluentTheme.Dark);
        painter.Prepare(button); host.UpdateLayout();
        Assert.Equal(button.Background, Assert.IsAssignableFrom<Border>(button.TemplateRoot).Background);
        Assert.Equal(Red, button.Descendants().OfType<ContentPresenter>().Single().Foreground);
    }

    private static void AssertAppearance(DisplayList list, Rect rectangle, double radius)
    {
        Assert.Empty(list.Validate());
        Assert.Contains(list.Commands.OfType<FillRoundedRect>(), fill => fill.Rect == rectangle &&
            fill.Radius == radius && fill.Brush is SolidColorBrush { Color: var color } && color == Ink);
    }
}
