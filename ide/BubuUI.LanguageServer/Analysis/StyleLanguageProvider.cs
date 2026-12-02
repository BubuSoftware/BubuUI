using BubuUI.Compiler;
using BubuUI.Compiler.Metadata;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using BubuUI.LanguageServer.Workspace;
using System.Text.RegularExpressions;
using Token = BubuUI.LanguageServer.Analysis.StyleDocument.Token;
using Node = BubuUI.LanguageServer.Analysis.StyleDocument.Node;

namespace BubuUI.LanguageServer.Analysis;

/// <summary>Project-scoped stylesheet editing. Semantic types come from the compiler catalog.</summary>
internal sealed partial class StyleLanguageProvider
{
    private readonly UiCatalog _catalog;
    private readonly Compilation? _compilation;
    private readonly ProjectSnapshot? _project;
    private readonly ProjectWorkspace? _workspace;
    private readonly Dictionary<string, string> _files;
    private readonly StyleDocument _document;
    private readonly StyleDocument[] _styles;
    private readonly Template[] _templates;
    private readonly Theme[] _themes;
    private sealed record Template(string Name, string Namespace, string? Target, string? Path, string? Text, UiDocument? Ast);
    private sealed record Theme(string Name, string Target, StyleDocument Document, Node Node, Token Token);
    private static readonly string[] States = ["hover", "pressed", "active", "focus", "focus-visible", "focus-within", "disabled"];

