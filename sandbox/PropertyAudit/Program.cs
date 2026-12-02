using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BubuUI;
using BubuUI.Controls;
using BubuUI.Rendering;
using BubuUI.Themes.Fluent;
using Calendar = BubuUI.Controls.Calendar;

// Diagnostic observations, not pass/fail tests: an unchanged frame can be intentional
// (e.g. a focus-only property). Interpret results alongside the implementation.
var results = new List<object>();
var types = typeof(StackPanel).Assembly.GetTypes()
    .Where(t => t.IsPublic && !t.IsAbstract && typeof(Element).IsAssignableFrom(t)
        && t.Namespace == "BubuUI.Controls" && t.GetConstructor(Type.EmptyTypes) is not null)
    .OrderBy(t => t.Name).ToArray();
var probes = new (string Name, object Before, object After)[]
{
    ("Background", new UiColor(17, 31, 47), new UiColor(211, 73, 151)),
    ("BorderBrush", new UiColor(17, 31, 47), new UiColor(211, 73, 151)),
    ("Foreground", new UiColor(17, 31, 47), new UiColor(211, 73, 151)),
    ("CornerRadius", 0d, 17d), ("Padding", 0d, 19d), ("Gap", 0d, 19d),
    ("Orientation", Orientation.Vertical, Orientation.Horizontal),
    ("LabelAlignment", HorizontalAlignment.Left, HorizontalAlignment.Right),
    ("GlyphSize", 20d, 48d), ("RowHeight", 36d, 72d),
    ("BorderColor", new UiColor(17, 31, 47), new UiColor(211, 73, 151)),
    ("HorizontalPadding", 4d, 24d), ("VerticalPadding", 4d, 24d),
    ("HeaderHeight", 30d, 60d), ("HeaderPadding", 4d, 24d),
    ("Indent", 20d, 40d), ("ThumbSize", 20d, 40d),
    ("FontSize", 14d, 28d), ("TextWrapping", TextWrapping.NoWrap, TextWrapping.Wrap),
    ("IsIndeterminate", false, true),
};
foreach (var type in types)
foreach (var probe in probes)
{
    var property = type.GetProperty(probe.Name);
    if (property?.SetMethod?.IsPublic != true || property.PropertyType != probe.Before.GetType()) continue;
    try
    {
        using var element = Create(type);
        element.Width = 300; element.Height = 220;
        if (probe.Name == "CornerRadius") element.Background = new UiColor(17, 31, 47);
        element.SetThemeDefaults(FluentTheme.Light);
        using var host = new HeadlessRoot(element) { AvailableSize = new(300, 220) };
        property.SetValue(element, probe.Before);
        host.UpdateLayout();
        var before = Snapshot(element);
        var detailBefore = Detail(element, probe.Name);
        property.SetValue(element, probe.After);
        host.UpdateLayout();
        var after = Snapshot(element);
        results.Add(new { Control = type.Name, Property = probe.Name, Changed = before != after,
            BeforeHash = Hash(before), AfterHash = Hash(after), DetailBefore = detailBefore, DetailAfter = Detail(element, probe.Name) });
    }
    catch (Exception error)
    {
        results.Add(new { Control = type.Name, Property = probe.Name, Error = error.GetBaseException().Message });
    }
}

foreach (var type in new[] { typeof(Button), typeof(ToggleButton), typeof(DropDownButton), typeof(MenuItem), typeof(DataGridColumnHeader) })
{
    using var element = (Button)Create(type);
    element.Width = 300; element.Height = 80;
    element.SetThemeDefaults(FluentTheme.Light);
    using var host = new HeadlessRoot(element);
    host.UpdateLayout();
    using var content = new Border { Width = 60, Height = 20, Background = new UiColor(211, 73, 151) };
    element.Content = content;
    host.UpdateLayout();
    results.Add(new { Control = type.Name, Property = "Content", VisibleInTree = element.Descendants().Contains(content), ContentRect = content.FinalRect.ToString() });
}

