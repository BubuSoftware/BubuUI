using BubuUI.Elements;
using Microsoft.CodeAnalysis;
using Xunit;

namespace BubuUI.Compiler.Tests;

public class UiPropertyGenerationTests
{
    [Fact]
    public void TemplatePropertiesMayOmitPartialWithOrWithoutAnInitializer()
    {
        var code = BssTests.Success(ui: """
            @namespace Example
            @using BubuUI
            @using BubuUI.Elements
            <StackPanel />
            @code {
                [UiProperty] public int Count { get; set; }
                [UiProperty] public object? Model { get; set; }
                [UiProperty(DefaultValue = "title")] public string Title { get; set; }
                [UiProperty] public partial string Explicit { get; set; } = "";
                public string Ordinary { get; set; } = "ordinary";
            }
            """);
        Assert.Contains("get => GetValue(@CountProperty)", code);
        Assert.Contains("get => GetValue(@TitleProperty)", code);
        Assert.DoesNotContain("OrdinaryProperty", code);
    }

    [Theory]
    [InlineData("[UiProperty] public int Bad { get => 1; set { } }")]
    [InlineData("[UiProperty] public int Bad { get; init; }")]
    [InlineData("[UiProperty] public static int Bad { get; set; }")]
    public void TemplateShorthandStillRejectsUnsupportedAccessors(string member)
    {
        var ui = "@namespace Example\n@using BubuUI\n@using BubuUI.Elements\n<StackPanel />\n@code { " + member + " }";
        Assert.Contains(BssTests.Compile(ui: ui).Result.Diagnostics, d => d.Id == "EUI080");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TemplateInitializerLoweringUsesTheProjectsConditionalSymbols(bool debug)
    {
        var options = Microsoft.CodeAnalysis.CSharp.CSharpParseOptions.Default
            .WithPreprocessorSymbols(debug ? new[] { "DEBUG" } : Array.Empty<string>());
        var (result, output, _) = BssTests.Compile(parseOptions: options, ui: """
            @namespace Example
            @using BubuUI
            @using BubuUI.Elements
            <StackPanel />
            @code {
            #if DEBUG
                [UiProperty] public string Title { get; set; } = "debug";
            #else
                [UiProperty] public string Title { get; set; } = "release";
            #endif
            }
            """);
        Assert.Empty(result.Diagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
        Assert.Empty(output.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
    }

    [Fact]
    public void TemplateInitializersHaveStableIndependentDefaultsAcrossAllReadPaths()
    {
        const string ui = """
            @namespace Example
            @using BubuUI
            @using BubuUI.Elements
            @using System.Collections.Generic
            <StackPanel><TextBlock>{Title}</TextBlock><TextBox Ref={Editor} @bind-Text={Title} /></StackPanel>
            @code {
                public TextBox Editor = null!;
                public static int Created;
                private static List<string> CreateItems() { Created++; return []; }
                [global::BubuUI.UiPropertyAttribute]
                public List<string> Items { get; set; } = CreateItems();
                [UiProperty(Styleable = true)]
                public string Title { get; set; } = "before";
                [UiProperty(Coerce = nameof(Clamp), Validate = nameof(Valid))]
                public int Count { get; set; } = -3;
                private static int Clamp(int value) => System.Math.Max(0, value);
                private static bool Valid(int value) => value < 100;
            }
            """;
        var (result, output, _) = BssTests.Compile(ui: ui);
        Assert.Empty(result.Diagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
        using var stream = new MemoryStream();
        var emit = output.Emit(stream);
        Assert.True(emit.Success, string.Join("\n", emit.Diagnostics));
        var type = System.Reflection.Assembly.Load(stream.ToArray()).GetType("Example.Probe")!;
        using var first = (StackPanel)Activator.CreateInstance(type)!;
        using var second = (StackPanel)Activator.CreateInstance(type)!;
        var items = (UiProperty<List<string>>)type.GetField("ItemsProperty")!.GetValue(null)!;
        var title = (UiProperty<string>)type.GetField("TitleProperty")!.GetValue(null)!;
        var count = (UiProperty<int>)type.GetField("CountProperty")!.GetValue(null)!;
        // Start through the property system, before any CLR getter has run.
        var original = first.GetValue(items);
        original.Add("one");
        Assert.Empty(second.GetValue(items));
        Assert.Same(original, type.GetProperty("Items")!.GetValue(first));
        first.SetValue(items, new List<string> { "replacement" });
        first.ClearLocalValue(items);
        Assert.Same(original, first.GetValue(items));
        Assert.Equal(2, type.GetField("Created")!.GetValue(null));
        Assert.Equal(0, first.GetValue(count));
        Assert.Throws<ArgumentException>(() => first.SetValue(count, 100));
        first.SetThemeDefaults(new Rendering.ElementTheme());
        Assert.Equal("before", first.GetValue(title));
        using var host = new HeadlessRoot(first);
        host.UpdateLayout();
        Assert.Equal("before", ((TextBlock)first.Children[0]).Runs.Single().Text);
        type.GetProperty("Title")!.SetValue(first, "after");
        host.UpdateLayout();
        Assert.Equal("after", ((TextBlock)first.Children[0]).Runs.Single().Text);
        first.ClearLocalValue(title);
        host.UpdateLayout();
        Assert.Equal("before", ((TextBlock)first.Children[0]).Runs.Single().Text);
        first.SetTemplateValue(title, "template");
        first.SetValue(title, "local");
        first.ClearLocalValue(title);
        Assert.Equal("template", first.GetValue(title));
        host.UpdateLayout();
        var editor = (TextBox)type.GetField("Editor")!.GetValue(first)!;
        Assert.Equal("template", editor.Text);
        editor.Text = "from child";
        host.UpdateLayout();
        Assert.Equal("from child", first.GetValue(title));
    }

    [Fact]
    public void TemplateInitializersSupportTargetTypedExpressionsAndMultipleBlocks()
    {
        BssTests.Success(ui: """
            @namespace Example
            @using BubuUI
            @using BubuUI.Elements
            <StackPanel />
            @code {
                [UiProperty] public System.Collections.Generic.List<string> Items { get; set; } = [];
                [UiProperty] public object Model { get; set; } = new();
                [UiProperty] public string? Optional { get; set; } = null;
            }
            @code {
                [UiProperty] public int Answer { get; set; } = 42;
            }
            """);
    }

    [Theory]
    [InlineData("[UiProperty(DefaultValue = 1)] public int Bad { get; set; } = 2;", "cannot be combined")]
    [InlineData("[UiProperty] public string Bad { get; set; } = null;", "Null is not")]
    [InlineData("[UiProperty] public int Bad { get; set; } = 2; private int __buiDefault_Bad;", "initializer")]
    public void InvalidTemplateInitializersReportAtTheAuthoredProperty(string member, string message)
    {
        var ui = "@namespace Example\n@using BubuUI\n@using BubuUI.Elements\n<StackPanel />\n@code { " + member + " }";
        var diagnostic = Assert.Single(BssTests.Compile(ui: ui).Result.Diagnostics, d => d.Id == "EUI080");
        Assert.Contains(message, diagnostic.GetMessage());
        Assert.Equal("Bad", ui.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length));
    }

    [Fact]
    public void InitializerExpressionErrorsMapBackToTheTemplate()
    {
        const string ui = "@namespace Example\n@using BubuUI\n@using BubuUI.Elements\n<StackPanel />\n@code { [UiProperty] public int Value { get; set; } = Missing(); }";
        var (_, output, _) = BssTests.Compile(ui: ui);
        var error = Assert.Single(output.GetDiagnostics(), d => d.Id == "CS0103");
        var mapped = error.Location.GetMappedLineSpan();
        Assert.Equal("Probe.bui", mapped.Path);
        Assert.Equal(4, mapped.StartLinePosition.Line);
        Assert.Equal(ui.Split('\n')[4].IndexOf("Missing", StringComparison.Ordinal), mapped.StartLinePosition.Character);
    }

    private const string Source = """
        #nullable enable
        using BubuUI;
        using BubuUI.Elements;
        namespace Example;
        public partial class Input : StackPanel {
            [UiProperty(DefaultValue = "")]
            public partial string Text { get; set; }
            [UiProperty(Styleable = true, Effects = PropertyEffects.Measure, Coerce = nameof(Clamp))]
            public partial double Amount { get; set; }
            private static double Clamp(double value) => System.Math.Max(0, value);
            public string Plain { get; set; } = "";
            public System.Action<string>? PlainChanged { get; set; }
        }
        """;

    [Fact]
    public void CSharpPropertiesCompileAndParticipateInBindingsAndStyles()
    {
        var code = BssTests.Success(source: Source, ui: """
            @namespace Example
            @using BubuUI.Elements
            <Input @bind-Text={name} Style="Amount: 2" />
            @code { public string name = "initial"; }
            """);
        Assert.Contains("get => GetValue(@TextProperty)", code);
        Assert.Contains("set => SetValue(@TextProperty, value)", code);
        Assert.Contains("UiBinding.TwoWay", code);
    }

    [Fact]
    public void CodeBlockPropertyUpdatesInternalExpressionWithoutParentInvalidation()
    {
        var (result, output, _) = BssTests.Compile(ui: """
            @namespace Example
            @using BubuUI
            @using BubuUI.Elements
            <StackPanel><TextBlock>{Name}</TextBlock></StackPanel>
            @code {
                [UiProperty(DefaultValue = "before")]
                public partial string Name { get; set; }
            }
            """);
        Assert.Empty(result.Diagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
        using var stream = new MemoryStream();
        var emit = output.Emit(stream);
        Assert.True(emit.Success, string.Join("\n", emit.Diagnostics));
        var assembly = System.Reflection.Assembly.Load(stream.ToArray());
        using var component = (StackPanel)Activator.CreateInstance(assembly.GetType("Example.Probe")!)!;
        using var host = new HeadlessRoot(component);
        host.UpdateLayout();
        Assert.Equal("before", ((TextBlock)component.Children[0]).Runs.Single().Text);
        component.GetType().GetProperty("Name")!.SetValue(component, "after");
        host.UpdateLayout();
        Assert.Equal("after", ((TextBlock)component.Children[0]).Runs.Single().Text);
    }

    [Fact]
    public void WindowCanDeclareFrameworkProperties()
    {
        BssTests.Success(source: """
            #nullable enable
            using BubuUI;
            public partial class MyWindow : Window {
                [UiProperty(DefaultValue = "ok")] public partial string Caption { get; set; }
            }
            """);
    }

    [Fact]
    public void NestedGenericOwnersAndNullableReferencePropertiesCompile()
    {
        BssTests.Success(source: """
            #nullable enable
            using BubuUI;
            public partial class Outer<T> where T : class {
                protected internal partial class Inner : Element {
                    [UiProperty] public partial T? Value { get; set; }
                }
            }
            """);
    }

    [Fact]
    public void UnknownManualStyleCapabilityIsDiagnosed()
    {
        var result = BssTests.Compile(source: """
            using BubuUI;
            public class Custom : Element {
                static UiPropertyOptions<int> Options() => new();
                public static readonly UiProperty<int> ValueProperty = UiProperty<int>.Register<Custom>("Value", 0, Options());
                public int Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
            }
            """).Result;
        Assert.Contains(result.Diagnostics, d => d.Id == "EUI080" && d.GetMessage().Contains("style capability"));
    }

    [Fact]
    public void GeneratedAnimationMetadataIsAvailableToStylesInTheSameCompilation()
    {
        BssTests.Success(source: """
            using BubuUI;
            namespace Example;
            public partial class Animated : Element {
                [UiProperty(Styleable = true, Effects = PropertyEffects.Paint, Animatable = true)]
                public partial double Amount { get; set; }
            }
            """, style: "@using Example\nAnimated { @transition Amount { Duration: 100ms; } }");
    }

    [Fact]
    public void CodeBlockDeclarationDiagnosticUsesAuthoredOffsets()
    {
        const string ui = "@namespace Example\n@using BubuUI\n@using BubuUI.Elements\n<StackPanel />\n@code { [UiProperty] public partial string Missing { get; set; } }";
        var diagnostic = Assert.Single(BssTests.Compile(ui: ui).Result.Diagnostics, d => d.Id == "EUI080");
        Assert.Equal("Missing", ui.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length));
    }

    [Theory]
    [InlineData("[UiProperty] public string Value { get; set; } = \"\";")]
    [InlineData("[UiProperty] public partial string Value { get; set; }")]
    [InlineData("[UiProperty(DefaultValue = 4)] public partial string Value { get; set; }")]
    [InlineData("[UiProperty] public static partial int Value { get; set; }")]
    [InlineData("[UiProperty] public partial int Value { get; init; }")]
    [InlineData("[UiProperty] public partial int Value { get; private set; }")]
    [InlineData("[UiProperty] public partial int Value { get; set; } = 3;")]
    [InlineData("[UiProperty(Coerce = nameof(Bad))] public partial int Value { get; set; } private static string Bad(int value) => \"\";")]
    [InlineData("[UiProperty(Animatable = true)] public partial int Value { get; set; }")]
    [InlineData("[UiProperty, UiIgnore] public partial int Value { get; set; }")]
    [InlineData("[UiProperty] public partial int Value { get; set; } public static int ValueProperty;")]
    public void InvalidDeclarationsHaveExplicitDiagnostics(string member)
    {
        var (result, _, _) = BssTests.Compile(source: "#nullable enable\nusing BubuUI; public partial class BadControl : Element { " + member + " }");
        Assert.Contains(result.Diagnostics, d => d.Id == "EUI080");
    }

    [Fact]
    public void OrdinaryPropertyRemainsAValidInputButCannotBeTwoWayBound()
    {
        BssTests.Success(source: Source, ui: "@namespace Example\n<Input Plain={name} />\n@code { string name = \"\"; }");
        var result = BssTests.Compile(source: Source, ui: "@namespace Example\n<Input @bind-Plain={name} />\n@code { string name = \"\"; }").Result;
        Assert.Contains(result.Diagnostics, d => d.Id == "EUI040" && d.GetMessage().Contains("UiProperty"));
    }

    [Fact]
    public void NonStyleablePropertyIsRejectedInInlineAndSheetStyles()
    {
        foreach (var result in new[] {
            BssTests.Compile(source: Source, ui: "@namespace Example\n<Input Style=\"Text: hello\" />").Result,
            BssTests.Compile(source: Source, style: "@using Example\nInput { Text: hello; }").Result })
            Assert.Contains(result.Diagnostics, d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
    }
}
