using System.Collections;

namespace BubuUI.Elements;

public class TreeViewItem : StackPanel
{
    public override Rect? GetContentClip() => new Rect(Point.Zero, FinalRect.Size);
    public override FocusVisualGeometry GetFocusVisualGeometry() => new(this, new(Padding, Padding, Math.Max(0, FinalRect.Width - Padding * 2), HeaderHeight), CornerRadius);
    [UiPropertyMetadata(Styleable = true)]
    public static readonly UiProperty<string> HeaderProperty = UiProperty<string>.Register<TreeViewItem>("Header", "", new() { Invalidate = InvalidateKind.Measure });
    [UiPropertyMetadata(Styleable = true)]
    public static readonly UiProperty<bool> IsExpandedProperty = UiProperty<bool>.Register<TreeViewItem>("IsExpanded", false, new() { Invalidate = InvalidateKind.Measure });
    [UiPropertyMetadata(Styleable = true)]
    public static readonly UiProperty<bool> IsSelectedProperty = UiProperty<bool>.Register<TreeViewItem>("IsSelected", false, new() { Invalidate = InvalidateKind.Render });
    public static readonly RoutedEvent ExpandedChangedEvent = new("ExpandedChanged");
    public string Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public bool IsExpanded { get => GetValue(IsExpandedProperty); set => SetValue(IsExpandedProperty, value); }
    public bool IsSelected { get => GetValue(IsSelectedProperty); set => SetValue(IsSelectedProperty, value); }
    public object? Item { get; set; }
    private Func<IEnumerable<TreeViewItem>>? _childrenFactory;
    /// <summary>Loads child nodes on first expansion. Set again to provide a new lazy branch.</summary>
    [UiIgnore] public Func<IEnumerable<TreeViewItem>>? ChildrenFactory
    {
        get => _childrenFactory;
        set { _childrenFactory = value; if (IsExpanded) EnsureChildren(); InvalidateRender(); }
    }
    public bool HasChildren => Children.Count > 0 || _childrenFactory is not null;
    private void EnsureChildren()
    {
        if (_childrenFactory is not { } factory) return;
        var children = factory().ToArray();
        _childrenFactory = null;
        foreach (var child in children) Children.Add(child);
    }
    public override bool IsFocusable => true;
    [UiPropertyMetadata(Styleable = true)]
    public static readonly UiProperty<double> HeaderHeightProperty = UiProperty<double>.Register<TreeViewItem>(nameof(HeaderHeight), 0, new UiPropertyOptions<double> { Styleable = true, Coerce = static (_, value) => Math.Max(0, value), Effects = PropertyEffects.Measure });
    [UiPropertyMetadata(Styleable = true)]
    public static readonly UiProperty<double> IndentProperty = UiProperty<double>.Register<TreeViewItem>(nameof(Indent), 0, new UiPropertyOptions<double> { Styleable = true, Coerce = static (_, value) => Math.Max(0, value), Effects = PropertyEffects.Measure });
    [UiPropertyMetadata(Styleable = true)]
    public static readonly UiProperty<double> HeaderPaddingProperty = UiProperty<double>.Register<TreeViewItem>(nameof(HeaderPadding), 0, new UiPropertyOptions<double> { Styleable = true, Coerce = static (_, value) => Math.Max(0, value), Effects = PropertyEffects.Measure });
    public double HeaderHeight { get => GetValue(HeaderHeightProperty); set => SetValue(HeaderHeightProperty, value); }
    public double Indent { get => GetValue(IndentProperty); set => SetValue(IndentProperty, value); }
    public double HeaderPadding { get => GetValue(HeaderPaddingProperty); set => SetValue(HeaderPaddingProperty, value); }
    public TreeViewItem()
    {
        PropertyChanged += (_, p) => { if (p == IsExpandedProperty) { if (IsExpanded) EnsureChildren(); UpdateChildren(); InvalidateRender(); RaiseEvent(new(ExpandedChangedEvent)); } };
        AddHandler(PointerPressedEvent, e =>
        {
            if (e is not PointerEventArgs p || !IsOwnHeaderSource(e.Source) || PointFromRoot(p.Position).Y < Padding || PointFromRoot(p.Position).Y >= Padding + HeaderHeight) return;
            if (PointFromRoot(p.Position).X < Padding + Indent && HasChildren) IsExpanded = !IsExpanded;
            FindTree()?.Select(this); e.Handled = true;
        });
        AddHandler(KeyDownEvent, e =>
        {
            if (e is not KeyEventArgs k || !ReferenceEquals(e.Source, this)) return;
            if (k.Key == Key.Right) { if (!IsExpanded && HasChildren) IsExpanded = true; else if (Children.OfType<TreeViewItem>().FirstOrDefault() is { } first) { FindTree()?.Select(first); first.RequestFocus(); } }
            else if (k.Key == Key.Left) { if (IsExpanded) IsExpanded = false; else if (FindParentItem() is { } parent) { FindTree()?.Select(parent); parent.RequestFocus(); } }
            else if (k.Key is Key.Space or Key.Enter) FindTree()?.Select(this);
            else return;
            e.Handled = true;
        });
    }
    private bool IsOwnHeaderSource(Element? source)
    {
        for (var element = source; element is not null && !ReferenceEquals(element, this); element = element.Parent)
            if (element is TreeViewItem) return false;
        return source is not null;
    }
    private TreeViewItem? FindParentItem() { for (var p = Parent; p is not null; p = p.Parent) if (p is TreeViewItem item) return item; return null; }
    private TreeView? FindTree() { for (var p = Parent; p is not null; p = p.Parent) if (p is TreeView tree) return tree; return null; }
    private void UpdateChildren() { foreach (var child in Children) child.IsVisible = IsExpanded; }
    protected internal override void OnChildrenChanged() { UpdateChildren(); base.OnChildrenChanged(); }
    protected internal override Size MeasureCore(Size available)
    {
        var header = TextMeasurer.Current.Measure(Header, GetValue(TextBlock.FontSizeProperty));
        var horizontal = Orientation == Orientation.Horizontal;
        double width = 0, height = 0;
        var count = 0;
        foreach (var child in Children)
        {
            child.Measure(new(horizontal ? double.PositiveInfinity : Math.Max(0, available.Width - Padding * 2 - Indent), double.PositiveInfinity));
            if (!IsExpanded || !child.IsVisible) continue;
            if (horizontal) { width += child.DesiredSize.Width; height = Math.Max(height, child.DesiredSize.Height); }
            else { width = Math.Max(width, child.DesiredSize.Width); height += child.DesiredSize.Height; }
            count++;
        }
        var gaps = Math.Max(0, count - 1) * Math.Max(0, Gap);
        if (horizontal) width += gaps; else height += gaps;
        return new(Math.Max(header.Width + HeaderPadding, count > 0 ? width + Indent : 0) + Padding * 2,
            HeaderHeight + height + Padding * 2);
    }
    protected internal override void ArrangeCore(Rect final)
    {
        var horizontal = Orientation == Orientation.Horizontal;
        double x = Padding + Indent, y = Padding + HeaderHeight;
        var first = true;
        foreach (var child in Children)
        {
            if (!IsExpanded || !child.IsVisible) { child.Arrange(new(x, y, 0, 0)); continue; }
            if (!first) { if (horizontal) x += Math.Max(0, Gap); else y += Math.Max(0, Gap); }
            first = false;
            child.Arrange(new(x, y, horizontal ? child.DesiredSize.Width : Math.Max(0, final.Width - Padding * 2 - Indent), child.DesiredSize.Height));
            if (horizontal) x += child.DesiredSize.Width; else y += child.DesiredSize.Height;
        }
    }

}