foreach (var type in new[] { typeof(CheckBox), typeof(RadioButton), typeof(ToggleSwitch) })
{
    using var element = (CheckBox)Create(type);
    element.IsThreeState = true;
    var states = new List<string>();
    for (var i = 0; i < 3; i++) { element.Toggle(); states.Add($"Checked={element.Checked}, Indeterminate={element.IsIndeterminate}"); }
    results.Add(new { Control = type.Name, Property = "IsThreeState (input)", States = states });
}

foreach (var type in new[] { typeof(Popup), typeof(ContextMenu), typeof(ToolTip) })
foreach (var dimension in new[] { "Width", "Height", "MinWidth", "MinHeight" })
{
    using var popup = (Popup)Create(type);
    popup.SetThemeDefaults(FluentTheme.Light);
    using var host = new HeadlessRoot(popup);
    host.UpdateLayout();
    var before = (popup.TemplateRoot ?? popup.Content)!.FinalRect.Size;
    type.GetProperty(dimension)!.SetValue(popup, 300d);
    host.UpdateLayout();
    var after = (popup.TemplateRoot ?? popup.Content)!.FinalRect.Size;
    results.Add(new { Control = type.Name, Property = dimension + " (popup body)", Before = before.ToString(), After = after.ToString(), Changed = before != after });
}

// Date-bound updates must invalidate retained calendar drawing segments.
using (var calendar = (Calendar)Create(typeof(Calendar)))
{
    calendar.SetThemeDefaults(FluentTheme.Light);
    using var host = new HeadlessRoot(calendar);
    host.UpdateLayout();
    var painter = new ElementPainter(FluentTheme.Light, new TextRecorder());
    var first = Commands(painter.Build(calendar, host.AvailableSize));
    calendar.MinimumDate = new DateTime(2026, 11, 20);
    host.UpdateLayout();
    var retained = Commands(painter.Build(calendar, host.AvailableSize));
    painter.ResetSegments();
    var fresh = Commands(painter.Build(calendar, host.AvailableSize));
    results.Add(new { Control = "Calendar", Property = "MinimumDate (dynamic)", RetainedChanged = first != retained, FreshChanged = first != fresh });
}

using (var grid = (DataGrid)Create(typeof(DataGrid)))
{
    grid.SetThemeDefaults(FluentTheme.Light);
    using var host = new HeadlessRoot(grid);
    host.UpdateLayout();
    var before = Snapshot(grid);
    grid.Columns[0].CellTemplate = _ => Text("NEW TEMPLATE");
    host.UpdateLayout();
    var after = Snapshot(grid);
    grid.RefreshItems(); host.UpdateLayout();
    results.Add(new { Control = "DataGridColumn", Property = "CellTemplate (dynamic)", Changed = before != after, ChangedAfterRefresh = before != Snapshot(grid) });
}

var output = args.Length > 0 ? args[0] : "out/property-audit.json";
Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(output))!);
File.WriteAllText(output, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"Audited {types.Length} constructible element types; {results.Count} observations -> {System.IO.Path.GetFullPath(output)}");

static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..12];
static string? Detail(Element element, string property) => (element, property) switch
{
    (DataGrid grid, "RowHeight") => string.Join(", ", grid.RowsHost.Children.Select(c => c.FinalRect.Height)),
    (ToggleSwitch toggle, "GlyphSize") => toggle.Descendants().OfType<FluentToggleSwitchGlyph>().Single().DesiredSize.ToString(),
    (ComboBox or DatePicker, "Background") => string.Join(", ", new[] { element }.Concat(element.Descendants()).Select(e => $"{e.GetType().Name}: {e.Background}")),
    _ => null
};
static string Commands(DisplayList list) => string.Join("\n", list.Commands.Select(c =>
    c + "|" + string.Join("|", new[] { "Brush", "Path" }.Select(name =>
    {
        var value = c.GetType().GetProperty(name)?.GetValue(c);
        return value is null ? "" : JsonSerializer.Serialize(value, value.GetType());
    }))));