    public StyleLanguageProvider(string path, string text, UiCatalog catalog, Compilation? compilation,
        Dictionary<string, string> files, ProjectSnapshot? project = null, StyleDocument? document = null, ProjectWorkspace? workspace = null)
    {
        _catalog = catalog;
        compilation = compilation is null ? null : StyleModuleCatalog.WithDeclarations(compilation, catalog,
            files.Where(f => f.Key.EndsWith(".bss", StringComparison.OrdinalIgnoreCase)).Select(f => (f.Key, f.Value)), project?.Evaluation.RootNamespace ?? "StandaloneStyles");
        _compilation = compilation;
        _project = project; _files = files; _workspace = workspace;
        _document = document ?? new(path, text);
        _styles = files.SelectMany(f => StyleDocuments(f.Key, f.Value, includeInline: false))
            .Select(d => string.Equals(d.Path, path, StringComparison.OrdinalIgnoreCase) && d.Region == _document.Region ? _document : d).ToArray();
        _themes = _styles.SelectMany(d => d.Nodes.Where(n => n.Header.Count >= 4 && n.Header[0].Value == "@theme" && n.Header[2].Value == "for")
            .Select(n => new Theme(n.Header[1].Value, n.Header[3].Value, d, n, n.Header[1]))).ToArray();
        var templates = new List<Template>();
        foreach (var file in files.Where(f => f.Key.EndsWith(".bui", StringComparison.OrdinalIgnoreCase)))
        {
            var declaration = UiTemplateScanner.FromFile(file.Key, file.Value);
            if (declaration?.TemplateTarget is not { } target) continue;
            UiDocument? ast = null;
            try { ast = FrontEnd.Parse(file.Value, file.Key, new List<UiDiagnostic>()); } catch (Exception) { }
            var imports = declaration.Usings.Where(u => !u.Contains('=')).Select(u => u.Replace("using ", "").Trim().TrimEnd(';')).ToArray();
            var alias = ast?.Nodes.OfType<UiUsingDirective>().FirstOrDefault(u => u.Alias == target)?.AliasTarget;
            var resolved = (alias is null ? catalog.Resolve(target, imports, TemplateAnalyzer.EnclosingNamespaces(declaration.Namespace)).Element :
                catalog.FindByTypeDisplayName(alias.StartsWith("global::", StringComparison.Ordinal) ? alias : "global::" + alias))?.ClrTypeDisplayName;
            templates.Add(new(declaration.Tag, declaration.Namespace ?? "", resolved, file.Key, file.Value, ast));
        }
        // Imported template factories can also come from referenced theme libraries.
        foreach (var ns in _styles.Append(_document).SelectMany(s => s.EnclosingNamespaces.Concat(s.Imports)).Distinct(StringComparer.Ordinal))
        {
            INamespaceSymbol? symbol = compilation?.GlobalNamespace;
            foreach (var segment in ns.Split('.')) symbol = symbol?.GetNamespaceMembers().FirstOrDefault(n => n.Name == segment);
            foreach (var type in symbol?.GetTypeMembers() ?? Enumerable.Empty<INamedTypeSymbol>())
            {
                if (type.IsAbstract || type.DeclaredAccessibility != Accessibility.Public) continue;
                var parent = type.BaseType;
                while (parent is not null && parent.OriginalDefinition.ToDisplayString() != "BubuUI.ControlTemplate<T>") parent = parent.BaseType;
                if (parent is null || !type.InstanceConstructors.Any(c => c.Parameters.Length == 0 && compilation!.IsSymbolAccessibleWithin(c, compilation.Assembly)) || templates.Any(t => t.Name == type.Name && t.Namespace == ns)) continue;
                templates.Add(new(type.Name, ns, parent.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), null, null, null));
            }
        }
        _templates = templates.ToArray();
    }

    private UiElementDef? Resolve(string name, StyleDocument? document = null)
    {
        var scope = document ?? _document;
        return _catalog.Resolve(name, scope.Imports, scope.EnclosingNamespaces).Element;
    }
    private bool Compatible(UiElementDef? actual, string? expected)
    {
        if (actual is null || expected is null) return false;
        if (actual.ClrTypeDisplayName == expected) return true;
        var symbol = _compilation?.GetTypeByMetadataName(actual.ClrTypeDisplayName.Replace("global::", ""));
        for (; symbol is not null; symbol = symbol.BaseType)
            if (symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == expected) return true;
        return false;
    }
    private UiElementDef? Target(Node? node, StyleDocument? document = null, bool owner = false)
    {
        if (_document.Inline) return Resolve(_document.HostTag ?? "", _document);
        if (node is null) return null;
        var header = node.Header;
        if (!node.Block && node.Parent is not null && header.FirstOrDefault()?.Value != "&" && !header.Any(t => t.Value == "/template/"))
            return Target(node.Parent, document, owner);
        if (header.Count >= 4 && header[0].Value == "@theme") return Resolve(header[3].Value, document);
        var boundary = header.FindIndex(t => t.Value == "/template/");
        if (!owner && boundary >= 0 && header.Count > boundary + 1) return Resolve(header[boundary + 1].Value, document);
        if (header.Count == 0) return _catalog.ElementStyleTarget;
        var selector = (document ?? _document).Text[header[0].Span.Start..(boundary >= 0 ? header[boundary].Span.Start : header[^1].Span.End)].Trim();
        var last = Regex.Match(selector, @"(?:^|[\s>])(?<type>[A-Za-z_]\w*|&)?(?:\.[\w-]+)*(?::[\w-]+)*$");
        if (!last.Success) return null;
        var name = last.Groups["type"].Value;
        return name == "&" ? Target(node.Parent, document, owner) : name.Length == 0 ? _catalog.ElementStyleTarget : Resolve(name, document);
    }
    private UiPropDef? Property(Node? node) => node is not null && !node.Block && node.Header.Count >= 2 && node.Header[1].Value == ":"
        ? Target(node)?.Properties.GetValueOrDefault(node.Header[0].Value) : null;
    private static string Qualified(Template t) => t.Namespace.Length == 0 ? t.Name : t.Namespace + "." + t.Name;
    private Template? FindTemplate(string name, StyleDocument? document = null)
    {
        var scope = document ?? _document;
        var qualified = _templates.Where(t => Qualified(t) == name).ToArray();
        if (qualified.Length > 0) return Unique(qualified);
        foreach (var ns in scope.EnclosingNamespaces)
        {
            var local = _templates.Where(t => t.Name == name && t.Namespace == ns).ToArray();
            if (local.Length > 0) return Unique(local);
        }
        return Unique(_templates.Where(t => t.Name == name && scope.Imports.Contains(t.Namespace)));
    }
    private Theme? FindTheme(string name, StyleDocument? document = null)
    {
        var scope = document ?? _document;
        if (!name.Contains('.')) return Unique(_themes.Where(t => t.Name == name && t.Document.Path == scope.Path && !scope.Embedded));
        var split = name.LastIndexOf('.');
        var module = ResolveModule(name[..split], scope);
        return module is null ? null : Unique(_themes.Where(t => t.Name == name[(split + 1)..] && ModuleName(t.Document) == module.ToDisplayString()));
    }
    private static T? Unique<T>(IEnumerable<T> items) where T : class { var list = items.Take(2).ToArray(); return list.Length == 1 ? list[0] : null; }
    private UiTextEdit? Import(string ns) => ns.Length == 0 || _document.Imports.Contains(ns) || _document.EnclosingNamespaces.Contains(ns, StringComparer.Ordinal) ? null :
        new(new(_document.Text.StartsWith('\uFEFF') ? 1 : 0, 0), "@using " + ns + (_document.Text.Contains("\r\n") ? "\r\n" : "\n"));

    public UiCompletionList Complete(int offset)
    {
        offset = Math.Clamp(offset, 0, _document.Text.Length);
        if (_document.InCommentOrString(offset)) return UiCompletionList.Empty;
        var text = _document.Text;
        var start = offset; var end = offset;
        while (start > 0 && Word(text[start - 1])) start--;
        while (end < text.Length && Word(text[end])) end++;
        if (start > 0 && text[start - 1] == '/' && (start < 2 || text[start - 2] != '/'))
        {
            start--;
            if (end < text.Length && text[end] == '/') end++;
        }
        var prefix = text[start..offset];
        var node = _document.At(offset);
        var header = node?.Header.Where(t => t.Span.Start < start).ToArray() ?? [];
        var items = new List<UiCompletionItem>();
        var replacement = new TextSpan(start, end - start);
        if (VariableComplete(offset, start, end, node) is { } variable) return variable;
        if (TransitionComplete(offset, start, end, node) is { } transition) return transition;
        void Add(string name, UiCompletionKind kind, string? detail = null, UiTextEdit? import = null, string? insertion = null) =>
            items.Add(new(name, kind, detail, InsertText: insertion, AdditionalEdits: import is null ? null : [import]));
        void Types(bool templated)
        {
            foreach (var type in _catalog.Elements.Where(e => !templated || e.Properties.ContainsKey("Template")))
                Add(type.Tag, UiCompletionKind.Class, type.ClrTypeDisplayName, Import(TypeNames.NamespaceOf(type.ClrTypeDisplayName) ?? ""));
        }
        var function = ActiveFunction(node, offset);
        if (function is { Name: "theme" })
        {
            if (Property(node) is { } property)
                foreach (var item in LiteralCandidates(property)) items.Add(item);
        }
        else if (function is { Name: "resource" or "template" })
        {
            // Qualified template names replace their full argument, including a suffix after the cursor.
            var open = function.Value.Open;
            start = open; while (start < offset && char.IsWhiteSpace(text[start])) start++;
            end = offset; while (end < text.Length && (Word(text[end]) || text[end] == '.')) end++;
            prefix = text[start..offset]; replacement = new(start, end - start);
            if (function.Value.Name == "resource")
            {
                if (node?.Header.FirstOrDefault()?.Value == "Theme")
                    foreach (var theme in ThemeCandidates(Target(node), prefix))
                        Add(theme.Name, UiCompletionKind.Variable, theme.Detail);
                foreach (var resource in Resources(Property(node), prefix))
                    Add(resource.Name, UiCompletionKind.Variable, resource.Field.Type.ToDisplayString());
            }
            else if (node?.Header.FirstOrDefault()?.Value == "Template")
                foreach (var template in _templates.Where(t => Compatible(Target(node), t.Target)))
                {
                    var qualified = prefix.Contains('.') || _templates.Count(t => t.Name == template.Name) > 1;
                    Add(qualified ? Qualified(template) : template.Name, UiCompletionKind.Class,
                        "ControlTemplate for " + template.Target, qualified ? null : Import(template.Namespace));
                }
        }
        else if (node?.Header.FirstOrDefault()?.Value is "@using" or "@namespace" && start >= node.Header[0].Span.End)
        {
            var argStart = node.Header[0].Span.End;
            while (argStart < offset && char.IsWhiteSpace(text[argStart])) argStart++;
            end = offset; while (end < text.Length && (Word(text[end]) || text[end] == '.')) end++;
            prefix = text[argStart..offset]; replacement = new(argStart, end - argStart);
            var namespaces = _compilation is null ? [] : NamespaceNames(_compilation.GlobalNamespace);
            foreach (var ns in namespaces.Concat(_catalog.Elements.Select(e => TypeNames.NamespaceOf(e.ClrTypeDisplayName)).OfType<string>()).Concat(_templates.Select(t => t.Namespace)).Distinct())
                Add(ns, UiCompletionKind.Namespace);
        }
        else if (node?.Header.FirstOrDefault()?.Value == "@theme" && (!node.Block || offset <= node.Open) && (header.LastOrDefault()?.Value == "for" || node.Header.Count >= 4 && start >= node.Header[3].Span.Start)) Types(true);
        else if (node?.Header.FirstOrDefault()?.Value == "@theme" && (!node.Block || offset <= node.Open) && header.Length == 2) Add("for", UiCompletionKind.Keyword);
        else if (start > 0 && text[start - 1] == '@' || prefix.StartsWith('@'))
        {
            if (start > 0 && text[start - 1] == '@') { start--; replacement = new(start, end - start); prefix = text[start..offset]; }
            if (!_document.Inline && (node?.Parent is null && (node?.Block != true || offset <= node.Open) || node is null))
            {
                Add("@using", UiCompletionKind.Directive, "Import control and template namespaces", insertion: "@using ");
                if (!_document.Embedded)
                {
                    Add("@namespace", UiCompletionKind.Directive, "Set the implicit namespace scope", insertion: "@namespace ");
                    Add("@class", UiCompletionKind.Directive, "Name this style module", insertion: "@class ");
                    Add("@theme", UiCompletionKind.Directive, "@theme Name for ControlType { ... }", insertion: "@theme ");
                }
                Add("@states", UiCompletionKind.Directive, "Declare custom states", insertion: "@states { ");
            }
            if (AllowsTransitions(node)) Add("@transition", UiCompletionKind.Directive, "Configure a typed property's animation", insertion: "@transition ");
        }
        else if (node is { Block: false } && (node.Parent is not null || _document.Inline) && node.Header.Count > 1 && node.Header[1].Value == ":" && start >= node.Header[1].Span.End && node.Header[0].Value != "&")
        {
            var property = Property(node);
            if (property is not null)
            {
                items.AddRange(LiteralCandidates(property));
                Add("resource", UiCompletionKind.Method, "resource(ControlThemeName or Type.StaticField)", insertion: "resource(");
                if (property.Name == "Template") Add("template", UiCompletionKind.Method, "template(TemplateType)", insertion: "template(");
                else if (property.Name != "Theme") Add("theme", UiCompletionKind.Method, "theme(dark, light)", insertion: "theme(");
            }
        }
        else if (start > 0 && text[start - 1] == ':' && (node?.Block == true || node?.Parent is null || node?.Header.FirstOrDefault()?.Value == "&"))
            foreach (var state in StateNames()) Add(state, UiCompletionKind.Keyword, "Control state");
        else if (start > 0 && text[start - 1] == '.')
        {
            if (node?.Header.Any(t => t.Value == "/template/") == true)
            {
                var partType = PartSelectorType(node);
                foreach (var part in Parts(Target(node, owner: true)).Where(p => partType is null || p.Type == partType))
                    Add(part.Name, UiCompletionKind.Variable, part.Type + " template class");
            }
            else
            {
                var typeName = Regex.Match(text[..(start - 1)], @"(?:^|[\s>])(?<type>[A-Za-z_]\w*)(?:[.:][\w-]+)*$").Groups["type"].Value;
                var target = typeName.Length == 0 ? Target(node) : Resolve(typeName);
                foreach (var cls in Classes().Where(c => (!c.Doc.Embedded || c.Doc.Path == _document.Path) &&
                    (c.Target is null || Compatible(target, Resolve(c.Target, c.Doc)?.ClrTypeDisplayName))))
                    Add(cls.Token.Value, UiCompletionKind.Variable, "Style class");
            }
        }
        else
        {
            var selector = node is not null && (!node.Block || offset <= node.Open) && (prefix.StartsWith('/') || node.Header.Any(t => t.Value is "/template/" or "&"));
            var inBody = _document.Inline || !selector && (node?.Block == true && offset > node.Open || node?.Parent is not null && !node.Block);
            if (inBody)
            {
                var target = node?.Block == true ? Target(node) : Target(node?.Parent);
                foreach (var property in (target?.Properties.Values ?? Enumerable.Empty<UiPropDef>()).Where(p => p.CanWrite && p.Styleable))
                    Add(property.Name, UiCompletionKind.StyleProperty, TypeNames.Short(property.ClrTypeDisplayName), insertion: property.Name + (_document.Text[end..].TrimStart().StartsWith(":", StringComparison.Ordinal) ? "" : ": "));
                if (!_document.Inline) Add("&:hover", UiCompletionKind.Keyword, "Nested state rule");
                if (AllowsTransitions(node)) Add("@transition", UiCompletionKind.Directive, "Configure a typed property's animation", insertion: "@transition ");
            }
            else
            {
                Types(false);
                Add("/template/", UiCompletionKind.Keyword, "Select inside this control's template");
                if (!_document.Embedded) { Add("@theme", UiCompletionKind.Directive); Add("@namespace", UiCompletionKind.Directive); Add("@class", UiCompletionKind.Directive); }
                Add("@using", UiCompletionKind.Directive);
                Add("@states", UiCompletionKind.Directive);
            }
        }
        return new(replacement, items.Where(i => i.Label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .DistinctBy(i => (i.Label, i.Detail)).OrderBy(i => i.Label, StringComparer.Ordinal).ToArray());
    }
    private static bool Word(char c) => char.IsLetterOrDigit(c) || c is '_' or '-';
    private static IEnumerable<string> NamespaceNames(INamespaceSymbol root)
    {
        foreach (var child in root.GetNamespaceMembers())
        {
            yield return child.ToDisplayString();
            foreach (var name in NamespaceNames(child)) yield return name;
        }
    }

    private sealed record Part(string Name, string Type, string Path, string Text, TextSpan Span);
    private IEnumerable<Part> Parts(UiElementDef? owner)
    {
        foreach (var template in _templates.Where(t => t.Ast is not null && Compatible(owner, t.Target)))
            foreach (var element in Elements(template.Ast!.Nodes, _catalog))
                foreach (var attr in element.Attributes.Where(a => a.Name == "Class" && a.Kind == AttrValueKind.Literal))
                    foreach (Match match in Regex.Matches(attr.Value, @"[A-Za-z_][\w-]*"))
                    {
                        var valueStart = template.Text!.IndexOf(attr.Value, attr.ValueSpan.Start, StringComparison.Ordinal);
                        if (valueStart >= 0) yield return new(match.Value, element.Tag, template.Path!, template.Text!, new(valueStart + match.Index, match.Length));
                    }
    }
    internal static IEnumerable<UiElement> Elements(IEnumerable<UiNode> nodes, UiCatalog? boundaryCatalog = null)
    {
        foreach (var node in nodes)
        {
            if (node is UiElement element)
            {
                yield return element;
                if (boundaryCatalog is not null && (boundaryCatalog.Elements.Any(t => t.Tag == element.Tag && t.Properties.ContainsKey("Template")) || element.Tag == "ContentPresenter")) continue;
                foreach (var child in Elements(element.Children, boundaryCatalog)) yield return child;
            }
            else if (node is UiIf condition)
            {
                foreach (var child in Elements(condition.Children, boundaryCatalog)) yield return child;
                foreach (var branch in condition.ElseIfs) foreach (var child in Elements(branch.Children, boundaryCatalog)) yield return child;
                foreach (var child in Elements(condition.ElseChildren ?? [], boundaryCatalog)) yield return child;
            }
            else if (node is UiLoop imperativeLoop) foreach (var child in Elements(imperativeLoop.Children, boundaryCatalog)) yield return child;
            else if (node is UiForeach loop) foreach (var child in Elements(loop.Children, boundaryCatalog)) yield return child;
            else if (node is UiSwitch choice) foreach (var section in choice.Sections) foreach (var child in Elements(section.Children, boundaryCatalog)) yield return child;
        }
    }

    private static string? PartSelectorType(Node? node)
    {
        var boundary = node?.Header.FindIndex(t => t.Value == "/template/") ?? -1;
        return boundary >= 0 ? node!.Header.ElementAtOrDefault(boundary + 1)?.Value : null;
    }

    public UiDefinition? ClassDefinition(string name, string target)
    {
        var matches = new List<UiDefinition>();
        foreach (var document in _styles)
            foreach (var node in document.Nodes.Where(n => n.Block && n.Header.FirstOrDefault()?.Value == target))
            {
                var header = node.Header.TakeWhile(t => t.Value != "/template/").ToArray();
                for (var i = 1; i < header.Length; i++)
                    if (header[i - 1].Value == "." && header[i].Value == name)
                        matches.Add(new(document.Path, header[i].Span, name, document.Text));
            }
        return Unique(matches);
    }

    public UiDefinition? ThemeDefinition(string name) => FindTheme(name) is { } theme
        ? new(theme.Document.Path, theme.Token.Span, theme.Name, theme.Document.Text) : null;

    public (string Name, TextSpan Span)? CSharpThemeAt(int offset)
    {
        if (_project is null || !_project.GeneratedDocuments.TryGetValue(_document.Path, out var generated) ||
            !generated.Mappings.TryMapPositionToGenerated(offset, out var position)) return null;
        var token = generated.Tree.GetRoot().FindToken(position);
        var identifier = token.Parent?.AncestorsAndSelf().OfType<IdentifierNameSyntax>().FirstOrDefault();
        if (identifier is null) return null;
        var symbol = _project.Compilation.GetSemanticModel(generated.Tree).GetSymbolInfo(identifier).Symbol;
        if (!IsThemeSymbol(symbol)) return null;
        var qualified = symbol!.ContainingType.ToDisplayString() + "." + symbol.Name;
        if (FindTheme(qualified) is null) return null;
        return generated.Mappings.TryMapToOriginal(new(identifier.Span.Start, identifier.Span.Length), out var span)
            ? (qualified, span) : null;
    }

    private bool IsThemeSymbol(ISymbol? symbol) => symbol is IPropertySymbol { IsStatic: true } &&
        symbol.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == StyleModuleCatalog.ThemeAttributeName);

    public UiRenameResult? RenameTheme(string name, string newName)
    {
        if (FindTheme(name) is not { } theme) return null;
        return RenameCore(theme, newName);
    }

    private (Token? Token, Node? Node, string? Function, string Argument) Context(int offset)
    {
        var token = _document.TokenAt(offset);
        var node = _document.At(offset);
        if (token is null || token.Trivia || token.Quoted || node is null) return (null, null, null, "");
        var index = node.Header.IndexOf(token);
        for (var i = index - 1; i > 0; i--)
        {
            if (node.Header[i].Value == ")") break;
            if (node.Header[i].Value != "(") continue;
            var argument = string.Concat(node.Header.Skip(i + 1).TakeWhile(t => t.Value != ")").Select(t => t.Value));
            return (token, node, node.Header[i - 1].Value, argument);
        }
        return (token, node, null, "");
    }
    public UiHoverResult? Hover(int offset)
    {
        if (ModuleHover(offset) is { } module) return module;
        if (VariableStateHover(offset) is { } variable) return variable;
        var (token, node, function, argument) = Context(offset);
        if (token is null) return null;
        string? description = token.Value switch
        {
            "@transition" => "**@transition Property { Duration: 140ms; Easing: CubicOut; }** — configure animation for an animatable styled property in a base rule.",
            "@theme" => "**@theme Name for ControlType**\n\nReusable control theme with one template and typed state setters.",
            "@using" => "Import a namespace containing controls or template factories.",
            "@namespace" => "Set this style module's implicit namespace scope. Its namespace and enclosing namespaces are searched before explicit @using imports.",
            "/template/" => "Explicit template boundary. Matches owned visual parts; does not cross nested templates or borrowed content.",
            "template" => "**template(TemplateType)** — construct a reusable control template factory.",
            "resource" => "**resource(Name)** — a control theme in this module, or a public static typed ThemeResource field.",
            "theme" => "**theme(dark, light)** — select a typed literal using the effective theme variant.",
            _ => null,
        };
        if (function == "resource" && FindTheme(argument) is { } theme) description = $"**{theme.Name}** — ControlTheme for `{theme.Target}`";
        else if (function == "resource" && ModuleTheme(argument) is { } externalTheme)
            description = $"**{externalTheme.ContainingType.ToDisplayString()}.{externalTheme.Name}** — typed control theme";
        else if (function == "resource" && FindResource(argument, Property(node)) is { } resource)
            description = $"**{resource.ContainingType.ToDisplayString()}.{resource.Name}** : `{resource.Type.ToDisplayString()}`\n\nTyped resource evaluated for the receiving element when the theme or state changes.";
        else if (function == "template" && FindTemplate(argument) is { } template) description = $"**{Qualified(template)}**\n\nControlTemplate for `{template.Target}`; each application creates a fresh visual tree.";
        else if (node is not null && node.Header.FirstOrDefault() == token && Property(node) is { } prop)
            description = $"**{prop.Name}** : `{TypeNames.Short(prop.ClrTypeDisplayName)}`\n\nStyled property declared by `{TypeNames.Short(prop.DeclaringTypeName)}`.";
        else if (node?.Header.FirstOrDefault()?.Value == "@theme" && node.Header.ElementAtOrDefault(1) == token)
            description = $"**{token.Value}** — control theme";
        else if (Resolve(token.Value) is { } type) description = $"**{type.Tag}**\n\n`{TypeNames.Short(type.ClrTypeDisplayName)}`";
        else if (States.Contains(token.Value)) description = $"**:{token.Value}** — control state selector";
        return description is null ? null : new(token.Span, description);
    }

    public UiDefinition? Definition(int offset)
    {
        if (ModuleDefinition(offset) is { } module) return module;
        if (ClassDefinitionAt(offset) is { } styleClass) return styleClass;
        if (VariableStateDefinition(offset) is { } variable) return variable;
        var (token, node, function, argument) = Context(offset);
        if (token is null) return null;
        if (function == "resource" && FindTheme(argument) is { } theme)
            return new(theme.Document.Path, theme.Token.Span, theme.Name, theme.Document.Text);
        if (function == "resource" && ModuleTheme(argument) is { } externalTheme)
            return ClrDefinition(externalTheme.ContainingType.ToDisplayString(), externalTheme.Name);
        if (function == "resource" && FindResource(argument, Property(node)) is { } resource)
            return ResourceDefinition(resource);
        if (function == "template" && FindTemplate(argument) is { } template)
        {
            if (template.Path is not null && template.Text is not null)
            {
                var at = template.Text.IndexOf("@template", StringComparison.Ordinal);
                return new(template.Path, new(Math.Max(0, at), 9), template.Name, template.Text);
            }
            return ClrDefinition(Qualified(template));
        }
        if (node?.Header.FirstOrDefault() == token && Property(node) is { } property)
            return ClrDefinition(property.DeclaringTypeName, property.Name);
        if (node is not null && node.Header.IndexOf(token) > 0 && node.Header[node.Header.IndexOf(token) - 1].Value == "." && node.Header.Any(t => t.Value == "/template/"))
        {
            var part = Unique(Parts(Target(node, owner: true)).Where(p => p.Name == token.Value && p.Type == PartSelectorType(node)));
            if (part is not null) return new(part.Path, part.Span, part.Name, part.Text);
        }
        if (Resolve(token.Value) is { } type) return ClrDefinition(type.ClrTypeDisplayName);
        return null;
    }
    private UiDefinition? ClrDefinition(string type, string? member = null)
    {
        var symbol = _compilation?.GetTypeByMetadataName(type.Replace("global::", ""));
        if (symbol is null) return null;
        ISymbol? target = member is null ? symbol : symbol.GetMembers(member).FirstOrDefault();
        if (target is null) return null;
        var analysis = DocumentAnalysis.Create("@namespace __StyleProbe\n@using BubuUI.Controls\n<Border />", "StyleProbe.bui", _catalog, _compilation,
            project: _project, workspace: _workspace, documentPath: _document.Path);
        return DefinitionProvider.SymbolDefinition(analysis, target);
    }

    private (Theme Theme, Token Token)? ThemeAt(int offset)
    {
        var (token, node, function, argument) = Context(offset);
        if (token is null) return null;
        var theme = function == "resource" ? FindTheme(argument) :
            node?.Header.FirstOrDefault()?.Value == "@theme" && node.Header.ElementAtOrDefault(1) == token ? FindTheme(token.Value) : null;
        return theme is null ? null : (theme, token);
    }
    public UiPrepareRename? PrepareRename(int offset) => ModulePrepareRename(offset) ?? ClassPrepareRename(offset) ?? VariableStatePrepareRename(offset) ?? (ThemeAt(offset) is { } hit ? new(hit.Token.Span, hit.Theme.Name) : null);
    public UiRenameResult? Rename(int offset, string newName)
    {
        if (ModulePrepareRename(offset) is not null) return RenameModule(offset, newName);
        if (ClassPrepareRename(offset) is not null) return RenameClassAt(offset, newName);
        return VariableStatePrepareRename(offset) is not null ? VariableStateRename(offset, newName) : ThemeAt(offset) is { } hit ? RenameCore(hit.Theme, newName) : null;
    }
    private UiRenameResult? RenameCore(Theme theme, string newName)
    {
        if (!SyntaxFacts.IsValidIdentifier(newName) || SyntaxFacts.GetKeywordKind(newName) != SyntaxKind.None ||
            newName is "Apply" or "ApplyScoped" or "ApplyCore" || _themes.Any(t => t.Name == newName && t.Document.Path == theme.Document.Path && t != theme)) return null;
        var files = new List<UiRenameFile>();
        foreach (var doc in _styles)
        {
            var edits = new List<UiTextEdit>();
            if (doc == theme.Document) edits.Add(new(theme.Token.Span, newName));
            foreach (var node in doc.AllNodes.Where(n => !n.Block))
                for (var i = 0; i + 3 < node.Header.Count; i++)
                    if (node.Header[i].Value == "resource" && node.Header[i + 1].Value == "(")
                    {
                        var argument = node.Header.Skip(i + 2).TakeWhile(t => t.Value != ")").ToArray();
                        if (argument.Length > 0 && FindTheme(string.Concat(argument.Select(t => t.Value)), doc) == theme)
                            edits.Add(new(argument[^1].Span, newName));
                    }
            if (edits.Count > 0) files.Add(new(doc.Path, doc.Text, edits.OrderBy(e => e.Span.Start).ToArray()));
        }
        if (_project is not null)
        {
            foreach (var tree in _project.Compilation.SyntaxTrees)
            {
                if (tree.FilePath.EndsWith(".styles.g.cs", StringComparison.Ordinal)) continue;
                var generated = _project.GeneratedDocuments.FirstOrDefault(pair => ReferenceEquals(pair.Value.Tree, tree));
                var source = _project.Evaluation.CompileFiles.Contains(tree.FilePath, StringComparer.OrdinalIgnoreCase);
                if (!source && generated.Value is null) continue;
                var model = _project.Compilation.GetSemanticModel(tree);
                var edits = new List<UiTextEdit>();
                foreach (var identifier in tree.GetRoot().DescendantNodes().OfType<IdentifierNameSyntax>().Where(n => n.Identifier.ValueText == theme.Name))
                {
                    var symbol = model.GetSymbolInfo(identifier).Symbol;
                    if (!IsThemeSymbol(symbol) || symbol!.ContainingType.ToDisplayString() != ModuleName(theme.Document)) continue;
                    var span = new TextSpan(identifier.Span.Start, identifier.Span.Length);
                    if (generated.Value is not null && !generated.Value.Mappings.TryMapToOriginal(span, out span)) return null;
                    edits.Add(new(span, newName));
                }
                if (edits.Count == 0) continue;
                var path = generated.Value is null ? tree.FilePath : generated.Key;
                var text = generated.Value is null ? tree.ToString() : _files.GetValueOrDefault(path);
                if (text is null) return null;
                files.Add(new(path, text, edits.DistinctBy(e => e.Span).ToArray()));
            }
        }
        return new(files);
    }
    public IReadOnlyList<UiSymbol> Symbols() => _document.Inline ? [] : _document.Nodes
        .Where(n => n.Block || n.Header.FirstOrDefault()?.Value.StartsWith('$') == true).Select(Symbol).ToArray();

    public UiSignatureHelp? SignatureHelp(int offset)
    {
        if (_document.InCommentOrString(offset)) return null;
        var tokens = _document.Tokens.Where(t => !t.Trivia && t.Span.Start < offset).ToArray();
        var depth = 0; var parameter = 0;
        for (var i = tokens.Length - 1; i > 0; i--)
        {
            if (tokens[i].Value == ")") depth++;
            else if (tokens[i].Value == "(")
            {
                if (depth > 0) { depth--; continue; }
                var name = tokens[i - 1].Value;
                UiSignature? signature = name switch
                {
                    "theme" => new("theme(dark, light)", "Both literals use the property's type; the effective theme selects one.", [new("dark", "Value in a dark theme"), new("light", "Value in a light theme")]),
                    "resource" => new("resource(name)", "A control theme declared in this module, or a public static ThemeResource<T> field whose value type matches the property.", [new("name", "Control theme name or Type.StaticField")]),
                    "template" => new("template(type)", "Imported ControlTemplate factory compatible with the owning control.", [new("type", "Template factory type")]),
                    _ => null,
                };
                return signature is null ? null : new([signature], 0, Math.Min(parameter, signature.Parameters.Count - 1));
            }
            else if (tokens[i].Value == "," && depth == 0) parameter++;
            else if (tokens[i].Value is ";" or "{" or "}") break;
        }
        return null;
    }

    public IReadOnlyList<UiCodeAction> CodeActions()
    {
        var result = new List<UiCodeAction>();
        foreach (var node in _document.AllNodes)
        {
            if (!node.Block && node.Parent is not null && node.Header.Count >= 2 && node.Header[1].Value == ":")
            {
                if (node.Parent.Header.FirstOrDefault()?.Value == "@transition") continue;
                if (Target(node) is not { } target || target.Properties.ContainsKey(node.Header[0].Value)) continue;
                var misspelled = node.Header[0];
                foreach (var name in target.Properties.Keys.Where(n => Distance(n, misspelled.Value) <= 2).OrderBy(n => Distance(n, misspelled.Value)).Take(3))
                    result.Add(new($"Replace with '{name}'", "quickfix", null, [new(misspelled.Span, name)], "EUI050"));
                continue;
            }
            if (!node.Block) continue;
            var names = node.Header.FirstOrDefault()?.Value == "@theme" ? node.Header.Skip(3).Take(1) : node.Header.Take(1);
            var boundary = node.Header.FindIndex(t => t.Value == "/template/");
            if (boundary >= 0) names = names.Concat(node.Header.Skip(boundary + 1).Take(1));
            foreach (var token in names)
            {
                if (Resolve(token.Value) is not null) continue;
                foreach (var type in _catalog.Elements.Where(e => e.Tag == token.Value))
                    if (TypeNames.NamespaceOf(type.ClrTypeDisplayName) is { } ns && Import(ns) is { } edit)
                        result.Add(new("Add @using " + ns, "quickfix", null, [edit], "EUI050"));
            }
        }
        return result.DistinctBy(a => (a.Title, a.Edits[0].Span)).ToArray();
    }
    private static int Distance(string left, string right)
    {
        var row = Enumerable.Range(0, right.Length + 1).ToArray();
        for (var i = 1; i <= left.Length; i++)
        {
            var previous = row[0]; row[0] = i;
            for (var j = 1; j <= right.Length; j++)
            {
                var next = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), previous + (left[i - 1] == right[j - 1] ? 0 : 1));
                previous = next;
            }
        }
        return row[^1];
    }

    private UiSymbol Symbol(Node node)
    {
        var header = _document.Text[node.Start..(node.Block ? node.Open : node.End)].Trim();
        var selected = node.Header.FirstOrDefault(t => t.Value != "@theme")?.Span ?? new(node.Start, 0);
        return new(header, node.Header.FirstOrDefault()?.Value == "@theme" ? "Control theme" : "Style rule", UiSymbolKind.Block,
            new(node.Start, node.End - node.Start), selected, node.Children.Where(n => n.Block).Select(Symbol).ToArray());
    }
    public IReadOnlyList<UiSemanticToken> SemanticTokens()
    {
        var map = new PositionMap(_document.Text);
        var result = new List<UiSemanticToken>();
        foreach (var token in _document.Tokens.Where(t => !t.Trivia && !t.Quoted))
        {
            var (t, node, function, argument) = Context(token.Span.Start);
            var kind = token.Value.StartsWith('@') || token.Value is "for" or "/template/" || States.Contains(token.Value) ? "keyword" :
                function == "resource" && (FindTheme(argument) is not null || FindResource(argument, Property(node)) is not null) ? "variable" :
                function == "template" && FindTemplate(argument) is not null ? "class" :
                node?.Header.FirstOrDefault()?.Value == "@theme" && node.Header.ElementAtOrDefault(1) == token ? "variable" :
                token.Value.StartsWith('$') || StateToken(node, token) && StateNames().Contains(token.Value) ? "variable" :
                node?.Header.FirstOrDefault() == token && (Property(node) is not null) ? "property" :
                Resolve(token.Value) is not null ? "class" : null;
            if (kind is null) continue;
            var (line, character) = map.ToPosition(token.Span.Start);
            result.Add(new(line, character, token.Span.Length, SemanticTokenTypes.IndexOf(kind), 0));
        }
        return result;
    }
    public IReadOnlyList<UiTextEdit> Format(int tabSize = 4, bool insertSpaces = true, bool includeBlankLines = false)
    {
        if (_document.Inline) return [];
        // Indentation only: preserve literals, comments, line endings and incomplete input.
        var edits = new List<UiTextEdit>();
        var offset = 0;
        foreach (var line in _document.Text.Split('\n'))
        {
            var indent = line.TakeWhile(c => c is ' ' or '\t').Count();
            var first = offset + indent;
            if (first >= _document.Region.Start && first < _document.Region.End && offset >= _document.Region.Start &&
                (includeBlankLines || indent < line.TrimEnd('\r').Length) && !_document.InCommentOrString(first))
            {
                var depth = _document.AllNodes.Count(n => n.Block && n.Open < first && n.End > first);
                if (indent < line.Length && line[indent] == '}') depth = Math.Max(0, depth - 1);
                var desired = TemplateIndentation.Whitespace(depth + (_document.Embedded ? 1 : 0), tabSize, insertSpaces);
                if (line[..indent] != desired) edits.Add(new(new(offset, indent), desired));
            }
            offset += line.Length + 1;
        }
        return edits;
    }
}
