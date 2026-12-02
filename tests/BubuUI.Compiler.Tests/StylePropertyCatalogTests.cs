using BubuUI.TestKit;
using Xunit;
namespace BubuUI.Compiler.Tests;

public class StylePropertyCatalogTests
{
    [Fact]
    public void CommonAppearanceUsesTheElementPropertyIdentity()
    {
        var catalog = UiTestCatalogs.BuiltIn();
        foreach (var tag in new[] {"Button", "Border", "TextBlock"})
        {
            var type = catalog.Resolve(tag).Element!;
            Assert.Equal("global::BubuUI.Element", type.Properties["Background"].DeclaringTypeName);
            Assert.Equal("global::BubuUI.Element", type.Properties["CornerRadius"].DeclaringTypeName);
        }
    }
    [Fact]
    public void CustomStyledPropertiesNeedNoSeparateStyleCatalog()
    {
        const string source = """
            using BubuUI;
            namespace Demo;
            public enum Tone { Neutral, Success }
            public class Badge : BubuUI.Elements.Button {
                public static readonly UiProperty<Tone> ToneProperty = UiProperty<Tone>.Register<Badge>("Tone", Tone.Neutral, options: new PropertyOptions());
                public Tone Tone { get => GetValue(ToneProperty); set => SetValue(ToneProperty, value); }
                public string Ordinary { get; set; } = "";
            }
            """;
        var code = BssTests.Success("@using Demo\nBadge.x { Tone: Success; }", source: source);
        Assert.Contains("global::Demo.Badge.ToneProperty", code);
        Assert.Contains("global::Demo.Tone.Success", code);
        var invalid = BssTests.Compile("@using Demo\nBadge.x { Ordinary: hello; }", source: source);
        Assert.Contains(invalid.Result.Diagnostics, d => d.GetMessage().Contains("not a styled property"));
    }
}
