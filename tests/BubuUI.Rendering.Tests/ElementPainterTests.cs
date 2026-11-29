using Path = System.IO.Path;
using System;
using System.Collections.Generic;
using System.Linq;
using BubuUI;
using BubuUI.Elements;
using BubuUI.Rendering;
using BubuUI.Text.Shaping;
using Xunit;

namespace BubuUI.Rendering.Tests;

/// <summary>
/// 场景图绘制（G2-10）：元素树 → display list 的语义与不变量。
/// 只断言“画了什么、画在哪、栈是否平衡”，像素由后端测试覆盖。
/// </summary>
public class ElementPainterTests
{
    private sealed record PaintedText(string Text, double FontSize, Point Origin, Color Color);

    private sealed class FakeTextPainter : ITextPainter
    {
        public List<PaintedText> Painted { get; } = new();

        public TextLineMetrics Measure(string text, double fontSize)
            => new(fontSize, fontSize * 0.4, text.Length * fontSize * 0.5);

        public void Paint(DisplayList list, string text, double fontSize, Point topLeft, Color color)
            => Painted.Add(new PaintedText(text, fontSize, topLeft, color));
    }

    private static readonly Size DefaultSize = new(600, 400);

    private static void Layout(Element root)
    {
        using var host = new HeadlessRoot(FluentTest.Skin(root)) { AvailableSize = DefaultSize };
        host.UpdateLayout();
    }

    private static Rect Absolute(Element element)
    {
        double x = element.FinalRect.X, y = element.FinalRect.Y;
        for (var node = element.Parent; node is not null; node = node.Parent)
        {
            x += node.FinalRect.X;
            y += node.FinalRect.Y;
        }
        return new Rect(x, y, element.FinalRect.Width, element.FinalRect.Height);
    }

    private static Color BrushColor(Brush brush) => Assert.IsType<SolidColorBrush>(brush).Color;

    private static TextBlock Text(string text, double fontSize = 14)
    {
        var block = new TextBlock { FontSize = fontSize };
        block.AddRun(new TextRun(text));
        return block;
    }

    [Fact]
    public void Build_FillsSurfaceAndBalancesScopes()
    {
        var root = new StackPanel();
        Layout(root);

        var theme = FluentTheme.Dark;
        var list = new ElementPainter(theme).Build(root, DefaultSize);

        Assert.Equal(DefaultSize, list.Size);
        var surface = Assert.IsType<FillRect>(list.Commands[0]);
        Assert.Equal(new Rect(0, 0, DefaultSize.Width, DefaultSize.Height), surface.Rect);
        Assert.Equal(theme.Surface, BrushColor(surface.Brush));
        Assert.Empty(list.Validate());
    }

    [Fact]
    public void Build_Button_PaintsThemedChromeAndCenteredLabel()
    {
        var root = new StackPanel();
        var button = new Button { Label = "OK" };
        root.Children.Add(button);
        Layout(root);

        var theme = FluentTheme.Dark;
        var text = new FakeTextPainter();
        var list = new ElementPainter(theme, text).Build(root, DefaultSize);

        var rect = Absolute(button);
        var body = list.Commands.OfType<FillRoundedRect>().Single();
        Assert.Equal(rect, body.Rect);
        Assert.Equal(theme.ButtonRadius, body.Radius);
        Assert.Equal(theme.ButtonBackground, BrushColor(body.Brush));

        var label = Assert.Single(text.Painted);
        Assert.Equal("OK", label.Text);
        Assert.Equal(theme.ButtonForeground, label.Color);
        Assert.InRange(label.Origin.X, rect.X, rect.X + rect.Width);
        Assert.InRange(label.Origin.Y, rect.Y, rect.Y + rect.Height);

        Assert.Empty(list.Validate());
    }

