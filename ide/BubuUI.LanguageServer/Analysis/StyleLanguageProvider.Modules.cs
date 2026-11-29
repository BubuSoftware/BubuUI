using BubuUI.Compiler;
using BubuUI.Compiler.Metadata;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace BubuUI.LanguageServer.Analysis;

internal sealed partial class StyleLanguageProvider
{
    private string ModuleName(StyleDocument doc)
    {
        var name = doc.Nodes.FirstOrDefault(n => n.Header.FirstOrDefault()?.Value == "@class")?.Header.ElementAtOrDefault(1)?.Value;
        var ns = doc.Namespace ?? _project?.Evaluation.RootNamespace ?? "StandaloneStyles";
        return name is null ? "" : ns.Length == 0 ? name : ns + "." + name;
    }

    private INamedTypeSymbol? ResolveModule(string name, StyleDocument? doc = null)
    {
        if (_compilation is null) return null;
        doc ??= _document;
        var ns = doc.Namespace ?? _project?.Evaluation.RootNamespace ?? "StandaloneStyles";
        if (doc.Path.EndsWith(".bui", StringComparison.OrdinalIgnoreCase))
            name = FrontEnd.Parse(doc.Text, doc.Path, []).Nodes.OfType<UiUsingDirective>().FirstOrDefault(u => u.Alias == name)?.AliasTarget ?? name;
        var type = StyleModuleCatalog.Resolve(_compilation, name, doc.Imports, ns);
        return type is not null && StyleModuleCatalog.IsModule(type, _compilation) ? type : null;
    }

    private IEnumerable<INamedTypeSymbol> Modules(string prefix = "")
    {
        if (_compilation is null) yield break;
        var names = _styles.Where(d => !d.Embedded).Select(ModuleName).Where(n => n.Length > 0).ToHashSet(StringComparer.Ordinal);
        var spaces = _document.Imports.Concat(_document.EnclosingNamespaces).Append("")
            .Append(_project?.Evaluation.RootNamespace ?? "StandaloneStyles");
        if (prefix.Contains('.')) spaces = spaces.Append(prefix[..prefix.LastIndexOf('.')]);
        foreach (var space in spaces.Distinct())
        {
            INamespaceSymbol? ns = _compilation.GlobalNamespace;
            foreach (var part in space.Split('.', StringSplitOptions.RemoveEmptyEntries)) ns = ns?.GetNamespaceMembers().FirstOrDefault(n => n.Name == part);
            foreach (var type in ns?.GetTypeMembers() ?? [])
                if (StyleModuleCatalog.IsModule(type, _compilation)) names.Add(type.ToDisplayString());
        }
        foreach (var name in names)
            if (_compilation.GetTypeByMetadataName(name) is { } type && StyleModuleCatalog.IsModule(type, _compilation)) yield return type;
    }

    public UiCompletionList? ModuleCompletion(int offset)
    {
        var context = CursorScanner.Scan(_document.Text, offset);
        if (context.Kind != CursorKind.DirectiveArgument || context.Directive != "styles") return null;
        var start = offset; var end = offset;
        while (start > 0 && (Word(_document.Text[start - 1]) || _document.Text[start - 1] == '.')) start--;
        while (end < _document.Text.Length && (Word(_document.Text[end]) || _document.Text[end] == '.')) end++;
        var prefix = _document.Text[start..offset];
        var items = Modules(prefix).Select(type =>
        {
            var qualified = prefix.Contains('.') || ResolveModule(type.Name)?.ToDisplayString() != type.ToDisplayString();
            return new UiCompletionItem(qualified ? type.ToDisplayString() : type.Name, UiCompletionKind.Class,
                "Style module · " + type.ToDisplayString());
        }).Where(i => i.Label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).OrderBy(i => i.Label).ToArray();
        return new(new(start, end - start), items);
    }

