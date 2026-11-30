using System.Text;
using System.Text.Json;
using BubuUI.Compiler.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace BubuUI.Compiler.Tests;

public class IdeFileTemplateTests
{
    [Theory]
    [InlineData("window")]
    [InlineData("component")]
    [InlineData("window-code")]
    [InlineData("component-code")]
    [InlineData("control-template")]
    [InlineData("styles")]
    [InlineData("themes")]
    public void NewFileTemplateCompilesWithoutEditing(string id)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "FileTemplates");
        using var catalog = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "catalog.json")));
        var template = catalog.RootElement.GetProperty("templates").EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == id);
        var sources = new List<SyntaxTree>();
        var additional = new List<AdditionalText>();
        foreach (var file in template.GetProperty("files").EnumerateArray())
        {
            var body = File.ReadAllText(Path.Combine(directory, file.GetProperty("source").GetString()!))
                .Replace("__NAME__", "NewItem").Replace("__NAMESPACE__", "Example.Views");
            var path = "NewItem" + file.GetProperty("suffix").GetString();
            if (path.EndsWith(".cs")) sources.Add(CSharpSyntaxTree.ParseText(body, path: path));
            else additional.Add(new TemplateText(path, body));
        }
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(BubuUI.UiObject).Assembly.Location)
            .Append(typeof(BubuUI.Rendering.StyleRegistry).Assembly.Location)
            .Distinct().Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("TemplateTest", sources, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new[] { new TemplateGenerator().AsSourceGenerator() }, additional);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        Assert.Empty(diagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
        Assert.All(driver.GetRunResult().Results, result => Assert.Null(result.Exception));
        using var stream = new MemoryStream();
        var emitted = output.Emit(stream);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
    }

    private sealed class TemplateText(string path, string text) : AdditionalText
    {
        public override string Path => path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text, Encoding.UTF8);
    }
}
