using BubuUI.Compiler;
using System.Text.RegularExpressions;
using Token = BubuUI.LanguageServer.Analysis.StyleDocument.Token;
using Node = BubuUI.LanguageServer.Analysis.StyleDocument.Node;

namespace BubuUI.LanguageServer.Analysis;

internal sealed partial class StyleLanguageProvider
{
    internal static IEnumerable<StyleDocument> StyleDocuments(string path, string text, bool includeInline = true)
    {
        if (path.EndsWith(".bss", StringComparison.OrdinalIgnoreCase))
        {
            yield return new(path, text); yield break;
        }
        if (!path.EndsWith(".bui", StringComparison.OrdinalIgnoreCase)) yield break;
        var ast = FrontEnd.Parse(text, path, new List<UiDiagnostic>());
        foreach (var block in ast.Nodes.OfType<UiStyleBlock>())
            yield return new(path, text, block.CodeSpan);
        // The compiler deliberately drops unterminated blocks from its AST. Use its
        // lexer to recognize that one recovery case without matching @style in C# or strings.
        var lexer = new Lexer(text);
        for (var token = lexer.Next(); token.Kind != TokenKind.EndOfFile; token = lexer.Next())
            if (token.Kind == TokenKind.Error && token.Text == "unterminated @style")
            {
                var start = text.IndexOf('{', token.Span.Start) + 1;
                if (start > 0) yield return new(path, text, new(start, text.Length - start));
            }
        if (!includeInline) yield break;
        foreach (var element in Elements(ast.Nodes))
            foreach (var attr in element.Attributes.Where(a => a.Name == "Style" && a.Kind == AttrValueKind.Literal))
            {
                // ValueSpan is the inner literal range; it never includes the delimiters.
                var start = attr.ValueSpan.Start;
                yield return new(path, text, new(start, attr.Value.Length), inline: true);
            }
    }

    private static IEnumerable<Node> Variables(StyleDocument doc) => doc.Nodes.Where(n => !n.Block &&
        n.Header.Count >= 3 && n.Header[0].Value.StartsWith('$') && n.Header[1].Value == ":");
    private Node? VariableAt(Token token) => Variables(_document).LastOrDefault(n => n.Header[0] == token ||
        n.End <= token.Span.Start && n.Header[0].Value == token.Value);

    private IEnumerable<(StyleDocument Doc, Token Token)> StateDeclarations() => _styles.SelectMany(d => d.Nodes
        .Where(n => n.Header.FirstOrDefault()?.Value == "@states")
        .SelectMany(n => n.Children.SelectMany(c => c.Header))
        .Where(t => Regex.IsMatch(t.Value, "^[A-Za-z_][A-Za-z0-9_-]*$"))
        .Select(t => (d, t)));
    private static bool StateToken(Node? node, Token token) => node?.Parent?.Header.FirstOrDefault()?.Value == "@states" ||
        node is not null && (node.Block || node.Header.FirstOrDefault()?.Value == "&" || node.Parent is null) &&
        node.Header.IndexOf(token) > 0 && node.Header[node.Header.IndexOf(token) - 1].Value == ":";
    private IEnumerable<string> StateNames() => States.Concat(StateDeclarations().Select(d => d.Token.Value)).Distinct();

    private UiCompletionList? VariableComplete(int offset, int start, int end, Node? node)
    {
        if (start == 0 || _document.Text[start - 1] != '$') return null;
        start--;
        var prefix = _document.Text[start..offset];
        return new(new(start, end - start), _document.Inline ? [] : Variables(_document).Where(n => n.End <= offset)
            .Select(n => n.Header[0].Value).Distinct().Where(n => n.StartsWith(prefix, StringComparison.Ordinal))
            .Select(n => new UiCompletionItem(n, UiCompletionKind.Variable)).ToArray());
    }

    private UiHoverResult? VariableStateHover(int offset)
    {
        var (token, node, _, _) = Context(offset);
        if (token is null) return null;
        if (token.Value == "@states") return new(token.Span, "**@states { name; ... }** — register custom state selectors across this project.");
        if (token.Value.StartsWith('$') && VariableAt(token) is { } variable)
            return new(token.Span, $"**{token.Value}** — stylesheet variable\n\n`{_document.Text[variable.Header[2].Span.Start..variable.End].TrimEnd(';')}`");
        if (StateToken(node, token) && StateNames().Contains(token.Value)) return new(token.Span, $"**:{token.Value}** — control state selector");
        return null;
    }

    private UiDefinition? VariableStateDefinition(int offset)
    {
        var (token, node, _, _) = Context(offset);
        if (token is null) return null;
        if (token.Value.StartsWith('$') && VariableAt(token) is { } variable)
            return new(_document.Path, variable.Header[0].Span, token.Value, _document.Text);
        if (StateToken(node, token))
        {
            var declarations = StateDeclarations().Where(d => d.Token.Value == token.Value).ToArray();
            if (declarations.Length == 1) return new(declarations[0].Doc.Path, declarations[0].Token.Span, token.Value, declarations[0].Doc.Text);
        }
        return null;
    }

    private UiPrepareRename? VariableStatePrepareRename(int offset)
    {
        var (token, node, _, _) = Context(offset);
        if (token is null) return null;
        if (token.Value.StartsWith('$') && VariableAt(token) is not null) return new(new(token.Span.Start + 1, token.Span.Length - 1), token.Value[1..]);
        if (StateToken(node, token) && !States.Contains(token.Value) && StateDeclarations().Any(d => d.Token.Value == token.Value)) return new(token.Span, token.Value);
        return null;
    }

    private UiRenameResult? VariableStateRename(int offset, string name)
    {
        if (!Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_-]*$") || VariableStatePrepareRename(offset) is null) return null;
        var (token, _, _, _) = Context(offset);
        if (token!.Value.StartsWith('$'))
        {
            var variable = VariableAt(token)!;
            if (Variables(_document).Any(n => n != variable && n.Header[0].Value == "$" + name)) return null;
            var edits = _document.Tokens.Where(t => t.Value == token.Value && VariableAt(t) == variable)
                .Select(t => new UiTextEdit(new(t.Span.Start + 1, t.Span.Length - 1), name)).ToArray();
            return new([new(_document.Path, _document.Text, edits)]);
        }
        if (States.Contains(name) || StateDeclarations().Any(d => d.Token.Value == name && name != token.Value)) return null;
        var files = _styles.Select(d => new UiRenameFile(d.Path, d.Text, d.AllNodes
            .SelectMany(n => n.Header.Where(t => !t.Quoted && t.Value == token.Value && StateToken(n, t)).Select(t => new UiTextEdit(t.Span, name))).ToArray()))
            .Where(f => f.Edits.Count > 0).GroupBy(f => f.Path).Select(g => new UiRenameFile(g.Key, g.First().Text, g.SelectMany(f => f.Edits).DistinctBy(e => e.Span).ToArray())).ToArray();
        return new(files);
    }
}