static string Snapshot(Element element)
{
    var text = new TextRecorder();
    var list = new ElementPainter(FluentTheme.Light, text).Build(element, new(300, 220));
    return Commands(list) + "\n" + string.Join("\n", text.Texts) + "\n" +
        string.Join("\n", new[] { element }.Concat(element.Descendants())
            .Select(e => $"{e.GetType().Name}|{e.DesiredSize}|{e.FinalRect}"));
}
static TextBlock Text(string value)
{
    var text = new TextBlock(); text.AddRun(value); return text;
}
static Element Create(Type type)
{
    var e = (Element)Activator.CreateInstance(type)!;
    switch (e)
    {
        case DataGrid grid:
            grid.Columns.Add(new DataGridColumn { Header = "Name", Binding = "Name" });
            grid.ItemsSource = new[] { new Row("Alpha"), new Row("Beta") }; break;
        case TreeView tree:
            tree.Children.Add(new TreeViewItem { Header = "Alpha" });
            tree.Children.Add(new TreeViewItem { Header = "Beta" }); break;
        case TreeViewItem item:
            item.Header = "Header"; item.IsExpanded = true;
            item.Children.Add(new TreeViewItem { Header = "Alpha" });
            item.Children.Add(new TreeViewItem { Header = "Beta" }); break;
        case TabControl tabs:
            tabs.Children.Add(new TabItem { Header = "Alpha", Content = Text("Content") });
            tabs.Children.Add(new TabItem { Header = "Beta", Content = Text("Content") }); break;
        case ComboBox combo: combo.Items.Add("Alpha"); combo.Items.Add("Beta"); combo.SelectedIndex = 0; break;
        case DatePicker picker: picker.SelectedDate = new DateTime(2026, 11, 15); break;
        case Calendar calendar: calendar.DisplayMonth = new DateTime(2026, 11, 1); break;
        case Button button: button.Label = "Label"; break;
        case CheckBox check: check.Label = "Label"; break;
        case TextBox box: box.Text = "Text"; break;
        case TextBlock block: block.AddRun("A long line of text to exercise wrapping and padding in the control."); break;
        case ContentPresenter presenter: presenter.Label = "Label"; break;
        case ItemsControl items: items.Items.Add("Alpha"); items.Items.Add("Beta"); break;
        case VirtualizingStackPanel virtualPanel:
            virtualPanel.ItemCount = 2; virtualPanel.ItemFactory = i => Text($"Item {i}"); break;
        case Grid grid:
            grid.ColumnDefinitions = "*,*";
            var first = new Border { Width = 50, Height = 20, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            var second = new Border { Width = 60, Height = 30, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            Grid.SetColumn(second, 1); grid.Children.Add(first); grid.Children.Add(second); break;
        case Popup popup: popup.Content = Text("Popup"); popup.IsOpen = true; break;
        case ContentControl content: content.Content = Text("Content"); break;
        case Panel panel:
            panel.Children.Add(new Border { Width = 50, Height = 20, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
            panel.Children.Add(new Border { Width = 60, Height = 30, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top }); break;
        case Image image: image.Source = ImageHandle.Solid(20, 20, Color.White); break;
        case BubuUI.Controls.Path path: path.Data = "M0 0 L20 0 L10 20 Z"; break;
        case RangeControl range: range.Value = 40; break;
    }
    return e;
}
sealed record Row(string Name);
sealed class TextRecorder : ITextPainter
{
    public List<string> Texts { get; } = [];
    public TextLineMetrics Measure(string text, double fontSize) => new(fontSize, fontSize * .4, text.Length * fontSize * .6);
    public void Paint(DisplayList list, string text, double fontSize, Point topLeft, Color color)
    {
        Texts.Add($"{text}|{fontSize}|{topLeft}|{color}");
        list.Add(new FillRect(new(topLeft, new Size(Math.Max(1, text.Length), 2)), color));
    }
}
