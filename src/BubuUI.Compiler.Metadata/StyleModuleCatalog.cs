using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using BubuUI.Compiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace BubuUI.Compiler.Metadata;

/// <summary>Module declarations are visible before generation, including unsaved source files.</summary>
public static class StyleModuleCatalog
{
    public const string AttributeName = "BubuUI.StyleModuleAttribute";
    public const string ThemeAttributeName = "BubuUI.StyleThemeAttribute";

    public static bool ValidName(string? name) => !string.IsNullOrEmpty(name) &&
        SyntaxFacts.IsValidIdentifier(name!) && SyntaxFacts.GetKeywordKind(name!) == SyntaxKind.None && !name!.Contains('.');

    public static string FullName(ThemeStyleDocument doc, string rootNamespace) =>
        string.IsNullOrEmpty(doc.Namespace ?? rootNamespace) ? doc.ModuleClass ?? "" : (doc.Namespace ?? rootNamespace) + "." + doc.ModuleClass;

    public static Compilation WithDeclarations(Compilation compilation, UiCatalog catalog,
        IEnumerable<(string Path, string Text)> files, string rootNamespace = "")
    {
        var sources = files.Select(f => (f.Path, Doc: ControlThemeSyntax.Parse(f.Text, new List<UiDiagnostic>())))
            .Where(f => ValidName(f.Doc.ModuleClass)).GroupBy(f => FullName(f.Doc, rootNamespace));
        var trees = new List<SyntaxTree>();
        foreach (var group in sources)
        {
            if (group.Count() != 1 || compilation.GetTypeByMetadataName(group.Key) is not null) continue;
            var file = group.Single();
            var doc = file.Doc with { Namespace = file.Doc.Namespace ?? rootNamespace };
            var code = new StringBuilder();
            if (!string.IsNullOrEmpty(doc.Namespace)) code.Append("namespace ").Append(doc.Namespace).AppendLine(" {");
            code.Append("[global::BubuUI.StyleModule(").Append(string.Join(", ", ControlThemeSyntax.Classes(doc).Select(c => SymbolDisplay.FormatLiteral(c, true))))
                .Append(")] public static class ").Append(doc.ModuleClass).AppendLine(" {");
            code.AppendLine("public static void Apply(global::BubuUI.Rendering.StyleRegistry registry) {} public static void ApplyScoped(global::BubuUI.Rendering.StyleRegistry registry, global::System.Type scope, int order) {}");
            foreach (var node in doc.Nodes)
            {
                var theme = Regex.Match(node.Header, @"^@theme\s+([A-Za-z_]\w*)\s+for\s+([A-Za-z_]\w*)$");
                if (!theme.Success || !ValidName(theme.Groups[1].Value)) continue;
                var target = catalog.Resolve(theme.Groups[2].Value, doc.Imports, TemplateAnalyzer.EnclosingNamespaces(doc.Namespace)).Element;
                if (target is null) continue;
                code.Append("[global::BubuUI.StyleTheme(typeof(").Append(target.ClrTypeDisplayName).Append("))] public static global::BubuUI.ControlTheme ")
                    .Append(theme.Groups[1].Value).AppendLine(" { get; }");
            }
            code.AppendLine("}");
            if (!string.IsNullOrEmpty(doc.Namespace)) code.AppendLine("}");
            trees.Add(CSharpSyntaxTree.ParseText(code.ToString(), compilation.SyntaxTrees.FirstOrDefault()?.Options as CSharpParseOptions, path: file.Path + ".module.g.cs"));
        }
        return compilation.AddSyntaxTrees(trees);
    }

    public static INamedTypeSymbol? Resolve(Compilation compilation, string name, IEnumerable<string> imports, string? ns)
    {
        name = name.Replace("global::", "");
        if (name.Contains('.') && compilation.GetTypeByMetadataName(name) is { } exact) return exact;
        foreach (var scope in TemplateAnalyzer.EnclosingNamespaces(ns))
            if (compilation.GetTypeByMetadataName(scope + "." + name) is { } local) return local;
        if (compilation.GetTypeByMetadataName(name) is { } global) return global;
        var imported = imports.Select(n => compilation.GetTypeByMetadataName(n.TrimEnd(';') + "." + name))
            .OfType<INamedTypeSymbol>().Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default).Take(2).ToArray();
        return imported.Length == 1 ? imported[0] : null;
    }

    public static bool IsModule(INamedTypeSymbol type, Compilation compilation)
    {
        return type.IsStatic && type.Arity == 0 &&
        type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == AttributeName) &&
        compilation.IsSymbolAccessibleWithin(type, compilation.Assembly) &&
        Method("Apply", new[] { "BubuUI.Rendering.StyleRegistry" }) &&
        Method("ApplyScoped", new[] { "BubuUI.Rendering.StyleRegistry", "System.Type", "int" });
        bool Method(string name, string[] parameters) => type.GetMembers(name).OfType<IMethodSymbol>().Any(m =>
            m.IsStatic && m.Arity == 0 && m.ReturnsVoid && m.DeclaredAccessibility == Accessibility.Public &&
            m.Parameters.Select(p => p.Type.ToDisplayString()).SequenceEqual(parameters) && m.Parameters.All(p => p.RefKind == RefKind.None));
    }
}
