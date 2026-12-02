using BubuUI.LanguageServer.Analysis;
using BubuUI.LanguageServer.Workspace;
using Xunit;

namespace BubuUI.Ide.Tests;

public sealed class StyleModuleLanguageTests
{
    private const string Sheet = "@namespace Demo.Styles\n@class ButtonStyles\n@using BubuUI.Controls\nButton.primary { Background: #123456; }";
    private static (LanguageService Service, string SheetUri, string PageUri, int Offset) Open(string marked)
    {
        var service = TestHost.Service();
        var root = Path.Combine(Path.GetTempPath(), "style-module-ide", Guid.NewGuid().ToString("N"));
        var sheet = DocumentStore.PathToUri(Path.Combine(root, "buttons.bss"));
        var page = DocumentStore.PathToUri(Path.Combine(root, "Page.bui"));
        service.Documents.Open(sheet, Sheet, 1);
        var text = "@namespace Demo\n@using Demo.Styles\n@using BubuUI.Controls\n" + marked;
        var offset = text.IndexOf('|');
        service.Documents.Open(page, text.Replace("|", ""), 1);
        return (service, sheet, page, offset);
    }

    [Theory]
    [InlineData("@styles ButtonSt|yles\n<Button />", "ButtonStyles")]
    [InlineData("@styles Demo.Styles.ButtonSt|yles\n<Button />", "Demo.Styles.ButtonStyles")]
    public async Task ModuleCandidatesReplaceTheWholeType(string marked, string expected)
    {
        var (service, _, uri, offset) = Open(marked);
        var result = await service.CompleteAsync(uri, offset);
        Assert.Contains(result.Items, i => i.Label == expected);
        Assert.Equal(expected, service.Documents.All.Single(d => d.Uri == uri).Text.Substring(result.Replacement.Start, result.Replacement.Length));
    }

    [Fact]
    public async Task ModulesNavigateRenameAndTrackUnsavedChanges()
    {
        var (service, sheet, uri, offset) = Open("@styles ButtonSt|yles\n<Button Class=\"primary\" />");
        var definition = Assert.IsType<UiDefinition>(service.Definition(uri, offset));
        Assert.EndsWith("buttons.bss", definition.Uri);
        Assert.Equal("ButtonStyles", definition.Text!.Substring(definition.Span.Start, definition.Span.Length));
        Assert.Contains("declaration scope", service.Hover(uri, offset)!.Markdown);
        Assert.Equal("ButtonStyles", (await service.PrepareRenameAsync(uri, offset))!.Placeholder);
        var rename = Assert.IsType<UiRenameResult>(await service.RenameAsync(uri, offset, "ActionStyles"));
        Assert.Equal(2, rename.Files.Count);
        Assert.All(rename.Files, f => Assert.Equal("ActionStyles", Assert.Single(f.Edits).NewText));
        service.Documents.Change(sheet, Sheet.Replace("ButtonStyles", "ActionStyles"), 2);
        Assert.Null(service.Definition(uri, offset));
        Assert.DoesNotContain(service.Complete(uri, offset).Items, i => i.Label == "ButtonStyles");
    }

    [Fact]
    public void BssModuleDeclarationHasNavigationAndRename()
    {
        var (service, sheet, _, _) = Open("@styles ButtonStyles\n<Button />|");
        var offset = Sheet.IndexOf("ButtonStyles") + 4;
        Assert.Contains("Demo.Styles.ButtonStyles", service.Hover(sheet, offset)!.Markdown);
        Assert.Equal(2, service.Rename(sheet, offset, "Renamed")!.Files.Count);
        Assert.Null(service.Rename(sheet, offset, "invalid.name"));
    }

    [Fact]
    public void ScopedImportDoesNotAcceptAnOrdinaryType()
    {
        var (service, _, uri, offset) = Open("@styles But|\n<Button />");
        Assert.DoesNotContain(service.Complete(uri, offset).Items, i => i.Label == "Button");
    }
}