    private IEnumerable<(string Name, string Detail)> ThemeCandidates(UiElementDef? target, string prefix)
    {
        foreach (var theme in _themes.Where(t => t.Document.Path == _document.Path && !_document.Embedded && Compatible(target, Resolve(t.Target, t.Document)?.ClrTypeDisplayName)))
            yield return (theme.Name, "ControlTheme for " + theme.Target);
        foreach (var module in Modules(prefix.Contains('.') ? prefix[..prefix.LastIndexOf('.')] : ""))
            foreach (var property in module.GetMembers().OfType<IPropertySymbol>())
            {
                var type = property.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == StyleModuleCatalog.ThemeAttributeName)?.ConstructorArguments.FirstOrDefault().Value as ITypeSymbol;
                if (type is null || !Compatible(target, type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))) continue;
                var name = ResolveModule(module.Name)?.ToDisplayString() == module.ToDisplayString() ? module.Name : module.ToDisplayString();
                if (prefix.StartsWith(module.ToDisplayString(), StringComparison.Ordinal)) name = module.ToDisplayString();
                yield return (name + "." + property.Name, "ControlTheme for " + type.ToDisplayString());
            }
    }

    private IPropertySymbol? ModuleTheme(string name)
    {
        var split = name.LastIndexOf('.');
        if (split < 0 || ResolveModule(name[..split]) is not { } module) return null;
        return module.GetMembers(name[(split + 1)..]).OfType<IPropertySymbol>().SingleOrDefault(p =>
            p.IsStatic && p.GetMethod?.DeclaredAccessibility == Accessibility.Public &&
            p.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == StyleModuleCatalog.ThemeAttributeName));
    }

    private IEnumerable<UiCompletionItem> ImportedClassCandidates()
    {
        if (!_document.Path.EndsWith(".bui", StringComparison.OrdinalIgnoreCase)) yield break;
        foreach (var directive in FrontEnd.Parse(_document.Text, _document.Path, []).Nodes.OfType<UiStylesDirective>())
        {
            var module = ResolveModule(directive.TypeName);
            var classes = module?.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == StyleModuleCatalog.AttributeName);
            if (classes is null) continue;
            foreach (var name in classes.ConstructorArguments.Where(a => a.Kind == TypedConstantKind.Array).SelectMany(a => a.Values).Select(a => a.Value).OfType<string>())
                yield return new(name, UiCompletionKind.Variable, "Style module · " + module!.ToDisplayString());
        }
    }

    private (INamedTypeSymbol Type, TextSpan Span)? ModuleAt(int offset)
    {
        if (_compilation is null) return null;
        if (_document.Path.EndsWith(".bui", StringComparison.OrdinalIgnoreCase) && !_document.Embedded)
        {
            var directive = FrontEnd.Parse(_document.Text, _document.Path, []).Nodes.OfType<UiStylesDirective>()
                .FirstOrDefault(d => offset >= d.TypeNameSpan.Start && offset <= d.TypeNameSpan.End);
            if (directive is not null && ResolveModule(directive.TypeName) is { } module)
                return (module, new(directive.TypeNameSpan.End - directive.TypeName.Split('.').Last().Length, directive.TypeName.Split('.').Last().Length));
        }
        var (token, node, function, argument) = Context(offset);
        if (token is null) return null;
        if (node?.Header.FirstOrDefault()?.Value == "@class" && node.Header.ElementAtOrDefault(1) == token && ResolveModule(ModuleName(_document)) is { } declared)
            return (declared, token.Span);
        if (function == "resource" && argument.Contains('.'))
        {
            var moduleName = argument[..argument.LastIndexOf('.')];
            if (ResolveModule(moduleName) is { } type && token.Value == type.Name) return (type, token.Span);
        }
        return null;
    }

    public UiHoverResult? ModuleHover(int offset) => ModuleAt(offset) is { } hit
        ? new(hit.Span, $"**{hit.Type.ToDisplayString()}** — style module\n\n`@styles` applies its rules to this component's declaration scope; `Apply(registry)` installs global rules.") : null;

    public UiDefinition? ModuleDefinition(int offset)
    {
        if (ModuleAt(offset) is not { } hit) return null;
        var source = _styles.FirstOrDefault(d => ModuleName(d) == hit.Type.ToDisplayString());
        if (source is null) return ClrDefinition(hit.Type.ToDisplayString());
        var token = source.Nodes.First(n => n.Header.FirstOrDefault()?.Value == "@class").Header[1];
        return new(source.Path, token.Span, hit.Type.Name, source.Text);
    }

    public UiPrepareRename? ModulePrepareRename(int offset) => ModuleAt(offset) is { } hit &&
        _document.Text.Substring(hit.Span.Start, hit.Span.Length) == hit.Type.Name &&
        _styles.Any(d => ModuleName(d) == hit.Type.ToDisplayString()) ? new(hit.Span, hit.Type.Name) : null;

    public UiRenameResult? RenameModule(int offset, string newName)
    {
        if (!StyleModuleCatalog.ValidName(newName) || ModuleAt(offset) is not { } hit) return null;
        var fullName = hit.Type.ToDisplayString();
        var renamed = (hit.Type.ContainingNamespace.IsGlobalNamespace ? "" : hit.Type.ContainingNamespace.ToDisplayString() + ".") + newName;
        if (_compilation?.GetTypeByMetadataName(renamed) is not null) return null;
        var source = _styles.FirstOrDefault(d => ModuleName(d) == fullName);
        if (source is null || _themes.Any(t => t.Document == source && t.Name == newName)) return null;
        var files = new List<UiRenameFile>();
        foreach (var file in _files)
        {
            var edits = new List<UiTextEdit>();
            if (file.Key == source.Path) edits.Add(new(source.Nodes.First(n => n.Header[0].Value == "@class").Header[1].Span, newName));
            if (file.Key.EndsWith(".bui", StringComparison.OrdinalIgnoreCase))
            {
                var doc = new StyleDocument(file.Key, file.Value);
                var ast = FrontEnd.Parse(file.Value, file.Key, []);
                foreach (var d in ast.Nodes.OfType<UiStylesDirective>())
                    if (d.TypeName.Split('.').Last() == hit.Type.Name && ResolveModule(d.TypeName, doc)?.ToDisplayString() == fullName)
                        edits.Add(new(new(d.TypeNameSpan.End - hit.Type.Name.Length, hit.Type.Name.Length), newName));
                foreach (var alias in ast.Nodes.OfType<UiUsingDirective>().Where(u => u.AliasTarget is not null))
                    if (ResolveModule(alias.AliasTarget!, doc)?.ToDisplayString() == fullName)
                        edits.Add(new(new(alias.NamespaceSpan.End - hit.Type.Name.Length, hit.Type.Name.Length), newName));
                if (_project is null && (ast.Nodes.OfType<UiCodeBlock>().Any(c => c.Code.Contains(hit.Type.Name)) ||
                    Elements(ast.Nodes).Any(e => e.Attributes.Any(a => a.Kind == AttrValueKind.Expression && a.Value.Contains(hit.Type.Name))))) return null;
            }
            foreach (var doc in StyleDocuments(file.Key, file.Value))
                foreach (var node in doc.AllNodes)
                    for (var i = 0; i + 3 < node.Header.Count; i++)
                        if (node.Header[i].Value == "resource" && node.Header[i + 1].Value == "(")
                        {
                            var args = node.Header.Skip(i + 2).TakeWhile(t => t.Value != ")").ToArray();
                            if (args.Length >= 3 && ResolveModule(string.Concat(args[..^2].Select(t => t.Value)), doc)?.ToDisplayString() == fullName)
                                edits.Add(new(args[^3].Span, newName));
                        }
            if (edits.Count > 0) files.Add(new(file.Key, file.Value, edits));
        }
        if (_project is not null)
            foreach (var tree in _project.Compilation.SyntaxTrees)
            {
                var generated = _project.GeneratedDocuments.FirstOrDefault(p => ReferenceEquals(p.Value.Tree, tree));
                if (generated.Value is null && !_project.Evaluation.CompileFiles.Contains(tree.FilePath, StringComparer.OrdinalIgnoreCase)) continue;
                var edits = new List<UiTextEdit>();
                var model = _project.Compilation.GetSemanticModel(tree);
                foreach (var identifier in tree.GetRoot().DescendantNodes().OfType<IdentifierNameSyntax>().Where(i => i.Identifier.ValueText == hit.Type.Name))
                    if (model.GetSymbolInfo(identifier).Symbol is INamedTypeSymbol type && type.ToDisplayString() == fullName)
                    {
                        var span = new TextSpan(identifier.SpanStart, identifier.Span.Length);
                        if (generated.Value is not null && !generated.Value.Mappings.TryMapToOriginal(span, out span)) continue; // generated registration calls have no authored name
                        edits.Add(new(span, newName));
                    }
                var path = generated.Value is null ? tree.FilePath : generated.Key;
                if (edits.Count > 0) files.Add(new(path, generated.Value is null ? tree.ToString() : _files[path], edits));
            }
        return new(files.GroupBy(f => f.Path).Select(g => new UiRenameFile(g.Key, g.First().Text,
            g.SelectMany(f => f.Edits).DistinctBy(e => e.Span).OrderBy(e => e.Span.Start).ToArray())).ToArray());
    }
}
