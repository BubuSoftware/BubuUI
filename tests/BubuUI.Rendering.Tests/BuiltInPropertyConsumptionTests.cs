using BubuUI.Controls;
using Xunit;
using Calendar = BubuUI.Controls.Calendar;

namespace BubuUI.Rendering.Tests;

public class BuiltInPropertyConsumptionTests
{
    private static readonly UiColor Red = new(211, 73, 151);
    private static HeadlessRoot Host(Element element)
    {
        element.SetThemeDefaults(FluentTheme.Light);
        var host = new HeadlessRoot(element) { AvailableSize = new(400, 300) };
        host.UpdateLayout();
        return host;
    }

    [Theory]
    [InlineData(typeof(ComboBox), "PART_Button")]
    [InlineData(typeof(DatePicker), "PART_Editor")]
    public void NestedControlReceivesOwnerChromeAndUpdates(Type type, string part)
    {
        using var owner = (Element)Activator.CreateInstance(type)!;
        owner.Background = Red; owner.BorderBrush = Red; owner.Foreground = Red; owner.CornerRadius = 13;
        using var host = Host(owner);
        var child = Assert.Single(owner.Descendants(), e => e.Part == part);
        Assert.Equal(Red, child.Background);
        Assert.Equal(Red, child.BorderBrush);
        Assert.Equal(Red, child.Foreground);
        Assert.Equal(13, child.CornerRadius);
        owner.Background = new(1, 2, 3);
        host.UpdateLayout();
        Assert.Equal(owner.Background, child.Background);
    }

    [Fact]
    public void OuterPartRulesOverrideSkinWithoutErasingNestedTheme()
    {
        var ownColor = new UiColor(1, 2, 3);
        var child = new Button { Theme = new ControlTheme(typeof(Button),
            new FuncControlTemplate<Button>(_ => new TemplateInstance(new Border())),
            new ThemeRule(PseudoStates.None, null, [ThemeSetter.Value(Element.BackgroundProperty, ownColor)])) };
        child.SetSkinValue(Element.BackgroundProperty, Red);
        using var owner = new Button { Width = 200, Height = 50, Theme = new ControlTheme(typeof(Button),
            new FuncControlTemplate<Button>(_ => new TemplateInstance(child)),
            new ThemeRule(PseudoStates.Disabled, _ => true, [ThemeSetter.Value(Element.BackgroundProperty, new UiColor(8, 9, 10))])) };
        using var host = Host(owner);
        Assert.Equal(Red, child.Background);
        owner.IsEnabled = false; host.UpdateLayout();
        Assert.Equal(new UiColor(8, 9, 10), child.Background);
        owner.IsEnabled = true; host.UpdateLayout();
        Assert.Equal(Red, child.Background);
        Assert.NotNull(child.TemplateRoot);
    }

    [Theory]
    [InlineData(typeof(Button))]
    [InlineData(typeof(ToggleButton))]
    [InlineData(typeof(DropDownButton))]
    [InlineData(typeof(MenuItem))]
    [InlineData(typeof(DataGridColumnHeader))]
    public void ButtonContentAndPaddingReachPresenter(Type type)
    {
        using var button = (Button)Activator.CreateInstance(type)!;
        var content = new Border { Width = 40, Height = 20, Background = Red };
        button.Content = content; button.Padding = 9; button.Width = 200; button.Height = 60;
        using var host = Host(button);
        Assert.Contains(content, button.Descendants());
        Assert.Equal(new Size(40, 20), content.FinalRect.Size);
        var presenter = Assert.Single(button.Descendants().OfType<ContentPresenter>());
        Assert.True(presenter.HorizontalPadding >= 9);
        button.LabelAlignment = HorizontalAlignment.Right; host.UpdateLayout();
        Assert.Equal(HorizontalAlignment.Right, presenter.TextAlignment);
    }

    [Fact]
    public void UniformPaddingInsetsTextAndPresenterContent()
    {
        using var text = new TextBlock(); text.AddRun(new TextRun("text"));
        using var host = Host(text);
        var before = text.DesiredSize;
        text.Padding = 7; host.UpdateLayout();
        Assert.Equal(before.Width + 14, text.DesiredSize.Width);
        Assert.Equal(before.Height + 14, text.DesiredSize.Height);
        Assert.Equal(new Point(7, 7), text.Children[0].FinalRect.Location);
        using var content = new ContentPresenter { Content = new Border(), Padding = 7, HorizontalPadding = 3, VerticalPadding = 2 };
        using var presenterHost = Host(content);
        Assert.Equal(new Point(10, 9), content.Content!.FinalRect.Location);
    }