    [Fact]
    public void Build_PressedButton_UsesPressedColor()
    {
        var root = new StackPanel();
        var button = new Button { Label = "OK" };
        root.Children.Add(button);
        Layout(root);

        var theme = FluentTheme.Dark;
        var painter = new ElementPainter(theme, new FakeTextPainter());

        // Keep the pointer down to exercise the theme's pressed-state rule.
        var input = new InputRouter(root);
        input.PointerPress(new Point(
            button.FinalRect.X + button.FinalRect.Width / 2,
            button.FinalRect.Y + button.FinalRect.Height / 2));

        var list = painter.Build(root, DefaultSize);
        var body = list.Commands.OfType<FillRoundedRect>().Single();
        Assert.Equal(theme.ButtonPressedBackground, BrushColor(body.Brush));
        Assert.True(button.IsPressed);
    }

    [Fact]
    public void Build_CheckBox_CheckedPaintsCheckMark()
    {
        var root = new StackPanel();
        var checkBox = new CheckBox { Label = "enable", Checked = true };
        root.Children.Add(checkBox);
        Layout(root);

        var theme = FluentTheme.Dark;
        var text = new FakeTextPainter();
        var list = new ElementPainter(theme, text).Build(root, DefaultSize);

        var box = list.Commands.OfType<FillRoundedRect>().Single();
        Assert.Equal(theme.Accent, BrushColor(box.Brush));
        Assert.Equal(theme.CheckBoxRadius, box.Radius);
        Assert.Equal(box.Rect.Width, box.Rect.Height);

        var check = Assert.Single(list.Commands.OfType<StrokePath>());
        Assert.Equal(theme.OnAccent, BrushColor(check.Brush));

        var label = Assert.Single(text.Painted);
        Assert.Equal("enable", label.Text);
        Assert.Equal(theme.Foreground, label.Color);
        Assert.True(label.Origin.X >= box.Rect.X + box.Rect.Width, "label must sit right of the box");

        Assert.Empty(list.Validate());
    }

    [Fact]
    public void Build_CheckBox_UncheckedPaintsControlChrome()
    {
        var root = new StackPanel();
        var checkBox = new CheckBox { Label = "enable" };
        root.Children.Add(checkBox);
        Layout(root);

        var theme = FluentTheme.Dark;
        var list = new ElementPainter(theme, new FakeTextPainter()).Build(root, DefaultSize);

        var box = list.Commands.OfType<FillRoundedRect>().Single();
        Assert.Equal(theme.ControlAltBackground, BrushColor(box.Brush));

        var border = Assert.Single(list.Commands.OfType<StrokePath>());
        Assert.Equal(theme.ControlStrongBorder, BrushColor(border.Brush));
        Assert.Equal(theme.BorderWidth, border.Width);
        Assert.DoesNotContain(list.Commands.OfType<StrokePath>(), s => s.Brush is SolidColorBrush { Color: var color } && color == theme.OnAccent);
    }

    [Fact]
    public void Build_TextBlock_UsesExplicitForegroundAtAnyFontSize()
    {
        var root = new StackPanel();
        root.Children.Add(Text("Title", 20));
        var hint = Text("hint", 12);
        hint.Foreground = new(120, 130, 140);
        root.Children.Add(hint);
        Layout(root);

        var theme = FluentTheme.Dark;
        var text = new FakeTextPainter();
        new ElementPainter(theme, text).Build(root, DefaultSize);

        Assert.Equal(2, text.Painted.Count);
        Assert.Equal(theme.Foreground, text.Painted[0].Color);
        Assert.Equal(new Color(120, 130, 140), text.Painted[1].Color);
        Assert.True(text.Painted[1].Origin.Y > text.Painted[0].Origin.Y);
    }

