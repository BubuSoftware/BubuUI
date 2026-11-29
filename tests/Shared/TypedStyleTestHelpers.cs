using BubuUI;
using BubuUI.Elements;
namespace BubuUI.Rendering;

// Test construction helpers: every setter uses the production typed rule API and Element properties.
internal static class TypedStyleTestHelpers
{
    internal static RuleFixture Class(this StyleRegistry registry, string name, Action<RuleValues> build)
        => new RuleFixture(registry, name).Add(PseudoStates.None, build);
    internal static UiColor Ui(Color c) => new(c.R, c.G, c.B, c.A);
    internal static Color Color(UiColor c) => new(c.R, c.G, c.B, c.A);
}
internal sealed class RuleFixture(StyleRegistry registry, string name)
{
    internal RuleFixture Add(PseudoStates state, Action<RuleValues> build)
    {
        var values = new RuleValues(); build(values);
        registry.AddRule(e => e.Classes.Contains(name) && (e.PseudoStates & state) == state, null, values.Setters.ToArray());
        return this;
    }
    public RuleFixture Hover(Action<RuleValues> build) => Add(PseudoStates.Hover, build);
    public RuleFixture Pressed(Action<RuleValues> build) => Add(PseudoStates.Pressed, build);
    public RuleFixture Focus(Action<RuleValues> build) => Add(PseudoStates.Focused, build);
    public RuleFixture FocusWithin(Action<RuleValues> build) => Add(PseudoStates.FocusWithin, build);
    public RuleFixture FocusVisible(Action<RuleValues> build) => Add(PseudoStates.FocusVisible, build);
    public RuleFixture Disabled(Action<RuleValues> build) => Add(PseudoStates.Disabled, build);
    public RuleFixture State(PseudoStates state, Action<RuleValues> build) => Add(state, build);
}
internal sealed class RuleValues
{
    internal List<ThemeSetter> Setters { get; } = [];
    public RuleValues Set<T>(StyledProperty<T> property, T value) { Setters.Add(ThemeSetter.Value(property, value)); return this; }
    public RuleValues Background(Color c) => Set(Element.BackgroundProperty, TypedStyleTestHelpers.Ui(c));
    public RuleValues Foreground(Color c) => Set(Element.ForegroundProperty, TypedStyleTestHelpers.Ui(c));
    public RuleValues Background(TestPalette colors) { Setters.Add(ThemeSetter.Dynamic(Element.BackgroundProperty, e => TypedStyleTestHelpers.Ui(colors.Resolve(e.IsLightTheme)))); return this; }
    public RuleValues CornerRadius(double value) => Set(Element.CornerRadiusProperty, value);
    public RuleValues Padding(double value) => Set(Panel.PaddingProperty, value);
    public RuleValues FocusRingOffset(double value) => Set(Element.FocusRingOffsetProperty, value);
    public RuleValues FocusRingColor(Color value) => Set(Element.FocusRingColorProperty, TypedStyleTestHelpers.Ui(value));
    public RuleValues FocusRingWidth(double value) => Set(Element.FocusRingWidthProperty, value);
    public RuleValues Transition<T>(StyledProperty<T> property, TransitionSpec spec) { Setters.Add(ThemeSetter.Transition(property, spec)); return this; }
}
internal readonly record struct TestPalette(Color Dark, Color Light)
{
    public Color Resolve(bool light) => light ? Light : Dark;
    public Color Resolve(ElementTheme theme) => Resolve(theme.IsLight);
}
internal static class TestAppearance
{
    public static Color GetBackground(Element e) => TypedStyleTestHelpers.Color(e.Background);
    public static Color GetForeground(Element e) => TypedStyleTestHelpers.Color(e.Foreground);
    public static double GetCornerRadius(Element e) => e.CornerRadius;
    public static double GetFocusRingWidth(Element e) => e.FocusRingWidth;
    public static Color GetFocusRingColor(Element e) => TypedStyleTestHelpers.Color(e.FocusRingColor);
    public static void SetBackground(Element e, Color? color) { if (color is { } c) e.Background = TypedStyleTestHelpers.Ui(c); else e.ClearLocalValue(Element.BackgroundProperty); }
    public static void SetBackgroundResource(Element e, TestPalette colors) => e.SetResourceValue(Element.BackgroundProperty, element => TypedStyleTestHelpers.Ui(colors.Resolve(element.IsLightTheme)));
    public static void SetCornerRadius(Element e, double value) => e.CornerRadius = value;
    public static void SetFocusRingWidth(Element e, double value) => e.FocusRingWidth = value;
    public static void SetFocusRingOffset(Element e, double value) => e.FocusRingOffset = value;
    public static void SetFocusRingColor(Element e, Color color) => e.FocusRingColor = TypedStyleTestHelpers.Ui(color);
}
