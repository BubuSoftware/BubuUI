using BubuUI.LanguageServer.Analysis;
using Xunit;

namespace BubuUI.Ide.Tests;

public class UiPropertyLanguageTests
{
    [Fact]
    public void InvalidCodeBlockDeclarationIsDiagnosedAtItsIdentifier()
    {
        const string text = "@namespace Demo\n@using BubuUI\n@using BubuUI.Elements\n<StackPanel />\n@code { [UiProperty] public partial string MissingDefault { get; set; } }";
        var (service, uri, _) = TestHost.Open(text);
        var diagnostic = Assert.Single(service.GetDiagnostics(uri), d => d.Code == "EUI080");
        Assert.Equal("MissingDefault", text.Substring(diagnostic.Span.Start, diagnostic.Span.Length));
    }

    [Fact]
    public void PropertyReferenceNavigatesToTheAuthoredDeclaration()
    {
        var (service, uri, offset) = TestHost.Open("@namespace Demo\n@using BubuUI\n@using BubuUI.Elements\n<StackPanel><TextBlock>{Inp|ut}</TextBlock></StackPanel>\n" + Members);
        Assert.NotNull(service.Definition(uri, offset));
    }

    private const string Members = """
        @code {
            [UiProperty(DefaultValue = "")]
            public partial string Input { get; set; }
            [UiProperty(Styleable = true)]
            public partial double Accent { get; set; }
            public string Plain { get; set; } = "";
            public System.Action<string>? PlainChanged { get; set; }
        }
        """;

    [Fact]
    public void CodeBlockPropertiesAppearInExpressionCompletion()
    {
        var (service, uri, offset) = TestHost.Open("@namespace Demo\n@using BubuUI\n@using BubuUI.Elements\n<StackPanel><TextBlock>{Inp|}</TextBlock></StackPanel>\n" + Members);
        Assert.Contains(service.Complete(uri, offset).Items, i => i.Label == "Input");
    }

    [Fact]
    public void SameProjectBindingsAndStyleCandidatesUseGeneratedCapabilities()
    {
        var service = TestHost.Service();
        var directory = Path.Combine(Path.GetTempPath(), "property-ide", Guid.NewGuid().ToString("N"));
        var component = DocumentStore.PathToUri(Path.Combine(directory, "InputView.bui"));
        service.Documents.Open(component, "@namespace Demo\n@using BubuUI\n@using BubuUI.Elements\n<StackPanel />\n" + Members, 1);
        var host = DocumentStore.PathToUri(Path.Combine(directory, "Host.bui"));
        const string text = "@namespace Demo\n<InputView @bind- />";
        service.Documents.Open(host, text, 1);
        var items = service.Complete(host, text.IndexOf("@bind-", StringComparison.Ordinal) + 6).Items;
        Assert.Contains(items, i => i.Label == "@bind-Input");
        Assert.DoesNotContain(items, i => i.Label == "@bind-Plain");
        const string style = "@namespace Demo\n<InputView Style=\"\" />";
        service.Documents.Change(host, style, 2);
        var styles = service.Complete(host, style.IndexOf("\"\"", StringComparison.Ordinal) + 1).Items;
        Assert.Contains(styles, i => i.Label == "Accent");
        Assert.DoesNotContain(styles, i => i.Label == "Input");
    }

    [Fact]
    public void OrdinaryCallbackTargetGetsTheSameBindingDiagnosticAsCompiler()
    {
        var (service, uri, _) = TestHost.OpenWithCodeBehind("@namespace Demo\n@using BubuUI.Elements\n<StackPanel><Card @bind-Plain={value} /></StackPanel>\n@code { string value = \"\"; }", """
            #nullable enable
            using BubuUI.Elements;
            namespace Demo;
            public class Card : StackPanel {
                public string Plain { get; set; } = "";
                public System.Action<string>? PlainChanged { get; set; }
            }
            """);
        Assert.Contains(service.GetDiagnostics(uri), d => d.Code == "EUI040");
    }
}
