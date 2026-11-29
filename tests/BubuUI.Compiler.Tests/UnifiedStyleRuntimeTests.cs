using BubuUI.Elements;
using BubuUI.Rendering;
using Xunit;
namespace BubuUI.Compiler.Tests;

public class UnifiedStyleRuntimeTests
{
    private static System.Reflection.Assembly Load(string style, string ui)
    {
        var (result, output, _) = BssTests.Compile(style, ui);
        Assert.Empty(result.Diagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
        using var stream = new MemoryStream();
        var emitted = output.Emit(stream);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));
        return System.Reflection.Assembly.Load(stream.ToArray());
    }
    private sealed class Palette(bool light) : IElementThemeDefaults
    {
        public bool IsLight => light;
        public T GetDefault<T>(Element e, StyledProperty<T> p) => p.DefaultValue;
    }

    [Fact]
    public void ScopedStackPanelBackgroundIsPaintedAndUpdatesCachedFrames()
    {
        var assembly = Load("", """
            @namespace Example
            @using BubuUI
            @using BubuUI.Elements
            <Window Title="BubuApp" Width="800" Height="600">
                <StackPanel Class="MyStackPanel" Padding="24" Gap="16">
                    <TextBlock FontSize="28">Welcome to BubuUI</TextBlock>
                    <TextBlock>Count: {count}</TextBlock>
                    <Button OnClick={Test}>Click me</Button>
                </StackPanel>
            </Window>
            @code {
                private int count;
                public void Test() { count++; }
            }
            @style { StackPanel.MyStackPanel { Background: #ff0000; } }
            """);
        var previous = Styling.Provider;
        try
        {
            Styling.Provider = new StyleRegistry();
            using var component = (Window)Activator.CreateInstance(assembly.GetType("Example.Probe")!)!;
            using var host = new HeadlessRoot(component) { AvailableSize = new Size(800, 600) };
            host.UpdateLayout();
            var panel = Assert.IsType<StackPanel>(component.Content);
            Assert.Equal(new UiColor(255, 0, 0), panel.Background);

            var painter = new ElementPainter();
            var red = new Color(255, 0, 0);
            AssertBackground(painter.Build(panel, host.AvailableSize), red);
            AssertBackground(painter.Build(panel, host.AvailableSize), red);
            Assert.Equal(0, painter.LastBuildStats.Repainted);

            panel.Background = new UiColor(0, 255, 0);
            AssertBackground(painter.Build(panel, host.AvailableSize), new Color(0, 255, 0));

            void AssertBackground(DisplayList list, Color expected)
            {
                var fill = Assert.Single(list.Commands.OfType<FillRoundedRect>());
                Assert.Equal(expected, Assert.IsType<SolidColorBrush>(fill.Brush).Color);
                Assert.Equal(panel.FinalRect, fill.Rect);
            }
        }
        finally { Styling.Provider = previous; }
    }

    [Fact]
    public void InlineDynamicValueSharesLocalIdentityAndReevaluatesOnThemeChange()
    {
        using var element = new Border();
        element.SetThemeDefaults(new Palette(false));
        ThemeSetter.Dynamic(Element.BackgroundProperty, e => e.IsLightTheme ? new UiColor(10, 20, 30) : new UiColor(40, 50, 60)).ApplyLocal(element);
        Assert.Equal(new UiColor(40, 50, 60), element.Background);
        element.SetThemeDefaults(new Palette(true));
        Assert.Equal(new UiColor(10, 20, 30), element.Background);
        element.Background = new(1, 2, 3);
        element.SetThemeDefaults(new Palette(false));
        Assert.Equal(new UiColor(1, 2, 3), element.Background);
        element.ClearLocalValue(Element.BackgroundProperty);
        Assert.Equal(UiColor.Transparent, element.Background);
    }
    [Fact]
    public void ScopedRulesUseTheActiveRegistryAndDoNotAffectOtherComponents()
    {
        var assembly = Load("", "@namespace Example\n@using BubuUI.Elements\n@style { Border { Background: #123456; } }\n<Border />");
        var previous = Styling.Provider;
        try
        {
            var registry = new StyleRegistry(); Styling.Provider = registry;
            using var component = (Element)Activator.CreateInstance(assembly.GetType("Example.Probe")!)!;
            using var host = new HeadlessRoot(component); host.UpdateLayout();
            Assert.Equal(new UiColor(0x12, 0x34, 0x56), component.Background);
            using var unrelated = new Border(); registry.ApplyRules(unrelated);
            Assert.Equal(UiColor.Transparent, unrelated.Background);
            // A second provider gets its own module installation.
            Styling.Provider = new StyleRegistry();
            using var second = (Element)Activator.CreateInstance(component.GetType())!;
            using var secondHost = new HeadlessRoot(second); secondHost.UpdateLayout();
            Assert.Equal(component.Background, second.Background);
        }
        finally { Styling.Provider = previous; }
    }
    [Fact]
    public void DynamicClassResolvesLocalNamesAndRemovesOldRuleValues()
    {
        var assembly = Load("", """
            @namespace Example
            @using BubuUI.Elements
            @style { .hot { Background: #ff0000; } }
            <Border Class={choice} />
            @code { public string choice = "hot"; }
            """);
        var previous = Styling.Provider;
        try
        {
            Styling.Provider = new StyleRegistry();
            using var component = (Element)Activator.CreateInstance(assembly.GetType("Example.Probe")!)!;
            using var host = new HeadlessRoot(component); host.UpdateLayout();
            Assert.Equal(new UiColor(255, 0, 0), component.Background);
            component.GetType().GetField("choice")!.SetValue(component, "");
            component.Invalidate(); host.UpdateLayout();
            Assert.Equal(UiColor.Transparent, component.Background);
        }
        finally { Styling.Provider = previous; }
    }
    [Fact]
    public void CompiledInlineThemeAndExternalLocalUseTheSameField()
    {
        var assembly = Load("", "@namespace Example\n@using BubuUI.Elements\n<Border Style=\"Background: theme(#112233, #445566)\" />");
        using var component = (Element)Activator.CreateInstance(assembly.GetType("Example.Probe")!)!;
        component.SetThemeDefaults(new Palette(false));
        using var host = new HeadlessRoot(component); host.UpdateLayout();
        Assert.Equal(new UiColor(0x11, 0x22, 0x33), component.Background);
        component.SetThemeDefaults(new Palette(true));
        Assert.Equal(new UiColor(0x44, 0x55, 0x66), component.Background);
        component.Background = new(1, 2, 3);
        component.SetThemeDefaults(new Palette(false));
        Assert.Equal(new UiColor(1, 2, 3), component.Background);
    }

    [Fact]
    public void TemplatePartsKeepBothExplicitTemplateRulesAndScopedRules()
    {
        var registry = new StyleRegistry();
        var previous = Styling.Provider;
        try
        {
            Styling.Provider = registry;
            registry.AddRule(e => e is Button, e => e is Border, 10, ThemeSetter.Value(Element.BackgroundProperty, new UiColor(1, 2, 3)));
            registry.AddScopedRule(typeof(UnifiedStyleRuntimeTests), e => e is Border, null, 1, ThemeSetter.Value(Element.CornerRadiusProperty, 7d));
            using var owner = new Button { Template = new FuncControlTemplate<Button>(_ =>
            {
                var part = new Border(); part.AddStyleScope(typeof(UnifiedStyleRuntimeTests));
                return new TemplateInstance(part);
            }) };
            using var host = new HeadlessRoot(owner); host.UpdateLayout();
            var part = Assert.IsType<Border>(owner.TemplateRoot);
            registry.ApplyRules(part);
            Assert.Equal(new UiColor(1, 2, 3), part.Background);
            Assert.Equal(7d, part.CornerRadius);
            registry.ApplyTemplateStyles(owner);
            Assert.Equal(new UiColor(1, 2, 3), part.Background);
            Assert.Equal(7d, part.CornerRadius);
        }
        finally { Styling.Provider = previous; }
    }

    [Fact]
    public void TemplateAuthoredScopedRulesMergeWithApplicationTemplateRules()
    {
        var assembly = Load("", "@namespace Example\n@using BubuUI.Elements\n@template Button\n@style { Border { Background: #123456; } }\n<Border />");
        var previous = Styling.Provider;
        try
        {
            var registry = new StyleRegistry(); Styling.Provider = registry;
            registry.AddRule(e => e is Button, p => p is Border, 10, ThemeSetter.Value(Element.CornerRadiusProperty, 9d));
            using var button = new Button { Template = (ControlTemplate)Activator.CreateInstance(assembly.GetType("Example.Probe")!)! };
            using var host = new HeadlessRoot(button); host.UpdateLayout();
            Assert.Equal(new UiColor(0x12, 0x34, 0x56), button.TemplateRoot!.Background);
            Assert.Equal(9d, button.TemplateRoot.CornerRadius);
            using var unrelated = new Border(); registry.ApplyRules(unrelated);
            Assert.Equal(UiColor.Transparent, unrelated.Background);
        }
        finally { Styling.Provider = previous; }
    }
}
