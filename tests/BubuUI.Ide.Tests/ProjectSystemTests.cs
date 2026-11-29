using BubuUI.Compiler;
using BubuUI.Compiler.Metadata;
using BubuUI.LanguageServer.Analysis;
using BubuUI.LanguageServer.Workspace;
using Xunit;

namespace BubuUI.Ide.Tests;

/// <summary>
/// §6.9.7 五条要求的回归夹具：用**真实仓库**跑 L1–L4（MSBuild 求值 → 项目 Compilation →
/// 真生成器 → 目录），不再用内存态/dll 目录假装有项目。
///
/// 文档 uri 借用 tests/GalleryFixtures 里已存在、且被 AdditionalFiles 收进去的 .bui/.bss 路径，
/// 文本通过 DocumentStore 缓冲区注入——不写盘、不污染工作树，同时保证归属判据真实命中。
/// </summary>
public class ProjectSystemTests
{
    private sealed class Fixture
    {
        public required string Root { get; init; }
        public required ProjectWorkspace Workspace { get; init; }
        public required LanguageService Service { get; init; }

        public string Gallery(string fileName) => Path.Combine(Root, "tests", "GalleryFixtures", fileName);
    }

    // 求值 + 构建全部项目快照只做一次；只读夹具共用，改缓冲区的用例另建实例。
    private static readonly Lazy<Fixture> Shared = new(() => Create());

    [Fact]
    public async Task ControlThemeProjectUsesUnsavedTemplatesAndExcludesOtherProjects()
    {
        var fixture = Create();
        var skinPath = fixture.Gallery("Counter.bui");
        var stylePath = fixture.Gallery("styles.bss");
        var snapshot = Assert.Single(fixture.Workspace.ResolveAll(skinPath));
        stylePath = snapshot.Evaluation.AdditionalFiles.First(p => p.EndsWith("app.bss", StringComparison.OrdinalIgnoreCase));
        var skinUri = DocumentStore.PathToUri(skinPath);
        var styleUri = DocumentStore.PathToUri(stylePath);
        var skin = "@namespace Gallery\n@using BubuUI.Elements\n@template Button\n<Border Class=\"newChrome\" Background={Owner.Background} />";
        var style = "@namespace Gallery\n@class ProjectStyles\n@using BubuUI.Elements\n@using Gallery\n@theme ProjectButton for Button { Template: template(Counter); }\nButton /template/ Border.newChrome { BorderThickness: 2; }";
        fixture.Service.Documents.Open(skinUri, skin, 1); fixture.Service.ApplyBuffer(skinUri, skin);
        fixture.Service.Documents.Open(styleUri, style, 1); fixture.Service.ApplyBuffer(styleUri, style);
        var foreign = DocumentStore.PathToUri(Path.Combine(fixture.Root, "src/BubuUI.Themes.Fluent/controls.bss"));
        fixture.Service.Documents.Open(foreign, "@using BubuUI.Elements\n@theme ProjectButton for Button { }", 1);
        fixture.Service.ApplyBuffer(foreign, fixture.Service.Documents.All.Single(d => d.Uri == foreign).Text);
        Assert.Empty(fixture.Service.GetDiagnostics(styleUri));
        var offset = style.IndexOf("Counter", StringComparison.Ordinal) + 3;
        var candidates = await fixture.Service.CompleteAsync(styleUri, offset);
        Assert.Contains(candidates.Items, i => i.Label == "Counter");
        Assert.Equal(skinPath, fixture.Service.Definition(styleUri, offset)!.Uri);
        var part = fixture.Service.Definition(styleUri, style.IndexOf("newChrome", StringComparison.Ordinal) + 2)!;
        Assert.Equal("newChrome", part.Text!.Substring(part.Span.Start, part.Span.Length));
        var rename = fixture.Service.Rename(styleUri, style.IndexOf("ProjectButton", StringComparison.Ordinal) + 2, "RenamedButton");
        Assert.NotNull(rename);
        Assert.DoesNotContain(rename.Files, f => f.Path == DocumentStore.UriToPath(foreign));
        var consumerPath = fixture.Gallery("Showcase.bui");
        Assert.Contains(consumerPath, snapshot.Evaluation.AdditionalFiles);
        var consumerUri = DocumentStore.PathToUri(consumerPath);
        var consumer = "@namespace Gallery\n@using BubuUI.Elements\n<Button Theme={ProjectStyles.ProjectButton} />";
        fixture.Service.Documents.Open(consumerUri, consumer, 1); fixture.Service.ApplyBuffer(consumerUri, consumer);
        var resourceOffset = consumer.IndexOf("ProjectButton", StringComparison.Ordinal) + 3;
        Assert.Equal(stylePath, fixture.Service.Definition(consumerUri, resourceOffset)!.Uri);
        Assert.Equal("ProjectButton", (await fixture.Service.PrepareRenameAsync(consumerUri, resourceOffset))!.Placeholder);
        var resourceRename = await fixture.Service.RenameAsync(consumerUri, resourceOffset, "UpdatedTheme");
        Assert.NotNull(resourceRename);
        Assert.Contains(resourceRename.Files, f => f.Path == stylePath);
        var consumerEdits = Assert.Single(resourceRename.Files, f => f.Path == consumerPath);
        Assert.Equal("ProjectButton", consumer.Substring(consumerEdits.Edits[0].Span.Start, consumerEdits.Edits[0].Span.Length));
        Assert.Contains(consumerUri, fixture.Service.RelatedDocuments(styleUri));
        Assert.DoesNotContain(foreign, fixture.Service.RelatedDocuments(styleUri));
        skin = skin.Replace("newChrome", "editedChrome", StringComparison.Ordinal);
        fixture.Service.Documents.Change(skinUri, skin, 2); fixture.Service.ApplyBuffer(skinUri, skin);
        Assert.Null(fixture.Service.Definition(styleUri, style.IndexOf("newChrome", StringComparison.Ordinal) + 2));
        style = style.Replace("template(Counter)", "template(Missing)", StringComparison.Ordinal);
        fixture.Service.Documents.Change(styleUri, style, 2); fixture.Service.ApplyBuffer(styleUri, style);
        Assert.Contains(fixture.Service.GetDiagnostics(styleUri), d => d.Message.Contains("Missing", StringComparison.Ordinal));
    }