    [Fact]
    public void Build_ClipToBounds_PushesClipAroundChildren()
    {
        var root = new StackPanel();
        var inner = new StackPanel { ClipToBounds = true };
        var button = new Button { Label = "clip me" };
        inner.Children.Add(button);
        root.Children.Add(inner);
        Layout(root);

        var list = new ElementPainter(FluentTheme.Dark, new FakeTextPainter()).Build(root, DefaultSize);

        var innerRect = Absolute(inner);
        var buttonRect = Absolute(button);
        var clips = list.Commands.OfType<PushClip>().ToList();
        Assert.Contains(clips, clip => clip.Rect == innerRect);

        int clipIndex = list.Commands.FindIndex(c => c is PushClip push && push.Rect == innerRect);
        int fillIndex = list.Commands.FindIndex(clipIndex, c => c is FillRoundedRect fill && fill.Rect == buttonRect);
        int popIndex = list.Commands.FindIndex(fillIndex, c => c is PopClip);
        Assert.True(clipIndex >= 0 && fillIndex > clipIndex && popIndex > fillIndex);
        Assert.Empty(list.Validate());
    }

    [Fact]
    public void Build_FocusedButton_DrawsFocusRingAroundControl()
    {
        var root = new StackPanel();
        var button = new Button { Label = "focus" };
        root.Children.Add(button);
        Layout(root);

        var theme = FluentTheme.Dark;
        (FocusManager.GetFor(root) ?? new FocusManager(root)).Focus(button, FocusOrigin.Keyboard);
        var list = new ElementPainter(theme, new FakeTextPainter()).Build(root, DefaultSize);

        var ring = list.Commands.OfType<StrokePath>().Single(s => s.Brush is SolidColorBrush { Color: var color } && color == theme.FocusRing && s.Width == theme.FocusRingWidth);
        Assert.Equal(theme.FocusRingWidth, ring.Width);

        var rect = Absolute(button);
        Assert.Equal(rect.X - theme.FocusRingWidth, ring.Path.Bounds.X, 3);
        Assert.Equal(rect.Y - theme.FocusRingWidth, ring.Path.Bounds.Y, 3);
        Assert.Equal(rect.Width + theme.FocusRingWidth * 2, ring.Path.Bounds.Width, 3);
        Assert.Empty(list.Validate());
    }

    [Fact]
    public void Build_AppliesDpiScaleAsSingleRootTransform()
    {
        var root = new StackPanel();
        root.Children.Add(new Button { Label = "scaled" });
        Layout(root);

        var list = new ElementPainter(FluentTheme.Dark).Build(root, DefaultSize, scale: 1.5);

        var push = Assert.IsType<PushTransform>(list.Commands[0]);
        Assert.Equal(Transform.Scale(1.5), push.Transform);
        Assert.IsType<PopTransform>(list.Commands[^1]);
        Assert.Equal(DefaultSize, list.Size); // 逻辑单位；缩放只影响设备像素
        Assert.Empty(list.Validate());
    }

    [Fact]
    public void Build_NoScale_EmitsNoTransformScope()
    {
        var root = new StackPanel();
        Layout(root);

        var list = new ElementPainter(FluentTheme.Dark).Build(root, DefaultSize, scale: 1.0);

        Assert.DoesNotContain(list.Commands, c => c is PushTransform or PopTransform);
        Assert.Empty(list.Validate());
    }

    [Fact]
    public void Build_BlockCoordinators_AreVisuallyTransparent()
    {
        bool flag = true;
        var root = new StackPanel();
        var block = new ConditionalBlock();
        block.SetCondition(() => flag);
        block.SetContent(scope => scope.AddRoot(Text("inside block", 16)));
        root.Children.Add(block);
        block.Refresh();
        Layout(root);

        var theme = FluentTheme.Dark;
        var text = new FakeTextPainter();
        var list = new ElementPainter(theme, text).Build(root, DefaultSize);

        Assert.True(block.IsVisualTransparent);
        Assert.True(new ForEachBlock<int>().IsVisualTransparent);

        // 块自身不画卡片；内容照常绘制。
        Assert.DoesNotContain(list.Commands.OfType<FillRoundedRect>(),
            f => BrushColor(f.Brush) == theme.PanelBackground);
        Assert.Contains(text.Painted, p => p.Text == "inside block");
        Assert.Empty(list.Validate());
    }

