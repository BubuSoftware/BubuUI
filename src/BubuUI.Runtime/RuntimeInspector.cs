using System.Globalization;
using BubuUI.Elements;
using Microsoft.Extensions.DependencyInjection;
using static BubuUI.Element;

namespace BubuUI;

/// <summary>Opt-in, independent runtime inspector window. Use only on the UI thread.</summary>
public sealed class RuntimeInspector : IDisposable
{
    private readonly Window _owner;
    private readonly Application? _application;
    private Application? _runningApplication;
    private Element? _root;
    private ElementTreeView _tree = null!;
    private PropertyGrid _properties = null!;
    private BoxModelView _boxModel = null!;
    private bool _picking, _disposed;

    private RuntimeInspector(Window owner, Application? application)
    {
        _owner = owner;
        _application = application;
        Rebind();
    }

    /// <summary>Enables F12 without changing the application's content or layout.</summary>
    public static RuntimeInspector Attach(Window window, Application? application = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.EnsureInitialized();
        if (window.Inspector is { } existing) return existing;
        if (window.Content is null) throw new InvalidOperationException("The window must have content.");
        return window.Inspector = new RuntimeInspector(window, application);
    }

    public Element? InspectedRoot => _owner.Content;
    public Element? SelectedElement { get; private set; }
    public Window? DebugWindow { get; private set; }
    public bool IsOpen => DebugWindow is { IsDisposed: false };

    internal void Rebind()
    {
        if (_root is not null)
        {
            _root.InspectionTarget = null;
            _root.RemoveHandler(PreviewKeyDownEvent, OnKey);
            _root.RemoveHandler(PreviewPointerPressedEvent, OnPick);
        }
        _root = _owner.Content;
        if (_root is not null)
        {
            _root.AddHandler(PreviewKeyDownEvent, OnKey);
            _root.AddHandler(PreviewPointerPressedEvent, OnPick);
        }
        if (IsOpen) Refresh();
    }

    private void OnKey(RoutedEventArgs e)
    {
        if (e is not KeyEventArgs { Key: Key.F12, Modifiers: KeyModifiers.None } key) return;
        e.Handled = true;
        if (key.IsRepeat) return;
        if (IsOpen) Close(); else Open();
    }

    private void OnPick(RoutedEventArgs e)
    {
        if (!IsOpen || !_picking || e.Source is not { } target || !Contains(target)) return;
        _picking = false;
        Select(target);
        e.Handled = true;
    }

