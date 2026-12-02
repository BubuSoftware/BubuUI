namespace BubuUI.Controls;

/// <summary>A reusable, lazy visual-tree browser. The inspected elements are never reparented.</summary>
public class ElementTreeView : TreeView
{
    private readonly Dictionary<Element, TreeViewItem> _nodes = new();
    private HashSet<Element> _expanded = [];
    private Element? _root;
    private bool _refreshing;
    public Element? RootElement { get => _root; set { _root = value; Refresh(); } }
    public Element? SelectedElement => SelectedItem?.Item as Element;
    public Action<Element?>? SelectedElementChanged { get; set; }

    public ElementTreeView()
    {
        SelectedItemChanged = item => { if (!_refreshing) SelectedElementChanged?.Invoke(item?.Item as Element); };
    }

    public void Refresh()
    {
        var selected = SelectedElement;
        _expanded = _nodes.Where(pair => pair.Value.IsExpanded).Select(pair => pair.Key).ToHashSet();
        _refreshing = true;
        try
        {
            Select(null);
            var old = Children.ToArray();
            Children.Clear();
            foreach (var child in old) child.Dispose();
            _nodes.Clear();
            if (_root is { IsDisposed: false } root)
            {
                var node = CreateNode(root);
                Children.Add(node);
                node.IsExpanded = true;
            }
        }
        finally { _refreshing = false; }
        if (selected is not null) Reveal(selected);
    }

    private TreeViewItem CreateNode(Element element)
    {
        var node = new TreeViewItem
        {
            Item = element,
            Header = element.GetType().Name + (element.Part is { } part ? $" [{part}]" : ""),
            HeaderHeight = 28, Indent = 16, HeaderPadding = 24, Gap = 0,
        };
        node.SetValue(TextBlock.FontSizeProperty, 12);
        _nodes[element] = node;
        if (element.VisualChildren.Count > 0)
            node.ChildrenFactory = () => element.IsDisposed ? [] : element.VisualChildren.Select(CreateNode).ToArray();
        node.IsExpanded = _expanded.Contains(element);
        return node;
    }

    /// <summary>Expands the path to an element, including branches not previously materialized.</summary>
    public bool Reveal(Element element)
    {
        if (element.IsDisposed) return false;
        var path = new Stack<Element>();
        for (var current = element; current is not null; current = current.Parent)
        {
            path.Push(current);
            if (ReferenceEquals(current, _root)) break;
        }
        if (path.Count == 0 || !ReferenceEquals(path.Peek(), _root)) return false;
        while (path.TryPop(out var part))
        {
            if (!_nodes.TryGetValue(part, out var node)) return false;
            if (path.Count > 0) node.IsExpanded = true;
            else Select(node);
        }
        return true;
    }
}