    [Fact]
    public void Build_PanelPaddingOffsetsChildren()
    {
        var root = new StackPanel { Padding = 12 };
        var button = new Button { Label = "padded" };
        root.Children.Add(button);
        Layout(root);

        var list = new ElementPainter(FluentTheme.Dark).Build(root, DefaultSize);
        var body = list.Commands.OfType<FillRoundedRect>().Single();
        Assert.Equal(12, body.Rect.X, 3);
        Assert.Equal(12, body.Rect.Y, 3);
        // HeadlessRoot 把根排到 DesiredSize：根宽 = 子宽 + 2 * Padding
        Assert.Equal(root.FinalRect.Width - 24, body.Rect.Width, 3);
    }

    [Fact]
    public void Build_WithHarfBuzz_EmitsShapedGlyphRun()
    {
        var fontPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf");
        if (!File.Exists(fontPath)) return;

        var root = new StackPanel();
        root.Children.Add(Text("Hi", 20));
        Layout(root);

        using var shaper = new HarfBuzzTextShaper(fontPath);
        using var textPainter = new HarfBuzzTextPainter(shaper);
        var list = new ElementPainter(FluentTheme.Dark, textPainter).Build(root, DefaultSize);

        var glyphs = Assert.Single(list.Commands.OfType<DrawGlyphs>());
        Assert.Equal("Hi", glyphs.Glyphs.Text);
        Assert.Equal(20, glyphs.Glyphs.FontSize);
        Assert.NotEmpty(glyphs.Glyphs.Glyphs);
        Assert.Same(shaper.Face, glyphs.Font);
        Assert.Empty(list.Validate());
    }

    [Fact]
    public void HarfBuzzTextPainter_AsTextMeasurer_MatchesPaintMetrics()
    {
        var fontPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf");
        if (!File.Exists(fontPath)) return;

        using var shaper = new HarfBuzzTextShaper(fontPath);
        using var painter = new HarfBuzzTextPainter(shaper);
        ITextMeasurer measurer = painter;

        var layout = measurer.Measure("G2 glyphs", 18);
        var paint = painter.Measure("G2 glyphs", 18);

        Assert.True(layout.Width > 0);
        Assert.Equal(paint.Width, layout.Width, 3);
        Assert.Equal(paint.Height, layout.Height, 3);
    }

    [Fact]
    public void ScrollViewer_ForcesClip_AndPaintsThumb()
    {
        var content = new StackPanel();
        for (int i = 0; i < 30; i++) content.Children.Add(new FixedBox(400, 40));   // extent 1200，宽撑满视口
        var viewer = new ScrollViewer();
        viewer.Children.Add(content);

        var root = new HeadlessRoot(FluentTest.Skin(viewer)) { AvailableSize = new Size(400, 800) };
        root.UpdateLayout();
        viewer.ScrollToEnd();
        root.UpdateLayout();

        var list = new ElementPainter(FluentTheme.Dark).Build(viewer, new Size(400, 800));

        // 视口裁剪：即使 ClipToBounds 未开，ScrollViewer 也必须 PushClip 视口矩形。
        Assert.Contains(list.Commands, c => c is PushClip push && push.Rect == new Rect(0, 0, 400, 800));

        // Auto 模式初始显示 2px 指示条；滚动到末端时贴合实际轨道底部。
        var thumb = Assert.Single(list.Commands.OfType<FillRoundedRect>(),
            f => Math.Abs(f.Rect.Width - 2) < 0.5);
        Assert.True(viewer.TryGetScrollBarGeometry(false, out var geometry));
        Assert.Equal(397, thumb.Rect.Right, 3);
        Assert.Equal(geometry.Thumb.Bottom, thumb.Rect.Bottom, 3);
    }

    [Fact]
    public void ScrollViewer_NoOverflow_NoThumb()
    {
        var content = new StackPanel();
        for (int i = 0; i < 5; i++) content.Children.Add(new FixedBox(100, 40));    // 200 < 800
        var viewer = new ScrollViewer();
        viewer.Children.Add(content);

        var root = new HeadlessRoot(FluentTest.Skin(viewer)) { AvailableSize = new Size(400, 800) };
        root.UpdateLayout();

        var list = new ElementPainter(FluentTheme.Dark).Build(viewer, new Size(400, 800));

        Assert.DoesNotContain(list.Commands, c => c is FillRoundedRect f && f.Rect.Width <= 6 && f.Rect.Height >= 24);
    }

