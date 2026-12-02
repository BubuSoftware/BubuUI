namespace BubuUI.Controls;

/// <summary>A property row backed by explicit accessors; no reflection or source mutation.</summary>
public sealed class PropertyGridEntry
{
    public required string Name { get; init; }
    public required Func<string> Read { get; init; }
    public Action<string>? Write { get; init; }
    public Action? Reset { get; init; }
    public IReadOnlyList<string>? Choices { get; init; }
}

/// <summary>Two-column property editor with choice editors and inline validation.</summary>
public class PropertyGrid : StackPanel
{
    public void SetEntries(IEnumerable<PropertyGridEntry> entries)
    {
        var snapshot = entries.ToArray();
        var old = Children.ToArray();
        Children.Clear();
        foreach (var child in old) child.Dispose();
        var header = new Row { Background = new(232, 236, 242) };
        header.Children.Add(Label("Property"));
        var valueHeader = Label("Value");
        Grid.SetColumn(valueHeader, 1);
        header.Children.Add(valueHeader);
        Children.Add(header);
        foreach (var entry in snapshot) AddEntry(entry);
    }

    private void AddEntry(PropertyGridEntry entry)
    {
        var group = new StackPanel();
        var row = new Row();
        var name = Label(entry.Name);
        row.Children.Add(name);
        var message = new TextRun("") { Foreground = new(190, 40, 40) };
        var error = new TextBlock { IsVisible = false, TextWrapping = TextWrapping.Wrap, Padding = 6 };
        error.AddRun(message);
        void Report(string? text) { message.Text = text ?? ""; error.IsVisible = text is not null; }
        bool Try(Action action)
        {
            try { action(); Report(null); return true; }
            catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException or InvalidOperationException)
            { Report(ex.Message); return false; }
        }

        Action reload;
        Element editor;
        if (entry.Write is null)
        {
            var text = Label(entry.Read());
            editor = text;
            reload = () => { };
        }
        else if (entry.Choices is { } choices)
        {
            var combo = new ComboBox { Height = 28, Part = entry.Name };
            foreach (var choice in choices) combo.Items.Add(choice);
            var syncing = false;
            reload = () => { syncing = true; try { combo.SelectedItem = entry.Read(); } finally { syncing = false; } };
            reload();
            combo.AddHandler(ComboBox.SelectionChangedEvent, e =>
            {
                if (syncing || combo.SelectedItem is not string value) return;
                if (!Try(() => entry.Write(value))) reload();
                e.Handled = true;
            });
            editor = combo;
        }
        else
        {
            var text = new TextBox { Text = entry.Read(), Height = 28, Part = entry.Name };
            var committed = text.Text;
            reload = () => { text.Text = entry.Read(); committed = text.Text; };
            void Commit()
            {
                if (text.Text == committed) return;
                if (Try(() => entry.Write(text.Text))) reload();
            }
            text.AddHandler(Element.KeyDownEvent, e =>
            {
                if (e is KeyEventArgs { Key: Key.Enter }) { Commit(); e.Handled = true; }
                else if (e is KeyEventArgs { Key: Key.Escape }) { reload(); Report(null); e.Handled = true; }
            });
            text.AddHandler(Element.LostFocusEvent, _ => Commit());
            editor = text;
        }
        editor.Margin = 3;
        Grid.SetColumn(editor, 1);
        row.Children.Add(editor);
        if (entry.Reset is { } reset)
        {
            var button = new Button { Label = "Reset", Height = 26, Margin = 3, Padding = 2, HorizontalPadding = 0, VerticalPadding = 0, Part = entry.Name + ".Reset" };
            button.SetValue(TextBlock.FontSizeProperty, 11);
            button.AddHandler(Button.ClickEvent, e => { if (Try(reset)) reload(); e.Handled = true; });
            Grid.SetColumn(button, 2);
            row.Children.Add(button);
        }
        group.Children.Add(row);
        group.Children.Add(error);
        Children.Add(group);
    }

    private static TextBlock Label(string text)
    {
        var label = new TextBlock { FontSize = 12, Padding = 7, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        label.AddRun(new TextRun(text));
        return label;
    }
    private sealed class Row : Grid
    {
        public Row() { ColumnDefinitions = "176,*,58"; RowDefinitions = "Auto"; MinHeight = 34; }
        public override void Render(IElementDrawingContext context)
        {
            base.Render(context);
            var line = new UiColor(218, 223, 230);
            context.Line(new(0, FinalRect.Height - 0.5), new(FinalRect.Width, FinalRect.Height - 0.5), line);
            context.Line(new(176, 0), new(176, FinalRect.Height), line);
        }
    }
}