    /// <summary>Runs an independent, non-modal window loop; returns when that window closes.</summary>
    public void Open()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsOpen) return;
        var app = _application ?? Application.Current
            ?? throw new InvalidOperationException("No application is available for the inspector window.");
        var lifetime = app.Services.GetService<IWindowLifetime>()
            ?? throw new InvalidOperationException("Runtime inspection requires a desktop window lifetime.");
        _tree = new ElementTreeView();
        _tree.SelectedElementChanged = element =>
        {
            if (element is not null && !ReferenceEquals(SelectedElement, element) && Contains(element)) Select(element);
        };
        _properties = new PropertyGrid();
        var pane = new DockPanel { Padding = 12, Background = new(240, 243, 248), Foreground = new(20, 24, 32), ClipToBounds = true };
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Gap = 8 };
        toolbar.Children.Add(ActionButton("Refresh", Refresh));
        toolbar.Children.Add(ActionButton("Pick element in application", () => _picking = true));
        toolbar.Children.Add(ActionButton("Close (F12)", Close));
        DockPanel.SetDock(toolbar, Dock.Top);
        pane.Children.Add(toolbar);
        var treeScroll = new ScrollViewer { Width = 320, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        treeScroll.Children.Add(_tree);
        DockPanel.SetDock(treeScroll, Dock.Left);
        pane.Children.Add(treeScroll);
        var propertyScroll = new ScrollViewer { Padding = 8 };
        var details = new StackPanel { Gap = 8 };
        _boxModel = new BoxModelView();
        details.Children.Add(_boxModel);
        details.Children.Add(_properties);
        propertyScroll.Children.Add(details);
        pane.Children.Add(propertyScroll);
        pane.AddHandler(PreviewKeyDownEvent, OnKey);
        pane.AddHandler(KeyDownEvent, e =>
        {
            if (e is KeyEventArgs { Key: Key.Escape }) { Close(); e.Handled = true; }
        });
        var window = new Window
        {
            Title = $"BubuUI DevTools — {_owner.Title}", Width = 1040, Height = 760,
            Content = pane, Theme = _owner.Theme, CloseOnEscape = false,
        };
        DebugWindow = window;
        _runningApplication = app;
        try
        {
            Refresh();
            lifetime.RunWindow(app, window, modal: false);
        }
        finally
        {
            if (_root is not null) _root.InspectionTarget = null;
            DebugWindow = null;
            _runningApplication = null;
            _picking = false;
            SelectedElement = null;
            window.Dispose();
            _tree = null!;
            _properties = null!;
            _boxModel = null!;
        }
    }

    public void Close()
    {
        if (_root is not null) _root.InspectionTarget = null;
        if (DebugWindow is { } window) _runningApplication?.RequestWindowClose(window);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Close();
        if (_root is not null)
        {
            _root.RemoveHandler(PreviewKeyDownEvent, OnKey);
            _root.RemoveHandler(PreviewPointerPressedEvent, OnPick);
            _root = null;
        }
        if (ReferenceEquals(_owner.Inspector, this)) _owner.Inspector = null;
    }
    private bool Contains(Element element)
    {
        if (element.IsDisposed) return false;
        for (var current = element; current is not null; current = current.Parent)
            if (ReferenceEquals(current, InspectedRoot)) return true;
        return false;
    }

    /// <summary>Refreshes the snapshot after application updates or hot reload.</summary>
    public void Refresh()
    {
        if (!IsOpen) return;
        var selected = SelectedElement;
        _tree.RootElement = InspectedRoot;
        if (InspectedRoot is not { IsDisposed: false } root)
        {
            SelectedElement = null;
            _boxModel.Target = null;
            _properties.SetEntries([ReadOnly("Status", "Application content is no longer available.")]);
            return;
        }
        Select(selected is not null && Contains(selected) ? selected : root);
    }

    public void Select(Element element)
    {
        if (!Contains(element)) throw new ArgumentException("Element must belong to the inspected tree.", nameof(element));
        if (!IsOpen) return;
        SelectedElement = element;
        if (_root is not null) _root.InspectionTarget = element;
        _boxModel.Target = element;
        if (!_tree.Reveal(element))
        {
            _tree.Refresh();
            _tree.Reveal(element);
        }
        var entries = new List<PropertyGridEntry>
        {
            ReadOnly("Type", element.GetType().FullName ?? element.GetType().Name),
            ReadOnly("Layout (parent)", $"{element.FinalRect.X:0.##}, {element.FinalRect.Y:0.##} / {element.FinalRect.Width:0.##} × {element.FinalRect.Height:0.##}"),
            ReadOnly("Desired size", $"{element.DesiredSize.Width:0.##} × {element.DesiredSize.Height:0.##}"),
            ReadOnly("Classes", string.Join(" ", element.Classes)),
            ReadOnly("States", element.PseudoStates.ToString()),
            ReadOnly("Render version", element.RenderVersion.ToString()),
            NumberEntry(element, WidthProperty, auto: true),
            NumberEntry(element, HeightProperty, auto: true),
            NumberEntry(element, MarginProperty),
            EnumEntry(element, HorizontalAlignmentProperty),
            EnumEntry(element, VerticalAlignmentProperty),
            Entry(element, BackgroundProperty, ColorText, UiColor.Parse),
            Entry(element, ForegroundProperty, ColorText, UiColor.Parse),
            Entry(element, IsVisibleProperty, v => v.ToString(), bool.Parse, ["True", "False"]),
            Entry(element, IsHitTestVisibleProperty, v => v.ToString(), bool.Parse, ["True", "False"]),
            EnumEntry(element, FocusVisualModeProperty),
        };
        if (element is StackPanelBase)
            entries.Add(EnumEntry(element, StackPanelBase.OrientationProperty));
        if (element is TextBlock)
        {
            entries.Add(EnumEntry(element, TextBlock.TextWrappingProperty));
            entries.Add(NumberEntry(element, TextBlock.FontSizeProperty));
        }
        if (element is Panel) entries.Add(NumberEntry(element, Panel.PaddingProperty));
        if (element is Border) entries.Add(NumberEntry(element, Border.BorderThicknessProperty));
        _properties.SetEntries(entries);
    }

    private static PropertyGridEntry ReadOnly(string name, string value) => new() { Name = name, Read = () => value };
    private PropertyGridEntry EnumEntry<T>(Element element, StyledProperty<T> property) where T : struct, Enum =>
        Entry(element, property, v => v.ToString(), text => Enum.Parse<T>(text), Enum.GetNames<T>());
    private PropertyGridEntry NumberEntry(Element element, StyledProperty<double> property, bool auto = false) =>
        Entry(element, property, v => double.IsNaN(v) ? "auto" : v.ToString(CultureInfo.InvariantCulture), text =>
        {
            if (auto && text.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase)) return double.NaN;
            var value = double.Parse(text, CultureInfo.InvariantCulture);
            if (!double.IsFinite(value) || value < 0) throw new FormatException(auto ? "Use a non-negative number or auto." : "Use a non-negative number.");
            return value;
        });

    private PropertyGridEntry Entry<T>(Element element, StyledProperty<T> property, Func<T, string> format,
        Func<string, T> parse, IReadOnlyList<string>? choices = null) => new()
    {
        Name = property.Name,
        Read = () => format(element.GetValue(property)),
        Write = text =>
        {
            if (!Contains(element)) throw new InvalidOperationException("Element removed; refresh the tree.");
            element.SetValue(property, parse(text));
        },
        Reset = () =>
        {
            if (!Contains(element)) throw new InvalidOperationException("Element removed; refresh the tree.");
            element.ClearLocalValue(property);
        },
        Choices = choices,
    };
    private static string ColorText(UiColor c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}{c.A:X2}";
    private static Button ActionButton(string text, Action action)
    {
        var button = new Button { Label = text, Padding = 4, LabelAlignment = HorizontalAlignment.Left };
        button.AddHandler(Button.ClickEvent, e => { action(); e.Handled = true; });
        return button;
    }
}