public class TreeView : StackPanel
{
    public override Rect? GetContentClip() => new Rect(Padding, Padding, Math.Max(0, FinalRect.Width - Padding * 2), Math.Max(0, FinalRect.Height - Padding * 2));
    public override FocusVisualGeometry GetFocusVisualGeometry() => _selected is { IsEffectivelyVisible: true }
        ? _selected.GetFocusVisualGeometry() : base.GetFocusVisualGeometry();
    public static readonly RoutedEvent SelectionChangedEvent = new("SelectionChanged");
    private TreeViewItem? _selected;
    private IEnumerable? _source;
    private System.Collections.Specialized.INotifyCollectionChanged? _observable;
    private readonly HashSet<Element> _generatedRoots = new(ReferenceEqualityComparer.Instance);
    public TreeViewItem? SelectedItem { get => _selected; set => Select(value); }
    public Action<TreeViewItem?>? SelectedItemChanged { get; set; }
    public IEnumerable? ItemsSource
    {
        get => _source;
        set
        {
            if (_observable is not null) _observable.CollectionChanged -= SourceChanged;
            _source = value; _observable = value as System.Collections.Specialized.INotifyCollectionChanged;
            if (_observable is not null) _observable.CollectionChanged += SourceChanged;
            RefreshItems();
        }
    }
    private Func<object?, IEnumerable?>? _childrenSelector;
    private Func<object?, string>? _headerSelector;
    public Func<object?, IEnumerable?>? ChildrenSelector { get => _childrenSelector; set { _childrenSelector = value; if (_source is not null) RefreshItems(); } }
    public Func<object?, string>? HeaderSelector { get => _headerSelector; set { _headerSelector = value; if (_source is not null) RefreshItems(); } }
    public override bool IsVisualTransparent => true;
    public override bool IsFocusable => true;
    public IReadOnlyList<TreeViewItem> VisibleItems => Descendants().OfType<TreeViewItem>().Where(i => i.IsEffectivelyVisible).ToArray();
    public TreeView() => AddHandler(KeyDownEvent, e =>
    {
        if (e is not KeyEventArgs k) return;
        var items = VisibleItems; if (items.Count == 0) return;
        var index = _selected is null ? -1 : items.ToList().IndexOf(_selected);
        switch (k.Key)
        {
            case Key.Down: index = Math.Min(items.Count - 1, index + 1); break;
            case Key.Up: index = Math.Max(0, index - 1); break;
            case Key.Home: index = 0; break;
            case Key.End: index = items.Count - 1; break;
            default: return;
        }
        Select(items[index]); items[index].RequestFocus(); e.Handled = true;
    });
    public void Select(TreeViewItem? item)
    {
        if (ReferenceEquals(_selected, item)) return;
        if (item is not null && !Descendants().Contains(item)) throw new ArgumentException("Selected item must belong to this tree.", nameof(item));
        if (_selected is not null) _selected.IsSelected = false;
        _selected = item; if (item is not null) item.IsSelected = true;
        SelectedItemChanged?.Invoke(item); RaiseEvent(new(SelectionChangedEvent));
    }
    private void SourceChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => RefreshItems();
    public void RefreshItems()
    {
        if (_source is null)
        {
            var removed = Children.Where(_generatedRoots.Contains).ToArray();
            if (_selected is not null && removed.Any(root => ReferenceEquals(root, _selected) || root.Descendants().Contains(_selected))) Select(null);
            foreach (var root in removed) { Children.Remove(root); root.Dispose(); }
            _generatedRoots.Clear();
            return;
        }
        var active = new HashSet<object>(ReferenceEqualityComparer.Instance);
        TreeViewItem Build(object? item, int depth)
        {
            if (depth > 256 || item is not null && !active.Add(item)) throw new InvalidOperationException("Tree data contains a cycle or exceeds 256 levels.");
            var node = new TreeViewItem { Item = item, Header = HeaderSelector?.Invoke(item) ?? item?.ToString() ?? "" };
            try { if (ChildrenSelector?.Invoke(item) is { } children) foreach (var child in children) node.Children.Add(Build(child, depth + 1)); }
            catch { node.Dispose(); throw; }
            finally { if (item is not null) active.Remove(item); }
            return node;
        }
        var next = new List<Element>();
        try { foreach (var item in _source) next.Add(Build(item, 0)); }
        catch { foreach (var item in next) item.Dispose(); throw; }
        Select(null); var old = Children.ToArray(); Children.ReplaceAll(next);
        _generatedRoots.Clear(); _generatedRoots.UnionWith(next);
        foreach (var item in old) item.Dispose();
    }
    protected override void OnDispose() { if (_observable is not null) _observable.CollectionChanged -= SourceChanged; base.OnDispose(); }
}
