using BubuUI.Compiler;
using Microsoft.CodeAnalysis;
using Node = BubuUI.LanguageServer.Analysis.StyleDocument.Node;

namespace BubuUI.LanguageServer.Analysis;

internal sealed partial class StyleLanguageProvider
{
    private IEnumerable<UiCompletionItem> LiteralCandidates(UiPropDef property)
    {
        foreach (var value in property.TypeShape.EnumMembers)
            yield return new(value, UiCompletionKind.EnumMember, property.ClrTypeDisplayName);
        foreach (var value in _catalog.FindLiteralParser(property.TypeShape.CanonicalKey)?.Candidates ?? [])
            yield return new(value, UiCompletionKind.LiteralValue);
        if (property.TypeShape.CanonicalKey == "bool")
        {
            yield return new("true", UiCompletionKind.Keyword);
            yield return new("false", UiCompletionKind.Keyword);
        }
    }

    private static (string Name, int Open)? ActiveFunction(Node? node, int offset)
    {
        if (node is null) return null;
        var stack = new Stack<int>();
        for (var i = 0; i < node.Header.Count && node.Header[i].Span.Start < offset; i++)
        {
            if (node.Header[i].Value == "(") stack.Push(i);
            else if (node.Header[i].Value == ")" && stack.Count > 0) stack.Pop();
        }
        return stack.TryPeek(out var open) && open > 0 ? (node.Header[open - 1].Value, node.Header[open].Span.End) : null;
    }

    private bool AllowsTransitions(Node? node)
    {
        if (_document.Inline) return true;
        if (node is not { Block: true }) node = node?.Parent;
        if (node is null) return false;
        for (var current = node; current is not null; current = current.Parent)
            if (current.Header.Any(t => t.Value == ":") || current.Header.FirstOrDefault()?.Value is "@states" or "@transition") return false;
        return true;
    }

    private IEnumerable<UiPropDef> AnimatableProperties(Node? rule)
    {
        foreach (var property in Target(rule)?.Properties.Values ?? Enumerable.Empty<UiPropDef>())
        {
            var owner = _compilation?.GetTypeByMetadataName(property.DeclaringTypeName.Replace("global::", ""));
            var field = owner?.GetMembers(property.PropertyFieldName).OfType<IFieldSymbol>().SingleOrDefault();
            var value = (field?.Type as INamedTypeSymbol)?.TypeArguments.FirstOrDefault();
            if (field?.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "BubuUI.UiAnimatableAttribute") == true &&
                (value?.SpecialType == SpecialType.System_Double || value?.ToDisplayString() == "BubuUI.UiColor")) yield return property;
        }
    }

    private UiCompletionList? TransitionComplete(int offset, int start, int end, Node? node)
    {
        var name = node?.Header.FirstOrDefault()?.Value;
        var block = name == "@transition" ? node : node?.Parent?.Header.FirstOrDefault()?.Value == "@transition" ? node.Parent : null;
        if (block is null && name != "transition") return null;
        var items = new List<UiCompletionItem>();
        void Properties(Node? rule)
        {
            if (AllowsTransitions(rule))
                items.AddRange(AnimatableProperties(rule).Select(p => new UiCompletionItem(p.Name, UiCompletionKind.StyleProperty, p.ClrTypeDisplayName)));
        }
        void Values(string field)
        {
            foreach (var value in field == "Easing" ? StyleTransitions.EasingNames : new[] { "100ms", "140ms", "200ms", "1s" })
                items.Add(new(value, UiCompletionKind.LiteralValue, field == "Easing" ? "Transition easing" : "Transition duration"));
        }
        if (block is not null)
        {
            if (node == block && (!block.Block || offset <= block.Open)) Properties(block.Parent);
            else if (node != block && node!.Header.Count > 1 && node.Header[1].Value == ":" && start >= node.Header[1].Span.End)
            {
                if (name is "Duration" or "Easing") Values(name);
            }
            else
                foreach (var field in new[] { "Duration", "Easing" })
                    if (!block.Children.Any(c => c != node && c.Header.FirstOrDefault()?.Value == field))
                        items.Add(new(field, UiCompletionKind.StyleProperty, field == "Duration" ? "Time in ms or s" : "Transition easing",
                            InsertText: field + (_document.Text[end..].TrimStart().StartsWith(':') ? "" : ": ")));
        }
        else if (node!.Header.Count > 1 && node.Header[1].Value == ":" && start >= node.Header[1].Span.End)
        {
            var preceding = _document.Text[node.Header[1].Span.End..start].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (preceding.Length == 0) Properties(node.Parent);
            else if (preceding.Length == 1) Values("Duration");
            else if (preceding.Length == 2) Values("Easing");
        }
        else return null;
        var prefix = _document.Text[start..offset];
        return new(new(start, end - start), items.Where(i => i.Label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToArray());
    }
}
