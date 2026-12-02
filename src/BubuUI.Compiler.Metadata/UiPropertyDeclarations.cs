using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace BubuUI.Compiler.Metadata;

/// <summary>Shared by the generator, catalog and language service. Never executes user code.</summary>
public static class UiPropertyDeclarations
{
    public sealed record Output(string HintName, string Source);
    public sealed record Problem(string Message, UiSourceLocation Source);
    public sealed record Result(IReadOnlyList<Output> Sources, IReadOnlyList<Problem> Problems)
    {
        public bool Equals(Result? other) => other is not null && Sources.SequenceEqual(other.Sources) && Problems.SequenceEqual(other.Problems);
        public override int GetHashCode()
        {
            var hash = 17;
            foreach (var source in Sources) hash = unchecked(hash * 31 + source.GetHashCode());
            foreach (var problem in Problems) hash = unchecked(hash * 31 + problem.GetHashCode());
            return hash;
        }
    }
    private static Problem At(string message, Location location)
    {
        var line = location.GetMappedLineSpan();
        return new(message, new UiSourceLocation(line.Path, location.SourceSpan.Start, location.SourceSpan.Length,
            line.StartLinePosition.Line, line.StartLinePosition.Character, line.EndLinePosition.Line, line.EndLinePosition.Character));
    }
    public const string AttributeName = "BubuUI.UiPropertyAttribute";
    private static readonly SymbolDisplayFormat TypeFormat = SymbolDisplayFormat.FullyQualifiedFormat
        .WithMiscellaneousOptions(SymbolDisplayFormat.FullyQualifiedFormat.MiscellaneousOptions | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    public static Result Generate(Compilation compilation)
    {
        var sources = new List<Output>();
        var problems = new List<Problem>();
        var attributeType = compilation.GetTypeByMetadataName(AttributeName);
        var ownerBase = compilation.GetTypeByMetadataName("BubuUI.UiObject");
        var elementBase = compilation.GetTypeByMetadataName("BubuUI.Element");
        if (attributeType is null || ownerBase is null) return new(sources, problems);
        foreach (var type in Walk(compilation.Assembly.GlobalNamespace))
        foreach (var property in type.GetMembers().OfType<IPropertySymbol>())
        {
            if (property.PartialDefinitionPart is not null) continue;
            var attribute = property.GetAttributes().FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, attributeType));
            if (attribute is null) continue;
            var syntax = property.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() as PropertyDeclarationSyntax;
            if (syntax is null)
            {
                if (property.Locations.FirstOrDefault(l => l.IsInSource) is { } location) problems.Add(At("[UiProperty] does not support indexers or explicit interface properties.", location));
                continue;
            }
            // Already expanded in a catalog view. Do not regenerate or diagnose our own output.
            if (property.PartialImplementationPart?.DeclaringSyntaxReferences.Any(r => r.SyntaxTree.FilePath.EndsWith(".uiprop.g.cs", StringComparison.Ordinal)) == true) continue;
            string? error = null;
            bool Derives(INamedTypeSymbol t, INamedTypeSymbol? root) { for (var b = t; b is not null; b = b.BaseType) if (SymbolEqualityComparer.Default.Equals(b, root)) return true; return false; }
            var containers = new Stack<INamedTypeSymbol>();
            for (var t = type; t is not null; t = t.ContainingType) containers.Push(t);
            if (!Derives(type, ownerBase)) error = "[UiProperty] requires a UiObject-derived owner.";
            else if (containers.Any(t => t.TypeKind != TypeKind.Class || t.IsRecord || t.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is not TypeDeclarationSyntax d || !d.Modifiers.Any(SyntaxKind.PartialKeyword)))) error = "[UiProperty] requires partial class declarations, including containing types; records are not supported.";
            else if (!syntax.Modifiers.Any(SyntaxKind.PartialKeyword) || property.RefKind != RefKind.None || property.IsStatic || property.IsIndexer || property.IsAbstract || property.IsVirtual || property.IsOverride || property.IsRequired || property.ExplicitInterfaceImplementations.Length != 0 || property.DeclaredAccessibility != Accessibility.Public || property.GetMethod?.DeclaredAccessibility != Accessibility.Public || property.SetMethod?.DeclaredAccessibility != Accessibility.Public || property.SetMethod.IsInitOnly || syntax.Initializer is not null || syntax.ExpressionBody is not null || syntax.AccessorList?.Accessors.Count != 2 || syntax.AccessorList.Accessors.Any(a => a.Body is not null || a.ExpressionBody is not null) || property.PartialImplementationPart is not null)
                error = "[UiProperty] requires a public instance partial property with public get; set;, no initializer or implementation; init, required, virtual and override are not supported.";
            else if (property.Type.IsRefLikeType || property.Type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer or TypeKind.Delegate) error = "This property type is not supported by [UiProperty].";
            else if (type.GetMembers(property.Name + "Property").Length != 0) error = "The generated property field conflicts with an existing member.";
            else if (property.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() is "BubuUI.UiIgnoreAttribute" or "BubuUI.UiSlotAttribute" or "BubuUI.UiContentAttribute")) error = "[UiProperty] cannot be combined with UiIgnore, UiSlot or UiContent.";
            for (var b = type.BaseType; b is not null && error is null; b = b.BaseType)
                if (b.GetMembers(property.Name + "Property").Length != 0 || b.GetMembers(property.Name).OfType<IPropertySymbol>().Any(p => p.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, attributeType)))) error = "A UiProperty cannot hide an inherited framework property.";
            var values = attribute.NamedArguments.ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal);
            var instanceDefault = type.GetMembers(UiPropertyInitializers.FieldName(property.Name))
                .OfType<IFieldSymbol>().FirstOrDefault(UiPropertyInitializers.IsDefaultField);
            if (instanceDefault is not null && values.ContainsKey("DefaultValue"))
                error ??= "A .bui property initializer cannot be combined with DefaultValue.";
            if (instanceDefault is not null && property.Type.IsReferenceType && property.NullableAnnotation == NullableAnnotation.NotAnnotated)
            {
                var declaration = (VariableDeclaratorSyntax)instanceDefault.DeclaringSyntaxReferences[0].GetSyntax();
                var constant = compilation.GetSemanticModel(declaration.SyntaxTree).GetConstantValue(declaration.Initializer!.Value);
                if (constant.HasValue && constant.Value is null) error ??= "Null is not a valid default for this property.";
            }
            bool Flag(string name) => values.TryGetValue(name, out var v) && v.Value is true;
            var styleable = Flag("Styleable");
            var effects = values.TryGetValue("Effects", out var effect) && effect.Value is int bits ? bits : 0;
            if (error is null && effects != 0 && effects != 1 && effects != 3 && effects != 7) error = "Effects must be None, Paint, Arrange or Measure (or their valid combinations).";
            if (error is null && !Derives(type, elementBase) && (styleable || effects != 0 || Flag("Inherits") || Flag("Animatable"))) error = "Visual property options require an Element owner.";
            if (error is null && Flag("Animatable") && (!styleable || effects != 1 || Flag("Inherits"))) error = "Animatable requires Styleable=true, Effects=Paint and Inherits=false.";
            var typeName = property.Type.ToDisplayString(TypeFormat);
            var defaultExpression = "default(" + typeName + ")";
            if (values.TryGetValue("DefaultValue", out var defaultValue))
            {
                if (defaultValue.Kind == TypedConstantKind.Array || defaultValue.Kind == TypedConstantKind.Type || defaultValue.Kind == TypedConstantKind.Error) error ??= "DefaultValue must be a scalar constant compatible with the property type.";
                else if (defaultValue.IsNull)
                {
                    if (property.Type.IsValueType && property.Type.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T || property.Type.IsReferenceType && property.NullableAnnotation == NullableAnnotation.NotAnnotated) error ??= "Null is not a valid default for this property.";
                    defaultExpression = "default(" + typeName + ")";
                }
                else
                {
                    var literal = defaultValue.ToCSharpString();
                    // Let Roslyn check constant conversion/overflow using an ordinary typed initializer.
                    var tree = CSharpSyntaxTree.ParseText("#nullable enable\nclass __UiDefaultCheck { " + typeName + " value = " + literal + "; }", (CSharpParseOptions)syntax.SyntaxTree.Options);
                    var check = compilation.AddSyntaxTrees(tree);
                    if (check.GetSemanticModel(tree).GetDiagnostics().Any(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)) error ??= "DefaultValue is not implicitly convertible to the property type.";
                    defaultExpression = literal;
                }
            }
            else if (instanceDefault is null && property.Type.IsReferenceType && property.NullableAnnotation == NullableAnnotation.NotAnnotated) error ??= "Non-nullable reference properties require an explicit non-null DefaultValue or a .bui property initializer.";
            if (instanceDefault is not null) defaultExpression = "default!";
            var callbacks = new Dictionary<string, string>();
            foreach (var name in new[] { "Coerce", "Validate" })
            {
                if (!values.TryGetValue(name, out var value)) continue;
                var methodName = value.Value as string;
                var methods = new List<IMethodSymbol>();
                for (var b = type; b is not null; b = b.BaseType)
                    methods.AddRange(b.GetMembers(methodName ?? "").OfType<IMethodSymbol>().Where(m => compilation.IsSymbolAccessibleWithin(m, type)));
                var matching = methods.Where(m => m.IsStatic && !m.IsGenericMethod && m.Parameters.Length == 1 && m.Parameters[0].RefKind == RefKind.None && SymbolEqualityComparer.IncludeNullability.Equals(m.Parameters[0].Type, property.Type) && (name == "Coerce" ? SymbolEqualityComparer.IncludeNullability.Equals(m.ReturnType, property.Type) : m.ReturnType.SpecialType == SpecialType.System_Boolean)).ToArray();
                if (matching.Length != 1 || string.IsNullOrEmpty(methodName)) error ??= name + " must name one accessible static method with signature " + (name == "Coerce" ? typeName : "bool") + " Method(" + typeName + " value).";
                else callbacks[name] = "static (_, value) => " + matching[0].ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + ".@" + matching[0].Name + "(value)";
            }
            if (error is not null) { problems.Add(At(error, syntax.Identifier.GetLocation())); continue; }
            var text = new StringBuilder("// <auto-generated/>\n#nullable enable\n");
            if (!type.ContainingNamespace.IsGlobalNamespace) text.Append("namespace ").Append(type.ContainingNamespace.ToDisplayString()).AppendLine(" {");
            foreach (var c in containers)
            {
                text.Append(c.DeclaredAccessibility switch { Accessibility.Public => "public ", Accessibility.Internal => "internal ", Accessibility.Private => "private ", Accessibility.Protected => "protected ", Accessibility.ProtectedOrInternal => "protected internal ", Accessibility.ProtectedAndInternal => "private protected ", _ => "" });
                if (c.IsStatic) text.Append("static ");
                text.Append("partial class @").Append(c.Name);
                if (c.Arity > 0) text.Append('<').Append(string.Join(", ", c.TypeParameters.Select(t => "@" + t.Name))).Append('>');
                text.AppendLine(" {");
            }
            text.Append("[global::BubuUI.UiPropertyMetadata(Styleable = ").Append(styleable ? "true" : "false").AppendLine(")]");
            if (Flag("Animatable")) text.AppendLine("[global::BubuUI.UiAnimatable]");
            text.Append("public static readonly global::BubuUI.UiProperty<").Append(typeName).Append("> @").Append(property.Name).Append("Property = global::BubuUI.UiProperty<").Append(typeName).Append(">.Register<").Append(type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)).Append(">(").Append(SymbolDisplay.FormatLiteral(property.Name, true)).Append(", ").Append(defaultExpression).Append(", new global::BubuUI.UiPropertyOptions<").Append(typeName).AppendLine("> {");
            text.Append("Styleable = ").Append(styleable ? "true" : "false").Append(", Effects = (global::BubuUI.PropertyEffects)").Append(effects).Append(", Inherits = ").Append(Flag("Inherits") ? "true" : "false").Append(", Animatable = ").Append(Flag("Animatable") ? "true" : "false");
            foreach (var cb in callbacks) text.Append(", ").Append(cb.Key).Append(" = ").Append(cb.Value);
            if (instanceDefault is not null)
                text.Append(", DefaultValueProvider = static owner => ((")
                    .Append(type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)).Append(")owner).")
                    .Append(instanceDefault.Name);
            text.AppendLine(" });");
            text.Append("public partial ").Append(typeName).Append(" @").Append(property.Name).Append(" { get => GetValue(@").Append(property.Name).Append("Property); set => SetValue(@").Append(property.Name).AppendLine("Property, value); }");
            foreach (var c in containers) text.AppendLine("}");
            if (!type.ContainingNamespace.IsGlobalNamespace) text.AppendLine("}");
            var identity = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + "." + property.Name;
            var hint = string.Concat(identity.Select(c => char.IsLetterOrDigit(c) ? c.ToString() : "_" + ((int)c).ToString("x4"))) + ".uiprop.g.cs";
            sources.Add(new(hint, text.ToString()));
        }
        return new(sources, problems);
    }

    public static Compilation Expand(Compilation compilation)
    {
        var result = Generate(compilation);
        var options = compilation.SyntaxTrees.FirstOrDefault()?.Options as CSharpParseOptions ?? CSharpParseOptions.Default;
        return compilation.AddSyntaxTrees(result.Sources.Select(s => CSharpSyntaxTree.ParseText(s.Source, options, s.HintName)));
    }
    private static IEnumerable<INamedTypeSymbol> Walk(INamespaceSymbol ns)
    {
        foreach (var child in ns.GetNamespaceMembers()) foreach (var type in Walk(child)) yield return type;
        foreach (var type in ns.GetTypeMembers()) foreach (var nested in Walk(type)) yield return nested;
    }
    private static IEnumerable<INamedTypeSymbol> Walk(INamedTypeSymbol type)
    {
        yield return type;
        foreach (var child in type.GetTypeMembers()) foreach (var nested in Walk(child)) yield return nested;
    }
}
