using System;
namespace BubuUI.Compiler;

/// <summary>Literal conversion shared by stylesheet and inline-style binding.</summary>
public static class TypedStyleValues
{
    public static string[] SplitArguments(string value)
    {
        var parts = new System.Collections.Generic.List<string>();
        var start = 0; var depth = 0; var quoted = false;
        for (var i = 0; i < value.Length; i++)
        {
            if (quoted && value[i] == '\\') { i++; continue; }
            if (value[i] == '"') quoted = !quoted;
            if (quoted) continue;
            if (value[i] == '(') depth++;
            else if (value[i] == ')') depth--;
            else if (value[i] == ',' && depth == 0) { parts.Add(value.Substring(start, i - start)); start = i + 1; }
        }
        parts.Add(value.Substring(start));
        return parts.ToArray();
    }
    public static bool TryLiteral(UiCatalog catalog, UiPropDef property, string value, out string? expression, out string? error)
    {
        if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"') value = value.Substring(1, value.Length - 2);
        return UiLiterals.TryConvert(property.TypeShape, value, catalog.FindLiteralParser(property.TypeShape.CanonicalKey), out expression, out error);
    }
}
