using BubuUI.Elements;
using Microsoft.CodeAnalysis;
using Xunit;

namespace BubuUI.Compiler.Tests;

public class UiPropertyGenerationTests
{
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