    [Fact]
    public void TreeChildrenHonorGapOrientationAndPadding()
    {
        using var item = new TreeViewItem { IsExpanded = true, Padding = 7, Gap = 11 };
        item.Children.Add(new Border { Width = 30, Height = 20, HorizontalAlignment = HorizontalAlignment.Left });
        item.Children.Add(new Border { Width = 40, Height = 25, HorizontalAlignment = HorizontalAlignment.Left });
        using var host = Host(item);
        var first = item.Children[0]; var second = item.Children[1];
        Assert.Equal(11, second.FinalRect.Y - first.FinalRect.Bottom);
        Assert.Equal(7 + item.Indent, first.FinalRect.X);
        item.Orientation = Orientation.Horizontal; host.UpdateLayout();
        Assert.Equal(11, second.FinalRect.X - first.FinalRect.Right);
        Assert.Equal(first.FinalRect.Y, second.FinalRect.Y);
    }

    [Fact]
    public void RowHeightUpdatesRetainedRowsAndColumnPropertiesRebuildCells()
    {
        using var grid = new DataGrid { ItemsSource = new[] { "one", "two" }, IsReadOnly = false };
        var column = new DataGridColumn { ValueGetter = x => x };
        grid.Columns.Add(column);
        using var host = Host(grid);
        var editor = grid.Descendants().OfType<TextBox>().First(); editor.Text = "pending";
        grid.RowHeight = 72; host.UpdateLayout();
        Assert.Contains(editor, grid.Descendants()); Assert.Equal("pending", editor.Text);
        Assert.All(grid.Descendants().OfType<ListBoxItem>(), row => Assert.Equal(72, row.FinalRect.Height));
        column.IsReadOnly = true; host.UpdateLayout();
        Assert.Empty(grid.Descendants().OfType<TextBox>());
        column.ValueGetter = _ => "updated"; host.UpdateLayout();
        Assert.Contains(grid.Descendants().OfType<TextRun>(), run => run.Text == "updated");
        column.CellTemplate = _ => new Border { Background = Red, Height = 15 }; host.UpdateLayout();
        Assert.Contains(grid.Descendants().OfType<Border>(), border => border.Background == Red);
    }

    [Theory]
    [InlineData(typeof(Popup))]
    [InlineData(typeof(ContextMenu))]
    [InlineData(typeof(ToolTip))]
    public void PopupSizesBodyAndKeepsZeroSizeAnchor(Type type)
    {
        using var popup = (Popup)Activator.CreateInstance(type)!;
        popup.IsOpen = true; popup.Content = new Border(); popup.Width = 180; popup.Height = 90; popup.Padding = 8;
        using var host = Host(popup);
        Assert.Equal(Size.Empty, popup.DesiredSize);
        Assert.Equal(Size.Empty, popup.FinalRect.Size);
        Assert.Equal(new Size(180, 90), popup.TemplateRoot!.FinalRect.Size);
        Assert.Equal(new Size(164, 74), popup.Content.FinalRect.Size);
        popup.Width = double.NaN; popup.MinWidth = 240; host.UpdateLayout();
        Assert.Equal(240, popup.TemplateRoot.FinalRect.Width);
    }

    [Fact]
    public void BorderBrushAndLegacyBorderColorShareOneValue()
    {
        using var border = new Border { BorderBrush = Red, BorderThickness = 2 };
        Assert.Equal(Red, border.BorderColor);
        border.BorderColor = new(1, 2, 3);
        Assert.Equal(border.BorderColor, border.BorderBrush);
        Assert.Same(Border.BorderColorProperty, Element.BorderBrushProperty);
    }

