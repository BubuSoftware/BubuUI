using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace BubuUI.Compiler.Metadata;

/// <summary>Lowers template property shorthand and instance defaults without moving expressions out of scope.</summary>
public static class UiPropertyInitializers
{
    private const string Annotation = "BubuUI.InstanceDefault";
    public static string FieldName(string propertyName) => "__buiDefault_" + propertyName;
    public static bool IsDefaultField(IFieldSymbol field) => field.DeclaringSyntaxReferences
        .Any(r => r.GetSyntax().HasAnnotations(Annotation));

    public sealed record Insertion(int Offset, string Text);

    // The insertion ends before the authored '='. The original initializer becomes a field
    // initializer, retaining target typing, lexical scope, evaluation order and per-instance lifetime.
    public static IReadOnlyList<Insertion> Insertions(string code, IEnumerable<string> properties,
        IEnumerable<string>? preprocessorSymbols = null)
    {
        var names = new HashSet<string>(properties, StringComparer.Ordinal);
        if (names.Count == 0) return Array.Empty<Insertion>();
        const string prefix = "class __Code {\n";
        var options = CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols ?? Array.Empty<string>());
        var root = CSharpSyntaxTree.ParseText(prefix + code + "\n}", options).GetRoot();
        var insertions = new List<Insertion>();
        foreach (var property in root.DescendantNodes().OfType<ClassDeclarationSyntax>().First().Members
            .OfType<PropertyDeclarationSyntax>().Where(p => names.Contains(p.Identifier.ValueText)))
        {
            if (!property.Modifiers.Any(SyntaxKind.PartialKeyword))
                insertions.Add(new Insertion(property.Type.SpanStart - prefix.Length, "partial"));
            if (property.Initializer is not null)
                insertions.Add(new Insertion(property.Initializer.SpanStart - prefix.Length,
                    "private readonly " + property.Type + " " + FieldName(property.Identifier.ValueText) + " "));
        }
        return insertions;
    }

    public static Compilation Lower(Compilation compilation, IEnumerable<SyntaxTree> templates)
    {
        var attribute = compilation.GetTypeByMetadataName(UiPropertyDeclarations.AttributeName);
        if (attribute is null) return compilation;
        var replacements = new List<(SyntaxTree Old, SyntaxTree New)>();
        foreach (var tree in templates)
        {
            var model = compilation.GetSemanticModel(tree);
            var candidates = tree.GetRoot().DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Where(p => p.Parent is ClassDeclarationSyntax c && c.Parent is not TypeDeclarationSyntax)
                .Where(p => model.GetDeclaredSymbol(p) is IPropertySymbol symbol
                    && symbol.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, attribute)))
                .ToArray();
            var insertions = new List<(int Offset, string Prefix, string? Field)>();
            foreach (var property in candidates)
            {
                if (!property.Modifiers.Any(SyntaxKind.PartialKeyword))
                    insertions.Add((property.Type.SpanStart, "partial", null));
                if (property.Initializer is not null && model.GetDeclaredSymbol(property) is IPropertySymbol symbol
                    && symbol.ContainingType.GetMembers(FieldName(symbol.Name)).Length == 0)
                    insertions.Add((property.Initializer.SpanStart, "private readonly " + property.Type + " ", FieldName(symbol.Name)));
            }
            if (insertions.Count == 0) continue;
            var text = tree.GetText().ToString();
            var result = new StringBuilder();
            var fieldOffsets = new HashSet<int>();
            var position = 0;
            foreach (var insertion in insertions.OrderBy(i => i.Offset))
            {
                var offset = insertion.Offset;
                result.Append(text, position, offset - position);
                result.Append("\n#line hidden\n").Append(insertion.Prefix);
                if (insertion.Field is { } field)
                {
                    fieldOffsets.Add(result.Length);
                    result.Append(field);
                }
                result.AppendLine();
                var mapped = tree.GetMappedLineSpan(new Microsoft.CodeAnalysis.Text.TextSpan(offset, 0));
                result.Append("#line ").Append(mapped.StartLinePosition.Line + 1).Append(" \"")
                    .Append(mapped.Path.Replace("\"", "\\\"")).AppendLine("\"");
                result.Append(' ', mapped.StartLinePosition.Character);
                position = offset;
            }
            result.Append(text, position, text.Length - position);
            var lowered = CSharpSyntaxTree.ParseText(result.ToString(), (CSharpParseOptions)tree.Options, tree.FilePath);
            var root = lowered.GetRoot();
            var fields = root.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Where(v => v.Parent?.Parent is FieldDeclarationSyntax && fieldOffsets.Contains(v.Identifier.SpanStart));
            root = root.ReplaceNodes(fields, (original, rewritten) => rewritten.WithAdditionalAnnotations(new SyntaxAnnotation(Annotation)));
            replacements.Add((tree, lowered.WithRootAndOptions(root, tree.Options)));
        }
        foreach (var pair in replacements) compilation = compilation.ReplaceSyntaxTree(pair.Old, pair.New);
        return compilation;
    }
}