    [Theory]
    [InlineData(ScrollBarVisibility.Auto, true)]
    [InlineData(ScrollBarVisibility.Visible, true)]
    [InlineData(ScrollBarVisibility.Hidden, false)]
    [InlineData(ScrollBarVisibility.Disabled, false)]
    public void ScrollViewer_HorizontalMode_ControlsThumb(ScrollBarVisibility mode, bool showThumb)
    {
        var viewer = new ScrollViewer { HorizontalScrollBarVisibility = mode };
        viewer.Children.Add(new FixedBox(800, 40));
        FluentTest.Skin(viewer);
        viewer.Measure(new Size(300, 100));
        viewer.Arrange(new Rect(0, 0, 300, 100));
        var list = new ElementPainter(FluentTheme.Dark).Build(viewer, new Size(300, 100));
        var thumbs = list.Commands.OfType<FillRoundedRect>().Where(f => f.Rect.Height <= 6 && f.Rect.Width >= 24);
        Assert.Equal(showThumb ? 1 : 0, thumbs.Count());
        Assert.Empty(list.Validate());
    }

    [Fact]
    public void ScrollViewer_PaddingIsExcludedFromContentClip()
    {
        var viewer = new ScrollViewer { Padding = 10 };
        viewer.Children.Add(new FixedBox(300, 600));
        FluentTest.Skin(viewer);
        viewer.Measure(new Size(300, 100));
        viewer.Arrange(new Rect(0, 0, 300, 100));
        viewer.ScrollToVerticalOffset(25);
        viewer.Arrange(new Rect(0, 0, 300, 100));
        var list = new ElementPainter(FluentTheme.Dark).Build(viewer, new Size(300, 100));
        Assert.Contains(list.Commands, command => command is PushClip { Rect: var rect } && rect == new Rect(10, 10, 280, 80));
        Assert.Empty(list.Validate());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScrollViewer_VisibleWithoutOverflow_ShowsTracksWithoutThumbs(bool empty)
    {
        var viewer = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Visible,
            VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
        };
        if (!empty) viewer.Children.Add(new FixedBox(40, 30));
        FluentTest.Skin(viewer);
        viewer.Measure(new Size(300, 100));
        viewer.Arrange(new Rect(0, 0, 300, 100));
        var list = new ElementPainter(FluentTheme.Dark).Build(viewer, new Size(300, 100));
        // Fluent retains disabled tracks and arrows, but hides thumbs when there is no scrollable content.
        var fills = list.Commands.OfType<FillRoundedRect>().ToArray();
        Assert.Equal(2, fills.Length);
        Assert.Contains(fills, fill => fill.Rect == new Rect(288, 0, 12, 88));
        Assert.Contains(fills, fill => fill.Rect == new Rect(0, 88, 288, 12));
        Assert.Empty(list.Validate());
    }

    [Fact]
    public void ZeroSizeClip_IsKeptForOverflowingChildren()
    {
        var panel = new StackPanel { ClipToBounds = true };
        panel.Children.Add(new Button { Width = 200, Height = 40 });
        panel.Measure(new Size(0, 0));
        panel.Arrange(new Rect(10, 10, 0, 0));
        var list = new ElementPainter(FluentTheme.Dark).Build(panel, new Size(300, 100));
        Assert.Contains(list.Commands, command => command is PushClip { Rect: var rect } && rect == new Rect(10, 10, 0, 0));
        Assert.Empty(list.Validate());
    }

    /// <summary>固定期望尺寸的探针元素（绕过 Measure 递归）。</summary>
    private sealed class FixedBox : Panel
    {
        private readonly Size _size;
        public FixedBox(double width, double height) => _size = new Size(width, height);

        protected override Size MeasureCore(Size available) => _size;

        protected override void ArrangeCore(Rect final)
        {
        }
    }
}
