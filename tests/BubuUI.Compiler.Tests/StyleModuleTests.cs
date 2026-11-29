using System.Reflection;
using BubuUI.Compiler.Generator;
using BubuUI.Elements;
using BubuUI.Rendering;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace BubuUI.Compiler.Tests;

public sealed class StyleModuleTests
{
    private sealed class Input(string path, string text) : AdditionalText
    {
        public override string Path => path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    private static (GeneratorRunResult Run, Compilation Output) Compile((string Path, string Text)[] files, string source = "", MetadataReference? reference = null)
    {
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(System.IO.Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p)).Cast<MetadataReference>().ToList();
        refs.Add(MetadataReference.CreateFromFile(typeof(Element).Assembly.Location));
        refs.Add(MetadataReference.CreateFromFile(typeof(StyleRegistry).Assembly.Location));
        if (reference is not null) refs.Add(reference);
        var compilation = CSharpCompilation.Create("Modules" + Guid.NewGuid().ToString("N"),
            source.Length == 0 ? [] : [CSharpSyntaxTree.ParseText(source)], refs, new(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver driver = CSharpGeneratorDriver.Create([new TemplateGenerator().AsSourceGenerator()], files.Select(f => new Input(f.Path, f.Text)));
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        var run = Assert.Single(driver.GetRunResult().Results);
        Assert.Null(run.Exception);
        return (run, output);
    }

    private static byte[] Emit((GeneratorRunResult Run, Compilation Output) result)
    {
        Assert.Empty(result.Run.Diagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
        using var stream = new MemoryStream();
        var emit = result.Output.Emit(stream);
        Assert.True(emit.Success, string.Join("\n", emit.Diagnostics));
        return stream.ToArray();
    }

    [Theory]
    [InlineData(".x { Width: 1; }")]
    [InlineData("@class A\n@class B\n.x { Width: 1; }")]
    [InlineData("@class A.B\n.x { Width: 1; }")]
    [InlineData("@class class\n.x { Width: 1; }")]
    [InlineData("@class A\n@styles Other\n.x { Width: 1; }")]
    public void InvalidModuleDeclarationsAreDiagnosed(string source)
    {
        var result = Compile([("a.bss", source)]);
        Assert.Contains(result.Run.Diagnostics, d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error && d.Location.GetLineSpan().Path == "a.bss");
    }

    [Fact]
    public void ModulesHaveExplicitIdentityAndConflictsFail()
    {
        var files = new[] { ("a.bss", "@namespace Demo\n@class A\n.x { Width: 1; }"), ("b.bss", "@namespace Demo\n@class B\n.x { Width: 2; }") };
        var result = Compile(files);
        Emit(result);
        Assert.Equal(2, result.Run.GeneratedSources.Length);
        Assert.DoesNotContain(result.Run.GeneratedSources, s => s.SourceText.ToString().Contains("StyleBootstrap"));
        files[1] = ("b.bss", files[0].Item2);
        Assert.Contains(Compile(files).Run.Diagnostics, d => d.GetMessage().Contains("Duplicate"));
        Assert.Contains(Compile([files[0]], "namespace Demo { public class A {} }").Run.Diagnostics, d => d.GetMessage().Contains("conflicting"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ComponentLayersAndClassIdentityAreIndependentOfInitializationOrder(bool reverse)
    {
        var assembly = Assembly.Load(Emit(Compile([
            ("shared.bss", "@namespace Demo\n@class Shared\n@using BubuUI.Elements\nBorder.primary { Background: #112233; Width: 80; }"),
            ("second.bss", "@namespace Demo\n@class Second\n.primary { Width: 90; }"),
            ("A.bui", "@namespace Demo\n@using BubuUI.Elements\n@styles Shared\n@styles Second\n@styles Shared\n@style { Border { Background: #445566; } }\n<Border Class={Name} />\n@code { public string Name = \"primary\"; }"),
            ("B.bui", "@namespace Demo\n@using BubuUI.Elements\n@styles Shared\n<Border Class=\"primary\" />")])));
        var previous = Styling.Provider;
        try
        {
            var registry = new StyleRegistry(); Styling.Provider = registry;
            // Global specificity must not overrule a component's imported/local layer.
            registry.AddRule(e => e.Classes.Contains("primary"), null, 10000, ThemeSetter.Value(Element.BackgroundProperty, new UiColor(255, 0, 0)));
            using var a = (Element)Activator.CreateInstance(assembly.GetType("Demo.A")!)!;
            using var b = (Element)Activator.CreateInstance(assembly.GetType("Demo.B")!)!;
            if (reverse) { b.EnsureInitialized(); a.EnsureInitialized(); } else { a.EnsureInitialized(); b.EnsureInitialized(); }
            registry.ApplyRules(a); registry.ApplyRules(b);
            Assert.Equal(new UiColor(0x44, 0x55, 0x66), a.Background);
            Assert.Equal(new UiColor(0x11, 0x22, 0x33), b.Background);
            // Shared's typed selector outranks Second's class-only selector within the imported layer.
            Assert.Equal(80, a.Width); Assert.Equal(80, b.Width);
            Assert.Contains("primary", a.Classes);
            Assert.DoesNotContain(a.Classes, c => c.Contains("__"));
            using var outside = new Border { Classes = ["primary"] };
            registry.ApplyRules(outside);
            Assert.Equal(new UiColor(255, 0, 0), outside.Background);
            assembly.GetType("Demo.Shared")!.GetMethod("Apply")!.Invoke(null, [registry]);
            registry.ApplyRules(outside);
            Assert.Equal(80, outside.Width); // scoped installation did not suppress global installation
        }
        finally { Styling.Provider = previous; }
    }

    [Fact]
    public void SourceOrderBreaksTiesAndDuplicateImportsDoNotReorder()
    {
        var result = Compile([
            ("a.bss", "@namespace Demo\n@class First\n.x { Width: 10; }"),
            ("b.bss", "@namespace Demo\n@class Second\n.x { Width: 20; }"),
            ("Page.bui", "@namespace Demo\n@using BubuUI.Elements\n@styles First\n@styles Second\n@styles First\n<Border Class=\"x\" />")]);
        var assembly = Assembly.Load(Emit(result)); var previous = Styling.Provider;
        try
        {
            var registry = new StyleRegistry(); Styling.Provider = registry;
            using var page = (Element)Activator.CreateInstance(assembly.GetType("Demo.Page")!)!;
            page.EnsureInitialized(); registry.ApplyRules(page);
            Assert.Equal(20, page.Width);
        }
        finally { Styling.Provider = previous; }
    }

    [Fact]
    public void ReferencedAssemblyModulesUseValidatedMetadata()
    {
        var bytes = Emit(Compile([("library.bss", "@namespace Library\n@class Shared\n.marker { Width: 42; }")]));
        var result = Compile([("Page.bui", "@namespace Demo\n@using Library\n@using BubuUI.Elements\n@styles Shared\n<Border Class=\"marker\" />")], reference: MetadataReference.CreateFromImage(bytes));
        Emit(result);
        Assert.Contains("global::Library.Shared.ApplyScoped", Assert.Single(result.Run.GeneratedSources).SourceText.ToString());
        var bad = Compile([("Page.bui", "@namespace Demo\n@using BubuUI.Elements\n@styles Fake\n<Border />")], "namespace Demo { [BubuUI.StyleModule] public static class Fake {} }");
        Assert.Contains(bad.Run.Diagnostics, d => d.GetMessage().Contains("invalid style module"));
    }

    [Theory]
    [InlineData("@styles Missing\n<Border />")]
    [InlineData("<Border>\n@styles Missing\n</Border>")]
    public void InvalidModuleReferencesAreDiagnosed(string ui)
    {
        var result = Compile([("Page.bui", "@namespace Demo\n@using BubuUI.Elements\n" + ui)]);
        Assert.Contains(result.Run.Diagnostics, d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
    }

    [Fact]
    public void ThemeReferencesAreModuleQualifiedAndTypeChecked()
    {
        var files = new[] {
            ("Skin.bui", "@namespace Demo\n@using BubuUI.Elements\n@template Button\n<Border />"),
            ("one.bss", "@namespace Demo\n@class One\n@using BubuUI.Elements\n@theme Rounded for Button { Template: template(Skin); }"),
            ("two.bss", "@namespace Demo\n@class Two\n@using BubuUI.Elements\n@theme Rounded for Button { Template: template(Skin); }\nButton { Theme: resource(One.Rounded); }"),
            ("Page.bui", "@namespace Demo\n@using BubuUI.Elements\n<Button Style=\"Theme: resource(Two.Rounded);\" />") };
        Emit(Compile(files));
        files[3] = ("Page.bui", files[3].Item2.Replace("Two.Rounded", "Rounded"));
        Assert.Contains(Compile(files).Run.Diagnostics, d => d.GetMessage().Contains("control theme resource"));
        files[3] = ("Page.bui", "@namespace Demo\n@using BubuUI.Elements\n<TextBlock Style=\"Theme: resource(Two.Rounded);\" />");
        Assert.Contains(Compile(files).Run.Diagnostics, d => d.GetMessage().Contains("incompatible"));
    }

    [Fact]
    public void ParentScopeCoversTheChildHostAndAuthoredSlotButNotChildInternals()
    {
        var assembly = Assembly.Load(Emit(Compile([
            ("shared.bss", "@namespace Demo\n@class Shared\n.marker { Background: #111111; }"),
            ("Child.bui", """
                @namespace Demo
                @using BubuUI
                @using BubuUI.Elements
                @style { .marker { Background: #222222; } }
                <StackPanel Class="marker">
                    <Border Class="marker inside" />
                    <ContentSlot Name="Extra" />
                </StackPanel>
                @code { [UiSlot("Extra")] public Element? Extra { get; set; } }
                """),
            ("Parent.bui", """
                @namespace Demo
                @using BubuUI.Elements
                @styles Shared
                @style { .marker { Background: #333333; } }
                <StackPanel>
                    <Child Class="marker">
                        <Slot Name="Extra"><Border Class="marker borrowed" /></Slot>
                    </Child>
                </StackPanel>
                """)])));
        var previous = Styling.Provider;
        try
        {
            var registry = new StyleRegistry(); Styling.Provider = registry;
            using var parent = (Element)Activator.CreateInstance(assembly.GetType("Demo.Parent")!)!;
            parent.EnsureInitialized();
            foreach (var element in parent.Descendants()) registry.ApplyRules(element);
            var child = parent.Descendants().Single(e => e.GetType().Name == "Child");
            var inside = parent.Descendants().Single(e => e.Classes.Contains("inside"));
            var borrowed = parent.Descendants().Single(e => e.Classes.Contains("borrowed"));
            Assert.Equal(new UiColor(0x33, 0x33, 0x33), child.Background);
            Assert.Equal(new UiColor(0x22, 0x22, 0x22), inside.Background);
            Assert.Equal(new UiColor(0x33, 0x33, 0x33), borrowed.Background);
        }
        finally { Styling.Provider = previous; }
    }

    [Fact]
    public void StructuralSelectorsRespectDeclarationInstancesEvenForTheSameComponentType()
    {
        using var parent = new StackPanel { Classes = ["outer"] };
        using var child = new Border();
        parent.Children.Add(child);
        var firstOwner = new object(); var secondOwner = new object();
        parent.AddStyleScope(typeof(StyleModuleTests), firstOwner);
        child.AddStyleScope(typeof(StyleModuleTests), secondOwner);
        Assert.False(StyleRegistry.MatchesAncestor(child, e => e.Classes.Contains("outer"), false, typeof(StyleModuleTests)));
        child.AddStyleScope(typeof(StyleModuleTests), firstOwner);
        Assert.True(StyleRegistry.MatchesAncestor(child, e => e.Classes.Contains("outer"), false, typeof(StyleModuleTests)));
    }

    [Fact]
    public void ThemeCompositionCyclesAreRejectedBeforeStaticInitialization()
    {
        var result = Compile([
            ("Skin.bui", "@namespace Demo\n@using BubuUI.Elements\n@template Button\n<Border />"),
            ("a.bss", "@namespace Demo\n@class A\n@using BubuUI.Elements\n@theme Round for Button { Template: template(Skin); Theme: resource(Round); }")]);
        Assert.Contains(result.Run.Diagnostics, d => d.GetMessage().Contains("cannot assign another Theme"));
    }
}