    [Theory]
    [InlineData(typeof(RadioButton))]
    [InlineData(typeof(ToggleSwitch))]
    public void ThreeStateControlsCycleAndRenderIndeterminate(Type type)
    {
        using var control = (CheckBox)Activator.CreateInstance(type)!; control.IsThreeState = true;
        using var host = Host(control);
        control.Toggle(); Assert.True(control.Checked);
        control.Toggle(); Assert.True(control.IsIndeterminate);
        host.UpdateLayout(); host.AdvanceAnimations(TimeSpan.FromSeconds(1));
        if (control is ToggleSwitch toggle)
        {
            var glyph = Assert.Single(toggle.Descendants().OfType<FluentToggleSwitchGlyph>());
            Assert.Equal(.5, glyph.Progress);
            toggle.GlyphSize = 30; host.UpdateLayout();
            Assert.Equal(new Size(60, 30), glyph.DesiredSize);
        }
        control.Toggle(); Assert.False(control.Checked); Assert.False(control.IsIndeterminate);
    }

    [Fact]
    public void CalendarBoundsInvalidateRetainedFrame()
    {
        using var calendar = new Calendar { DisplayMonth = new DateTime(2026, 11, 15), Foreground = Red };
        using var host = Host(calendar);
        var painter = new ElementPainter(); painter.Build(calendar, host.AvailableSize);
        painter.Build(calendar, host.AvailableSize); Assert.Equal(0, painter.LastBuildStats.Repainted);
        calendar.MinimumDate = new DateTime(2026, 11, 10, 12, 0, 0);
        host.UpdateLayout(); painter.Build(calendar, host.AvailableSize);
        Assert.True(painter.LastBuildStats.Repainted > 0);
        Assert.Equal(new DateTime(2026, 11, 10), calendar.MinimumDate);
    }

    [Fact]
    public void CalendarOrdinaryDaysUseForegroundAndBoundsKeepDisabledColor()
    {
        using var calendar = new Calendar { DisplayMonth = new(2026, 11, 1), Foreground = Red };
        using var host = Host(calendar);
        var text = new RecordingText();
        var painter = new ElementPainter(textPainter: text);
        painter.Build(calendar, host.AvailableSize);
        var red = new Color(Red.R, Red.G, Red.B, Red.A);
        Assert.Equal(red, Assert.Single(text.Runs, run => run.Text == "15").Color);
        calendar.MaximumDate = new(2026, 11, 10); host.UpdateLayout();
        text.Runs.Clear(); painter.Build(calendar, host.AvailableSize);
        Assert.NotEqual(red, Assert.Single(text.Runs, run => run.Text == "15").Color);
    }

    private sealed class RecordingText : ITextPainter
    {
        public List<(string Text, Color Color)> Runs { get; } = [];
        public TextLineMetrics Measure(string text, double fontSize) => new(fontSize, fontSize * .4, text.Length * fontSize * .6);
        public void Paint(DisplayList list, string text, double fontSize, Point topLeft, Color color) => Runs.Add((text, color));
    }

    [Theory]
    [InlineData(typeof(ContentPresenter))]
    [InlineData(typeof(ItemsControl))]
    [InlineData(typeof(TreeView))]
    [InlineData(typeof(TabControl))]
    [InlineData(typeof(DataGrid))]
    [InlineData(typeof(ScrollViewer))]
    [InlineData(typeof(Slider))]
    [InlineData(typeof(ProgressBar))]
    public void ContainerAndTrackBackgroundsReachDrawing(Type type)
    {
        using var control = (Element)Activator.CreateInstance(type)!;
        control.Background = Red; control.Width = 200; control.Height = 100;
        using var host = Host(control);
        var commands = new ElementPainter().Build(control, host.AvailableSize).Commands;
        Assert.Contains(commands.OfType<FillRoundedRect>(), fill => fill.Brush is SolidColorBrush brush && brush.Color == new Color(Red.R, Red.G, Red.B, Red.A));
    }

    [Fact]
    public void SelectingRadioClearsIndeterminatePeerAtomically()
    {
        using var root = new StackPanel();
        var first = new RadioButton { IsThreeState = true, Checked = true, IsIndeterminate = true };
        var second = new RadioButton(); root.Children.Add(first); root.Children.Add(second);
        using var host = Host(root);
        second.Toggle();
        Assert.True(second.Checked);
        Assert.False(first.Checked); Assert.False(first.IsIndeterminate);
    }
}
