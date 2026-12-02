using BubuUI.Compiler.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;
namespace BubuUI.Compiler.Tests;

public class BssTests
{
    private sealed class Input(string path, string text) : AdditionalText
    {
        public override string Path => path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }
    internal static (GeneratorRunResult Result, Compilation Output, string Code) Compile(string style = "", string ui = "", string source = "",
        CSharpParseOptions? parseOptions = null)
    {
        if (ui.Length > 0 && !ui.Contains("@namespace")) ui = "@namespace Example\n" + ui;
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p)).ToList();
        refs.Add(MetadataReference.CreateFromFile(typeof(Element).Assembly.Location));
        refs.Add(MetadataReference.CreateFromFile(typeof(Rendering.StyleRegistry).Assembly.Location));
        var compilation = CSharpCompilation.Create("StyleProbe" + Guid.NewGuid().ToString("N"),
            string.IsNullOrEmpty(source) && parseOptions is null ? [] : [CSharpSyntaxTree.ParseText(source, parseOptions)], refs, new(OutputKind.DynamicallyLinkedLibrary));
        var files = new List<AdditionalText>();
        if (style.Length > 0) files.Add(new Input("app.bss", "@class TestStyles\n" + style));
        if (ui.Length > 0) files.Add(new Input("Probe.bui", ui));
        GeneratorDriver driver = CSharpGeneratorDriver.Create([new TemplateGenerator().AsSourceGenerator()], files, parseOptions: parseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        var result = Assert.Single(driver.GetRunResult().Results);
        Assert.Null(result.Exception);
        return (result, output, string.Join("\n", result.GeneratedSources.Select(s => s.SourceText.ToString())));
    }
    internal static string Success(string style = "", string ui = "", string source = "")
    {
        var (result, output, code) = Compile(style, ui, source);
        Assert.Empty(result.Diagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
        Assert.Empty(output.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
        Assert.DoesNotContain("Visual.", code);
        Assert.DoesNotContain(".Define(", code);
        return code;
    }
    [Theory]
    [InlineData("")]
    [InlineData("@using BubuUI.Elements\n")]
    [InlineData("@namespace Example\n")]
    public void DirectivesDoNotChangeClassPropertyIdentity(string prefix)
    {
        var code = Success(prefix + ".x { Background: #123456; }");
        Assert.Contains("global::BubuUI.Element.BackgroundProperty", code);
    }
    [Theory]
    [InlineData("Background: #123456;", "BackgroundProperty")]
    [InlineData("Background: theme(#111111, #ffffff);", "BackgroundProperty")]
    [InlineData("CornerRadius: theme(2, 4);", "CornerRadiusProperty")]
    [InlineData("Width: 25;", "WidthProperty")]
    [InlineData("FocusVisualMode: Outline;", "FocusVisualModeProperty")]
    public void AllThreeEntryPointsUseTheSameProperty(string declaration, string field)
    {
        var sheet = Success(".x { " + declaration + " }");
        var block = Success(ui: "@using BubuUI.Elements\n@style { .x { " + declaration + " } }\n<Border Class=\"x\" />");
        var inline = Success(ui: "@using BubuUI.Elements\n<Border Style=\"" + declaration + "\" />");
        foreach (var code in new[] {sheet, block, inline}) Assert.Contains("global::BubuUI.Element." + field, code);
        Assert.Contains("ApplyLocal", inline);
    }
    [Theory]
    [InlineData("Background: 12;")]
    [InlineData("Width: #ffffff;")]
    [InlineData("Width: 16px;")]
    [InlineData("Missing: 1;")]
    [InlineData("background: #ffffff;")]
    [InlineData("FocusVisualMode: NotAMember;")]
    public void InvalidDeclarationsFailAllEntryPoints(string declaration)
    {
        var results = new[] {
            Compile(".x { " + declaration + " }"),
            Compile(ui: "@using BubuUI.Elements\n@style { .x { " + declaration + " } }\n<Border Class=\"x\" />"),
            Compile(ui: "@using BubuUI.Elements\n<Border Style=\"" + declaration + "\" />")
        };
        foreach (var (result, _, _) in results) Assert.Contains(result.Diagnostics, d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
    }
    [Fact]
    public void ClassOnlyRulesCannotWriteDerivedProperties()
    {
        Assert.Contains(Compile(".x { FontSize: 14; }").Result.Diagnostics, d => d.GetMessage().Contains("not a styled property"));
        Assert.Contains("TextBlock.FontSizeProperty", Success("@using BubuUI.Elements\nTextBlock.x { FontSize: 14; }"));
        Assert.Contains("TextBlock.FontSizeProperty", Success(ui: "@using BubuUI.Elements\n<TextBlock Style=\"FontSize: 14\" />"));
    }
    [Fact]
    public void ScopedStylesResolveHostImportsAndNamespace()
    {
        var code = Success(ui: "@namespace Example\n@using BubuUI.Elements\n@style { TextBlock.note { FontSize: 14; } }\n<TextBlock Class=\"note\" />");
        Assert.DoesNotContain("Probe__note", code);
        Assert.Contains("TextBlock.FontSizeProperty", code);
    }
    [Fact]
    public void StructuralSelectorsDoNotInjectSyntheticClasses()
    {
        var code = Success("@using BubuUI.Elements\n.panel { > Button { Width: 20; } TextBlock.note { FontSize: 14; } }");
        Assert.Contains("MatchesAncestor", code);
        Assert.DoesNotContain("panel__button", code);
    }
    [Fact]
    public void VariablesAndRegisteredStatesAreTypedAtUseSites()
    {
        var code = Success("$size: 12; @states { busy; } .x { Width: $size; &:busy { Width: 24; } }");
        Assert.Contains("PseudoStatesRegistry.Register(\"busy\")", code);
        Assert.Contains(Compile("$x: 12; .a { Background: $x; }").Result.Diagnostics, d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
        Assert.Contains(Compile(".a { Width: $missing; }").Result.Diagnostics, d => d.GetMessage().Contains("Undefined variable"));
    }
    [Theory]
    [InlineData("transition: Background 100ms Linear;")]
    [InlineData("@transition Background { Duration: 100ms; Easing: Linear; }")]
    public void StaticAndThemeValuesShareAnAnimatedProperty(string transition)
    {
        var code = Success(".x { Background: #000000; " + transition + " &:hover { Background: theme(#ffffff, #111111); } }");
        Assert.Contains("ThemeSetter.Transition(global::BubuUI.Element.BackgroundProperty", code);
        Assert.DoesNotContain("ResourceProperty", code);
    }
    [Theory]
    [InlineData("transition: Width 100ms Linear;")]
    [InlineData("transition: Background -1ms Linear;")]
    [InlineData("transition: Background 100ms Unknown;")]
    [InlineData("@transition Background { Duration: 1ms; Duration: 2ms; }")]
    public void InvalidTransitionsAreRejected(string declaration)
        => Assert.Contains(Compile(".x { " + declaration + " }").Result.Diagnostics, d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
    [Theory]
    [InlineData("@states { hover; }")]
    [InlineData(".x:unknown { Width: 2; }")]
    [InlineData(".x { Width: 2;")]
    [InlineData(".x { Width: 2 }")]
    [InlineData("@namespace A\n@namespace B\n.x { Width: 2; }")]
    public void MalformedStylesHaveSourceDiagnostics(string source)
    {
        var result = Compile(source).Result;
        Assert.Contains(result.Diagnostics, d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error && d.Location.GetLineSpan().Path == "app.bss");
    }
    [Fact]
    public void InlineResourceIsCheckedAgainstTargetTypeAndHostScope()
    {
        const string source = "namespace Demo { public static class Palette { public static readonly BubuUI.ThemeResource<BubuUI.UiColor> Accent = new(e => new(1,2,3)); } }";
        var code = Success(ui: "@namespace Demo\n@using BubuUI.Elements\n<Border Style=\"Background: resource(Palette.Accent)\" />", source: source);
        Assert.Contains("global::Demo.Palette.Accent.Resolve", code);
        var bad = Compile(ui: "@namespace Demo\n@using BubuUI.Elements\n<Border Style=\"Width: resource(Palette.Accent)\" />", source: source);
        Assert.Contains(bad.Result.Diagnostics, d => d.GetMessage().Contains("requires"));
    }

    private const string TemplateSource = """
        namespace Demo {
            public sealed class ButtonSkin : BubuUI.ControlTemplate<BubuUI.Elements.Button> {
                protected override BubuUI.TemplateInstance Build(BubuUI.Elements.Button owner) => new(new BubuUI.Elements.Border());
            }
        }
        """;
    [Fact]
    public void NamedThemesAreAvailableToAllStyleEntryPoints()
    {
        const string sheet = "@using BubuUI.Elements\n@using Demo\n@theme Accent for Button { Template: template(ButtonSkin); }\nButton { Theme: resource(TestStyles.Accent); }";
        var code = Success(sheet, "@namespace Demo\n@using BubuUI.Elements\n@style { Button { Theme: resource(TestStyles.Accent); } }\n<Button Style=\"Theme: resource(TestStyles.Accent)\" />", TemplateSource);
        Assert.Contains("global::TestStyles.Accent", code);
        var bad = Compile(sheet, "@namespace Demo\n@using BubuUI.Elements\n<Border Style=\"Theme: resource(TestStyles.Accent)\" />", TemplateSource);
        Assert.Contains(bad.Result.Diagnostics, d => d.GetMessage().Contains("incompatible"));
    }
    [Fact]
    public void TemplateValuesAreCheckedAtAllStyleEntryPoints()
    {
        Success("@using BubuUI.Elements\n@using Demo\nButton { Template: template(ButtonSkin); }", source: TemplateSource);
        Success(ui: "@namespace Demo\n@using BubuUI.Elements\n@style { Button { Template: template(ButtonSkin); } }\n<Button Style=\"Template: template(ButtonSkin)\" />", source: TemplateSource);
        var invalid = Compile(ui: "@namespace Demo\n@using BubuUI.Elements\n<Border Style=\"Template: template(ButtonSkin)\" />", source: TemplateSource);
        Assert.Contains(invalid.Result.Diagnostics, d => d.GetMessage().Contains("incompatible"));
    }
    [Fact]
    public void QuotedValuesKeepDollarSignsAndCommas()
    {
        var code = Success("@using BubuUI.Elements\nButton { Label: theme(\"$price, dark\", \"$price, light\"); }");
        Assert.Contains("$price, dark", code);
        Assert.Contains("$price, light", code);
    }

    [Fact]
    public void NestedClassDeclarationsAndInlineTransitionBlocksUseSharedSyntax()
    {
        Success(ui: "@using BubuUI.Elements\n@style { .panel { > Border.inner { Width: 20; } } }\n<StackPanel Class=\"panel\"><Border Class=\"inner\" /></StackPanel>");
        Success(ui: "@using BubuUI.Elements\n<Border Style=\"@transition Background { Duration: 100ms; Easing: Linear; }\" />");
    }

    [Fact]
    public void ScopedTemplateSelectorsKeepPublicPartClassNames()
    {
        var code = Success(ui: "@using BubuUI.Elements\n@style { Button /template/ Border.chrome { CornerRadius: 9; } }\n<Button />");
        Assert.Contains("Contains(p.Classes, \"chrome\")", code);
        Assert.DoesNotContain("Probe__chrome", code);
    }

    [Fact]
    public void EmptyInlineStyleIsAnEmptyDeclarationList()
        => Success(ui: "@using BubuUI.Elements\n<Border Style=\" \" />");
}