    private static Fixture Create(Action<string>? log = null)
    {
        var root = FindRepositoryRoot();
        var projects = new ProjectWorkspace(new CatalogOptions { ProbeRoot = root }, log);
        var legacy = new CatalogProvider(new CatalogOptions
        {
            RuntimePath = Path.Combine(AppContext.BaseDirectory, "BubuUI.Runtime.dll"),
            IncludeSiblingAssemblies = false,
        });
        return new Fixture
        {
            Root = root,
            Workspace = projects,
            Service = new LanguageService(legacy, new DocumentStore(), projects),
        };
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "BubuUI.slnx")))
                return directory.FullName;
        throw new InvalidOperationException("cannot locate BubuUI.slnx from the test output directory");
    }

    [Fact]
    public async Task MarkupCompletionDefersGenerationAndDiagnosticsAndKeepsSnapshotText()
    {
        var logs = new List<string>();
        var fixture = Create(logs.Add);
        var path = fixture.Gallery("Counter.bui");
        var uri = DocumentStore.PathToUri(path);
        const string text = "@namespace Gallery\n@using BubuUI.Elements\n<TextBlock Width=\"1\">{MissingCompletionProbe}</TextBlock>";
        fixture.Service.Documents.Open(uri, text, 1);
        fixture.Service.ApplyBuffer(uri, text);
        fixture.Service.GetDiagnostics(uri, includeTier2: false);
        var completions = await fixture.Service.CompleteAsync(uri, text.IndexOf("Width", StringComparison.Ordinal) + 2);
        Assert.Contains(completions.Items, item => item.Label == "Width");
        Assert.DoesNotContain(logs, line => line.Contains(": generated ") || line.Contains(" tier-2 diagnostics (gen"));
        var old = Assert.Single(fixture.Workspace.ResolveAll(path));
        fixture.Service.ApplyBuffer(uri, text);
        Assert.Same(old, Assert.Single(fixture.Workspace.ResolveAll(path)));

        var updated = "\n\n" + text;
        fixture.Service.Documents.Change(uri, updated, 2);
        fixture.Service.ApplyBuffer(uri, updated);
        var current = Assert.Single(fixture.Workspace.ResolveAll(path));
        Assert.NotSame(old, current);
        Assert.Same(old.InputCompilation, current.InputCompilation);
        var oldDiagnostic = Assert.Single(old.Diagnostics, d => d.Path == path && d.Diagnostic.Code == "CS0103"
            && d.Diagnostic.Message.Contains("MissingCompletionProbe")).Diagnostic;
        var newDiagnostic = Assert.Single(fixture.Service.GetDiagnostics(uri), d => d.Code == "CS0103"
            && d.Message.Contains("MissingCompletionProbe"));
        Assert.Equal(oldDiagnostic.Span.Start + 2, newDiagnostic.Span.Start);
        var sourcePath = fixture.Gallery("TaskItem.cs");
        var before = EditorDocumentWorkspace.For(current).SourceDocumentFor(sourcePath)!;
        var originalSource = (await before.GetTextAsync()).ToString();
        fixture.Service.ApplyBuffer(DocumentStore.PathToUri(sourcePath), originalSource + "\n// unsaved completion edit");
        var after = EditorDocumentWorkspace.For(Assert.Single(fixture.Workspace.ResolveAll(path))).SourceDocumentFor(sourcePath)!;
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(originalSource, (await before.GetTextAsync()).ToString());
        Assert.EndsWith("// unsaved completion edit", (await after.GetTextAsync()).ToString());
    }

    /// <summary>P2/P3 的地基：本机 MSBuildLocator 求值可用，且能派生出非空目录。</summary>
    [Fact]
    public void ProjectSystem_EvaluatesWorkspaceAndBuildsCatalog()
    {
        var fixture = Shared.Value;
        Assert.True(fixture.Workspace.HasProjects);

        var counter = fixture.Gallery("Counter.bui");
        var snapshot = Assert.Single(fixture.Workspace.ResolveAll(counter));
        Assert.NotEmpty(snapshot.Catalog.Elements);
        Assert.NotEmpty(snapshot.Evaluation.AdditionalFiles);
        Assert.Contains(snapshot.Evaluation.AdditionalFiles, f => f.EndsWith("Counter.bui", StringComparison.Ordinal));
    }

    /// <summary>
    /// 扩展传的是打开的文件夹：只开 tests/GalleryFixtures 时，发现阶段也要向上扩到仓库根，
    /// 否则框架类型的源码工程不在集合里，L6 会错误地退回反编译。归属判据不因此放宽。
    /// </summary>
    [Fact]
    public void ProjectSystem_SubfolderWorkspaceStillSeesFrameworkSource()
    {
        var gallery = Path.Combine(FindRepositoryRoot(), "tests", "GalleryFixtures");
        var projects = new ProjectWorkspace(new CatalogOptions { ProbeRoot = gallery });
        Assert.True(projects.HasProjects);
        Assert.Contains(projects.FindSourceTypes("BubuUI.Elements.Button"),
            t => t.Locations.Any(l => l.IsInSource));

        var counter = Path.Combine(gallery, "Counter.bui");
        var owners = projects.ResolveAll(counter);
        Assert.NotEmpty(owners);
        Assert.Contains(owners, s => string.Equals(s.Evaluation.Directory, gallery,
            StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>要求 2/3 的根因：源码控件与 .bui 派生组件都要进目录。</summary>
    [Fact]
    public void Fixture2_SourceControlsAndUiComponentsAreInTheCatalog()
    {
        var fixture = Shared.Value;
        var snapshot = Assert.Single(fixture.Workspace.ResolveAll(fixture.Gallery("Counter.bui")));

        Assert.Contains(snapshot.Catalog.Elements, e => e.Tag == "TextBlock");
        Assert.Contains(snapshot.Catalog.Elements, e => e.Tag == "Counter");
        Assert.Contains(snapshot.Catalog.Elements, e => e.Tag == "Button");
    }

    /// <summary>要求 1：@using 别名既进标签补全，也能解析（悬停有内容）。</summary>
    [Fact]
    public void Fixture1_UsingAliasIsCompletedAndResolved()
    {
        var fixture = Shared.Value;
        var uri = DocumentStore.PathToUri(fixture.Gallery("Counter.bui"));
        const string completing = "@using BubuUI.Elements\n@using Alt = Gallery.Counter\n\n<Al";
        fixture.Service.Documents.Open(uri, completing, 1);
        Assert.Contains(fixture.Service.Complete(uri, completing.Length).Items, i => i.Label == "Alt");

        const string hovering = "@using BubuUI.Elements\n@using Alt = Gallery.Counter\n\n<Alt />\n";
        fixture.Service.Documents.Open(uri, hovering, 2);
        var offset = hovering.IndexOf("Alt />", StringComparison.Ordinal) + 1;
        Assert.NotNull(fixture.Service.Hover(uri, offset));
    }

    /// <summary>要求 3：属性补全 == 目录里该元素的属性/事件/参数全集，框架内部名不得混进来。</summary>
    [Fact]
    public void Fixture3_AttributeCompletionMatchesTheCatalog()
    {
        var fixture = Shared.Value;
        var uri = DocumentStore.PathToUri(fixture.Gallery("TaskList.bui"));
        const string text = "@using BubuUI.Elements\n\n<Button ";
        fixture.Service.Documents.Open(uri, text, 1);
        var items = fixture.Service.Complete(uri, text.Length).Items;
        var labels = items.Select(i => i.Label).ToHashSet(StringComparer.Ordinal);

        var button = Assert.Single(fixture.Workspace.ResolveAll(fixture.Gallery("TaskList.bui")))
            .Catalog.Elements.Where(e => e.Tag == "Button");
        var element = Assert.Single(button);
        foreach (var name in element.Properties.Keys) Assert.Contains(name, labels);
        foreach (var name in element.Events.Keys) Assert.Contains(name, labels);
        foreach (var name in element.Parameters.Keys) Assert.Contains(name, labels);
        Assert.DoesNotContain("ItemFactory", labels);
        Assert.DoesNotContain("AvailableSize", labels);
    }

    /// <summary>
    /// 要求 4：框架属性与框架标签的 F12 都要落在仓库源码 .cs 上，而不是反编译虚拟文档。
    /// 当前项目把它们当元数据引用，靠 L6 的工作区源码符号回退找声明。
    /// </summary>
    [Fact]
    public void Fixture4_FrameworkAttributeAndTagGoToRepositorySource()
    {
        var fixture = Shared.Value;
        var path = fixture.Gallery("Showcase.bui");
        var uri = DocumentStore.PathToUri(path);
        var text = File.ReadAllText(path);
        fixture.Service.Documents.Open(uri, text, 1);

        var attribute = fixture.Service.Definition(uri, text.IndexOf("Gap=", StringComparison.Ordinal) + 1);
        Assert.NotNull(attribute);
        AssertSourceFile(attribute!, path);

        var tag = fixture.Service.Definition(uri, text.IndexOf("<Button", StringComparison.Ordinal) + 2);
        Assert.NotNull(tag);
        AssertSourceFile(tag!, path);
    }

    [Theory]
    [InlineData("Gap", "<StackPanel Gap=\"8\" />")]
    [InlineData("Width", "<Button Width=\"100\" />")]
    [InlineData("Label", "<Button Label=\"demo\" />")]
    [InlineData("OnClick", "<Button OnClick={() => {}} />")]
    [InlineData("Grid.Row", "<Button Grid.Row=\"1\" />")]
    public void AttributeTokenStart_NavigatesToFrameworkMember(string attribute, string markup)
    {
        var fixture = Shared.Value;
        var path = fixture.Gallery("Showcase.bui");
        var uri = DocumentStore.PathToUri(path);
        var text = "@namespace Gallery\n@using BubuUI.Elements\n" + markup;
        fixture.Service.Documents.Open(uri, text, 1);
        var offset = text.IndexOf(attribute + "=", StringComparison.Ordinal);

        var hover = fixture.Service.Hover(uri, offset);
        Assert.NotNull(hover);
        Assert.Equal(attribute, text.Substring(hover.Span.Start, hover.Span.Length));
        AssertSourceFile(Assert.IsType<UiDefinition>(fixture.Service.Definition(uri, offset)), path);
    }

    [Fact]
    public void ComponentAttribute_NavigatesToOtherTemplatesCodeDeclaration()
    {
        var fixture = Shared.Value;
        var path = fixture.Gallery("LegacyWindow.bui");
        var uri = DocumentStore.PathToUri(path);
        var text = File.ReadAllText(path);
        fixture.Service.Documents.Open(uri, text, 1);
        var tagStart = text.IndexOf("<Section Title=", StringComparison.Ordinal);
        Assert.True(tagStart >= 0);
        var offset = tagStart + "<Section ".Length;

        // The user's exact case: <Section Title="...">, including VS's token-start query.
        foreach (var position in new[] { offset, offset + 1 })
            AssertLandsOn(fixture.Service.Definition(uri, position), fixture.Gallery("Section.bui"), "Title");
    }

    [Fact]
    public void ComponentAttribute_UsesUnsavedTargetTemplatesSourceMapping()
    {
        var fixture = Create();
        var target = fixture.Gallery("Section.bui");
        var targetUri = DocumentStore.PathToUri(target);
        var targetText = File.ReadAllText(target).Replace("public string Title", "/* unsaved target */ public string Title", StringComparison.Ordinal);
        fixture.Service.Documents.Open(targetUri, targetText, 2);
        fixture.Service.ApplyBuffer(targetUri, targetText);
        var path = fixture.Gallery("LegacyWindow.bui");
        var uri = DocumentStore.PathToUri(path);
        var text = File.ReadAllText(path);
        fixture.Service.Documents.Open(uri, text, 1);
        var offset = text.IndexOf("<Section Title=", StringComparison.Ordinal) + "<Section ".Length;

        var definition = fixture.Service.Definition(uri, offset);
        AssertLandsOn(definition, target, "Title");
        Assert.Equal(targetText, definition!.Text);
        Assert.Equal(targetText.IndexOf("public string Title", StringComparison.Ordinal) + "public string ".Length, definition.Span.Start);
    }

    private static void AssertSourceFile(BubuUI.LanguageServer.Analysis.UiDefinition definition, string sourcePath)
    {
        Assert.False(definition.Uri is null, "definition has no target uri");
        Assert.False(definition.Uri!.StartsWith("eui-decompiled:", StringComparison.Ordinal),
            "fell back to decompilation: " + definition.Uri);
        Assert.EndsWith(".cs", definition.Uri, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(definition.Uri!), "definition target must be a real file on disk");
        // 框架源码在仓库根下，不是当前 tests/GalleryFixtures 项目目录。
        Assert.NotEqual(Path.GetDirectoryName(sourcePath), Path.GetDirectoryName(definition.Uri));
        Assert.Contains("src", definition.Uri!, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 特殊属性（Analyzer.IsReservedName，目录外）的 F12：Ref= 跳 code-behind 字段声明；
    /// Class= 类名跳类规则定义（本文件 @style 块优先，其次项目 .bss 全局样式表）；
    /// Style= 属性名跳目录 StylePropertyDef 记的 StyledProperty 字段注册处。三路都不走
    /// 目录属性通道，各有唯一落点，且都是符号/解析器事实源（不扫文本）。
    /// </summary>
    [Fact]
    public void Fixture6_SpecialAttributeJumpsRefClassStyle()
    {
        var fixture = Shared.Value;
        var path = fixture.Gallery("Showcase.bui");
        var uri = DocumentStore.PathToUri(path);
        var text = File.ReadAllText(path);
        fixture.Service.Documents.Open(uri, text, 1);

        // Ref={virtualList} → 本文档 @code 里的字段声明（spec/02 §2.7：组件没有 .cs，
        // 字段就是生成的 partial 类的成员，符号的定义位置按 #line 映射回 .bui 的 @code 块）。
        var refJump = fixture.Service.Definition(uri, text.IndexOf("Ref={", StringComparison.Ordinal) + 1);
        Assert.NotNull(refJump);
        Assert.Null(refJump!.Uri); // 落在本文档
        Assert.Equal("virtualList", refJump.Name);
        Assert.Equal(text.LastIndexOf("virtualList", StringComparison.Ordinal), refJump.Span.Start);

        // Class="demo-scope" → 本文档 @style 块的 .demo-scope 规则（Uri 为空 = 跳本文档）。
        var localClass = fixture.Service.Definition(uri, text.IndexOf("\"demo-scope\"", StringComparison.Ordinal) + 2);
        Assert.NotNull(localClass);
        Assert.Null(localClass!.Uri);
        Assert.Equal("demo-scope", localClass.Name);
        // NameSpan 含选择器前导 '.'（BssRule.NameSpan = .name 原文 span）。
        Assert.True(localClass.Span.Start == text.IndexOf(".demo-scope {", StringComparison.Ordinal),
            "class jump must land on the @style selector");

        // Class="primary" → 项目 app.bss 的 .primary 规则。
        var globalClass = fixture.Service.Definition(uri, text.IndexOf("\"primary\"", StringComparison.Ordinal) + 2);
        Assert.NotNull(globalClass);
        Assert.EndsWith("app.bss", globalClass!.Uri, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(globalClass.Uri!), "global class target must be the stylesheet on disk");

        // Style="CornerRadius: 18" 的属性名 → StyledProperty 字段注册（src/BubuUI.Rendering）。
        var styleJump = fixture.Service.Definition(uri, text.IndexOf("CornerRadius: 18", StringComparison.Ordinal));
        Assert.NotNull(styleJump);
        AssertSourceFile(styleJump!, path);
    }

    /// <summary>
    /// 要求 5 / P6：.bui 的表达式类型错误与 .bss 的样式诊断都由 Tier 2 真生成器给出，
    /// 且 (code, span) 落在原始文档上。缓冲区覆盖磁盘，验证未保存也生效。
    /// </summary>
    [Fact]
    public void Fixture5_Tier2DiagnosticsCoverUiAndBss()
    {
        var fixture = Create();
        var uiPath = fixture.Gallery("Prefs.bui");
        var uiUri = DocumentStore.PathToUri(uiPath);
        const string uiText =
            "@using BubuUI.Elements\n<TextBlock FontSize={notDeclaredAnywhere} />\n@namespace Gallery\n";
        fixture.Service.Documents.Open(uiUri, uiText, 1);
        fixture.Service.ApplyBuffer(uiUri, uiText);
        Assert.Contains(fixture.Service.GetDiagnostics(uiUri), d => d.Code == "CS0103");

        var stylePath = fixture.Gallery("app.bss");
        var styleUri = DocumentStore.PathToUri(stylePath);
        const string styleText = ".broken {\n    NotARealStyleProperty: 3;\n}\n";
        fixture.Service.Documents.Open(styleUri, styleText, 1);
        fixture.Service.ApplyBuffer(styleUri, styleText);
        Assert.Contains(fixture.Service.GetDiagnostics(styleUri), d => d.Code == "EUI050");
    }

    /// <summary>
    /// 编辑器发来的 URI 形如 <c>file:///d%3A/repo/x.bui</c>（盘符冒号百分号编码、盘符小写）。
    /// 这种写法下 <see cref="Uri.LocalPath"/> 返回 <c>/d:/repo/x.bui</c>，经 GetFullPath 后
    /// 永远匹配不到项目 AdditionalFiles——2026-11-11 的现象就是「脚本全绿、编辑器全废」。
    /// 这里直接钉住转换结果，任何回归都会在这里炸。
    /// </summary>
    [Theory]
    [InlineData("file:///d%3A/workspace/repo/Sample.bui", @"d:\workspace\repo\Sample.bui")]
    [InlineData("file:///D:/workspace/repo/Sample.bui", @"D:\workspace\repo\Sample.bui")]
    // Rider/lsp4ij 用 Java Path.toUri()/IntelliJ VirtualFile URL 形态：Host 为空、
    // AbsolutePath 可能不带前导斜杠。两种都得还原成同一个 Windows 路径。
    [InlineData("file:/D:/workspace/repo/Sample.bui", @"D:\workspace\repo\Sample.bui")]
    [InlineData("file://D:/workspace/repo/Sample.bui", @"D:\workspace\repo\Sample.bui")]
    [InlineData("file:///d%3A/workspace/my%20repo/Sample.bui", @"d:\workspace\my repo\Sample.bui")]
    [InlineData("file:///d%3A/%E4%B8%AD%E6%96%87/Sample.bui", @"d:\中文\Sample.bui")]
    [InlineData("file://server/share/Sample.bui", @"\\server\share\Sample.bui")]
    [InlineData("untitled:Untitled-1", "untitled:Untitled-1")]
    public void UriConversion_HandlesEditorEncodedUris(string uri, string expected)
    {
        Assert.Equal(expected, DocumentStore.UriToPath(uri));
    }

    [Theory]
    [InlineData("Sample.bui")]
    [InlineData("folder with spaces/中文.bui")]
    [InlineData("folder/#100%.bui")]
    public void UriConversion_RoundTripsNativePathsAndFileNames(string relative)
    {
        var path = Path.Combine(Path.GetTempPath(), "bubuui-uri-tests", relative);
        var uri = DocumentStore.PathToUri(path);
        Assert.Equal(Path.GetFullPath(path), DocumentStore.UriToPath(uri));
        var documents = new DocumentStore();
        documents.Open(uri, "", 1);
        Assert.True(documents.TryGet(uri, out var document));
        Assert.Equal(Path.GetFileName(path), document.FileName);
    }

    /// <summary>
    /// 夹具 7：**按编辑器的真实 URI 形态**走一遍——归属、标签跳转、属性跳转、诊断都得活。
    /// 之前所有用例都用 PathToUri 自己拼 URI，恰好绕开了编码分支，所以 119 例全绿而用户在
    /// 编辑器里一个跳转都没有。
    /// </summary>
    [Fact]
    public void Fixture7_EditorEncodedUriKeepsTheProjectAlive()
    {
        var fixture = Create();
        var path = fixture.Gallery("Showcase.bui");
        var text = File.ReadAllText(path);
        var uri = EditorUri(path);

        fixture.Service.Documents.Open(uri, text, 1);
        fixture.Service.ApplyBuffer(uri, text);

        // 归属：编码 URI 必须仍然解析到同一个项目。
        Assert.NotEmpty(fixture.Workspace.ResolveAll(DocumentStore.UriToPath(uri)));

        // 标签跳转（框架控件 → 仓库源码）。
        var tag = text.IndexOf("<Button", StringComparison.Ordinal) + 2;
        AssertSourceFile(Assert.IsType<UiDefinition>(fixture.Service.Definition(uri, tag)), path);

        // 属性跳转（框架属性 → 仓库源码）。
        var attribute = text.IndexOf("ItemCount=", StringComparison.Ordinal);
        AssertSourceFile(Assert.IsType<UiDefinition>(fixture.Service.Definition(uri, attribute + 2)), path);

        // 能力不是「无声空」：目录非空，补全有候选。
        Assert.NotEmpty(fixture.Service.CatalogForUri(uri).Elements);
        Assert.NotEmpty(fixture.Service.Complete(uri, text.IndexOf("<Button", StringComparison.Ordinal) + 1).Items);
    }

    /// <summary>
    /// spec/02 §2.2：<c>@namespace</c> 必填，且要与 code-behind 一致。IDE 侧走 Tier 2——
    /// 生成器的 EUI055/EUI056 经同一份映射回映到 <c>.bui</c>，与 <c>dotnet build</c> 同码同 span。
    /// Tier 1 不报是刻意的：必填约束不绑架解析层，否则打字中间态满屏红。
    /// </summary>
    [Fact]
    public void Fixture8_NamespaceContractIsEnforcedByTier2()
    {
        var fixture = Create();
        var path = fixture.Gallery("Prefs.bui");
        var uri = DocumentStore.PathToUri(path);

        // ① 缺声明 → EUI055
        const string missing = "@using BubuUI.Elements\n<TextBlock>hi</TextBlock>\n";
        fixture.Service.Documents.Open(uri, missing, 1);
        fixture.Service.ApplyBuffer(uri, missing);
        Assert.Contains(fixture.Service.GetDiagnostics(uri), d => d.Code == "EUI055");

        // ② 没有同名 .cs 时没有可比对的对象：不报 EUI056，声明值直接生效（spec/02 §2.7）。
        //    EUI056 的「不一致」路径由 Compiler.Tests 的 NamespaceDirectiveTests 覆盖。
        const string renamed =
            "@using BubuUI.Elements\n@namespace NotGallery\n<TextBlock>hi</TextBlock>\n";
        fixture.Service.Documents.Change(uri, renamed, 2);
        fixture.Service.ApplyBuffer(uri, renamed);
        Assert.DoesNotContain(fixture.Service.GetDiagnostics(uri), d => d.Code is "EUI055" or "EUI056");

        // ③ 写对 → 目录里就是这个命名空间下的组件（声明值而非文件名猜的）
        const string right =
            "@using BubuUI.Elements\n@namespace Gallery\n<TextBlock>hi</TextBlock>\n";
        fixture.Service.Documents.Change(uri, right, 3);
        fixture.Service.ApplyBuffer(uri, right);
        var diagnostics = fixture.Service.GetDiagnostics(uri);
        Assert.DoesNotContain(diagnostics, d => d.Code is "EUI055" or "EUI056");
        Assert.NotEmpty(fixture.Service.CatalogForUri(uri).Elements);
    }

    /// <summary>
    /// spec/02 §2.7：目录必须「与编译器同源」。用真实仓库钉这一条——
    /// 输入编译（无 .g.cs）+ <c>.bui</c> 声明清单 与生成后编译（能看见根类型基类）
    /// 必须给出同一份标签表。两者一偏离，就是「编辑器绿、<c>dotnet build</c> 红」。
    /// </summary>
    [Fact]
    public void Fixture9_InputCatalogMatchesThePostGenerationCatalog()
    {
        var fixture = Shared.Value;
        var snapshot = Assert.Single(fixture.Workspace.ResolveAll(fixture.Gallery("Counter.bui")));

        var input = snapshot.Compilation.RemoveSyntaxTrees(snapshot.GeneratedTrees);
        var files = snapshot.Evaluation.AdditionalFiles
            .Where(path => path.EndsWith(".bui", StringComparison.Ordinal))
            .Select(path => (Path: path, Text: File.ReadAllText(path)));
        var fromInput = UiCatalogFactory.Build(input, UiTemplateScanner.FromFiles(files));
        var fromOutput = UiCatalogFactory.Build(snapshot.Compilation);

        var expected = fromOutput.Elements
            .Select(e => $"{e.Tag}:{e.ClrTypeDisplayName}").OrderBy(s => s, StringComparer.Ordinal).ToList();
        var actual = fromInput.Elements
            .Select(e => $"{e.Tag}:{e.ClrTypeDisplayName}").OrderBy(s => s, StringComparer.Ordinal).ToList();

        Assert.NotEmpty(expected);
        Assert.Equal(expected, actual);

        // .bui 与源码声明的控件共享目录类型，生成前后都从根类型获得相同的控件能力。
        foreach (var tag in new[] { "Counter", "Prefs", "Showcase", "TaskList" })
            Assert.True(snapshot.Catalog.Elements.Single(e => e.Tag == tag).IsEmbeddable);
    }

    /// <summary>
    /// 闭标签 <c>&lt;/Tag&gt;</c> 的 F12 与开标签 <c>&lt;Tag&gt;</c> 落点一致（2026-11-11 用户实测：
    /// 开标签能跳、闭标签 <c>definition: no result</c>）。根因：定义分派缺 <c>EndTagName</c> 分支，
    /// 且扫描器没给闭标签填完整 <c>TagName</c>。两者都按完整标签名查目录，落点必须相同。
    /// </summary>
    [Fact]
    public void Fixture10_ClosingTagJumpsLikeOpeningTag()
    {
        var fixture = Shared.Value;
        var path = fixture.Gallery("Counter.bui");
        var uri = DocumentStore.PathToUri(path);
        var text = File.ReadAllText(path);
        fixture.Service.Documents.Open(uri, text, 1);

        foreach (var tag in new[] { "StackPanel", "TextBlock", "Button" })
        {
            var opening = fixture.Service.Definition(uri, text.IndexOf("<" + tag, StringComparison.Ordinal) + 2);
            var closing = fixture.Service.Definition(uri, text.IndexOf("</" + tag + ">", StringComparison.Ordinal) + 2);
            Assert.NotNull(opening);
            Assert.NotNull(closing);
            Assert.Equal(opening!.Uri, closing!.Uri);
            Assert.Equal(opening.Span, closing.Span);
            AssertSourceFile(closing, path);
        }
    }

    /// <summary>
    /// C# 岛里的类型/成员转定义（2026-11-11 用户实测：<c>@code</c> 里点 <c>TaskItem</c> 返回 null）。
    /// 根因：ExpressionDefinition/CodeBlockDefinition 只走 FromLocation（兄弟 code-behind /
    /// <c>@code</c> 回映），声明在别的 .cs 的类型无路可走。接通统一三路后：<c>@code</c> 的
    /// <c>TaskItem</c> 类型引用与 <c>{expr}</c> 的 <c>t.Name</c>/<c>t.Id</c> 成员访问都落到
    /// TaskItem.cs 的真实声明（不是反编译、不是本文档）。
    /// </summary>
    [Fact]
    public void Fixture11_CSharpTypeAndMemberJumpToSource()
    {
        var fixture = Shared.Value;
        var path = fixture.Gallery("TaskList.bui");
        var uri = DocumentStore.PathToUri(path);
        var text = File.ReadAllText(path);
        fixture.Service.Documents.Open(uri, text, 1);
        var model = fixture.Gallery("TaskItem.cs");

        // @code 里的类型引用：List<TaskItem> 的 TaskItem。
        var typeRef = fixture.Service.Definition(uri,
            text.IndexOf("List<TaskItem>", StringComparison.Ordinal) + "List<".Length + 2);
        AssertLandsOn(typeRef, model, "TaskItem");

        // {expr} 里的成员访问：foreach 变量 t（TaskItem）的 Name / Id。
        var nameRef = fixture.Service.Definition(uri,
            text.IndexOf("{t.Name}", StringComparison.Ordinal) + "{t.".Length + 1);
        AssertLandsOn(nameRef, model, "Name");
        var idRef = fixture.Service.Definition(uri,
            text.IndexOf("{t.Id}", StringComparison.Ordinal) + "{t.".Length + 1);
        AssertLandsOn(idRef, model, "Id");
    }

    /// <summary>落点是真实源码文件（非反编译/非本文档），且 span 正好罩住声明标识符。</summary>
    private static void AssertLandsOn(
        BubuUI.LanguageServer.Analysis.UiDefinition? definition, string sourcePath, string identifier)
    {
        Assert.NotNull(definition);
        Assert.False(definition!.Uri is null, "definition has no target uri");
        Assert.False(definition.Uri!.StartsWith("eui-decompiled:", StringComparison.Ordinal),
            "fell back to decompilation: " + definition.Uri);
        Assert.Equal(Path.GetFullPath(sourcePath), definition.Uri, StringComparer.OrdinalIgnoreCase);
        Assert.True(File.Exists(definition.Uri), "definition target must be a real file on disk");
        Assert.NotNull(definition.Text);
        Assert.Equal(identifier, definition.Text!.Substring(definition.Span.Start, definition.Span.Length));
    }

    /// <summary>
    /// 项目模式下 <c>@code</c> 的 BCL 泛型名转定义（用户实测「List 找不到实现」）：
    /// <c>List&lt;TaskItem&gt;</c> 的 <c>List</c> 是 GenericNameSyntax（不是 IdentifierNameSyntax），
    /// 旧 switch 落 <c>_ =&gt; null</c>。接通统一三路后反编译 <c>List`1</c>，且内容请求按
    /// 客户端实际回传形态（vscode-uri 实测：三斜杠折叠成一斜杠 + query %60 解码成 `）也命中缓存。
    /// </summary>
    [Fact]
    public void Fixture12_BclGenericNameDecompilesWithContent()
    {
        var fixture = Shared.Value;
        var path = fixture.Gallery("TaskList.bui");
        var uri = DocumentStore.PathToUri(path);
        var text = File.ReadAllText(path);
        fixture.Service.Documents.Open(uri, text, 1);

        var listRef = fixture.Service.Definition(uri,
            text.IndexOf("List<TaskItem>", StringComparison.Ordinal) + 2);
        Assert.NotNull(listRef);
        Assert.StartsWith("eui-decompiled:", listRef!.Uri, StringComparison.Ordinal);
        Assert.Equal("List", listRef.Name);
        Assert.False(string.IsNullOrEmpty(listRef.Text));
        Assert.Equal("List", listRef.Text!.Substring(listRef.Span.Start, listRef.Span.Length));

        Assert.Equal(listRef.Text, DecompileProvider.Content(listRef.Uri!));
        var clientForm = Uri.UnescapeDataString(listRef.Uri!.Replace(
            DecompileProvider.Scheme + ":///", DecompileProvider.Scheme + ":/"));
        Assert.Equal(listRef.Text, DecompileProvider.Content(clientForm));
    }

    /// <summary>与 VS Code <c>Uri.toString()</c> 同形：小写盘符 + <c>%3A</c>。</summary>
    private static string EditorUri(string path)
    {
        var full = Path.GetFullPath(path).Replace('\\', '/');
        if (full.Length > 2 && full[1] == ':')
            full = char.ToLowerInvariant(full[0]) + "%3A" + full[2..];
        return full.StartsWith('/') ? new Uri(full).AbsoluteUri : "file:///" + full;
    }
}
