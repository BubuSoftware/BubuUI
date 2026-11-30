using BubuUI.Elements;
using Xunit;

namespace BubuUI.Headless.Tests;

public class InspectorControlsTests
{
    [Fact]
    public void BoxModelSeparatesLayoutBorderPaddingAndMargin()
    {
        using var border = new Border { Width = 200, Height = 100, Margin = 10, Padding = 8, BorderThickness = 2 };
        border.Measure(new Size(300, 200));
        border.Arrange(new Rect(0, 0, 220, 120));
        using var diagram = new BoxModelView { Target = border };
        var metrics = diagram.Metrics!.Value;
        Assert.Equal(10, metrics.Margin);
        Assert.Equal(2, metrics.Border);
        Assert.Equal(180, metrics.ContentWidth);
        Assert.Equal(80, metrics.ContentHeight);
        border.Padding = 12;
        Assert.Equal(172, diagram.Metrics!.Value.ContentWidth);
        border.Dispose();
        Assert.Null(diagram.Metrics);
    }

    [Fact]
    public void BoxModelUsesAxisPaddingWithoutTreatingDecorativeStrokesAsBorders()
    {
        using var button = new Button { Width = 100, Height = 40, Padding = 2, HorizontalPadding = 6, VerticalPadding = 3 };
        button.Measure(new Size(100, 40));
        button.Arrange(new Rect(0, 0, 100, 40));
        var metrics = BoxModelMetrics.From(button);
        Assert.Equal(0, metrics.Border);
        Assert.Equal(84, metrics.ContentWidth);
        Assert.Equal(30, metrics.ContentHeight);
    }
    [Fact]
    public void ElementTreeLoadsBranchesLazilyAndRevealsPickedDescendant()
    {
        var root = new StackPanel();
        var branch = new StackPanel();
        var leaf = new Button { Label = "Leaf" };
        branch.Children.Add(leaf);
        root.Children.Add(branch);
        using var tree = new ElementTreeView { RootElement = root };
        Assert.Equal(2, tree.Descendants().OfType<TreeViewItem>().Count());
        Assert.True(tree.Reveal(leaf));
        Assert.Same(leaf, tree.SelectedElement);
        Assert.Equal(3, tree.Descendants().OfType<TreeViewItem>().Count());
        tree.Refresh();
        Assert.Same(leaf, tree.SelectedElement);
        Assert.True(tree.Descendants().OfType<TreeViewItem>().Single(n => ReferenceEquals(n.Item, branch)).IsExpanded);
        Assert.Same(root, branch.Parent);
        Assert.Same(branch, leaf.Parent);
        tree.Dispose();
        Assert.False(root.IsDisposed);
        root.Dispose();
    }

    [Fact]
    public void RemovedSelectedNodeIsNotRetainedAndCollapsedBranchStaysCollapsed()
    {
        using var root = new StackPanel();
        var branch = new StackPanel();
        var leaf = new Button();
        branch.Children.Add(leaf);
        root.Children.Add(branch);
        using var tree = new ElementTreeView { RootElement = root };
        tree.Reveal(leaf);
        tree.Descendants().OfType<TreeViewItem>().Single(n => ReferenceEquals(n.Item, branch)).IsExpanded = false;
        tree.Select(null);
        tree.Refresh();
        Assert.False(tree.Descendants().OfType<TreeViewItem>().Single(n => ReferenceEquals(n.Item, branch)).IsExpanded);
        tree.Reveal(leaf);
        branch.Children.Remove(leaf);
        leaf.Dispose();
        tree.Refresh();
        Assert.Null(tree.SelectedElement);
        Assert.False(tree.Reveal(leaf));
    }

    [Fact]
    public void LazyTreeSupportsKeyboardExpansionWithoutLoadingTwice()
    {
        var loads = 0;
        using var tree = new TreeView();
        var node = new TreeViewItem { Header = "Root", ChildrenFactory = () => { loads++; return [new TreeViewItem { Header = "Child" }]; } };
        tree.Children.Add(node);
        Assert.True(node.HasChildren);
        node.RaiseEvent(new KeyEventArgs(Element.KeyDownEvent, Key.Right));
        Assert.Single(node.Children);
        node.IsExpanded = false;
        node.IsExpanded = true;
        Assert.Equal(1, loads);
    }

    [Fact]
    public void PropertyGridValidatesTextCommitsOnBlurAndResetsChoiceWithoutWritingAgain()
    {
        var number = 12;
        var choice = "Left";
        var writes = 0;
        using var grid = new PropertyGrid();
        grid.SetEntries([
            new() { Name = "Number", Read = () => number.ToString(), Write = text => number = int.Parse(text), Reset = () => number = 12 },
            new() { Name = "Choice", Read = () => choice, Write = text => { choice = text; writes++; }, Reset = () => choice = "Left", Choices = ["Left", "Right"] },
        ]);
        var input = grid.Descendants().OfType<TextBox>().Single();
        input.Text = "wrong";
        input.RaiseEvent(new KeyEventArgs(Element.KeyDownEvent, Key.Enter));
        Assert.Equal(12, number);
        Assert.Contains(grid.Descendants().OfType<TextBlock>(), t => t.IsVisible && t.Runs.Any(r => r.Text.Contains("correct format")));
        input.Text = "35";
        input.RaiseEvent(new RoutedEventArgs(Element.LostFocusEvent));
        Assert.Equal(35, number);
        var combo = grid.Descendants().OfType<ComboBox>().Single();
        Assert.Equal(0, writes);
        combo.SelectedItem = "Right";
        Assert.Equal("Right", choice);
        Assert.Equal(1, writes);
        grid.Descendants().OfType<Button>().Single(b => b.Part == "Choice.Reset").Click();
        Assert.Equal("Left", combo.SelectedItem);
        Assert.Equal(1, writes);
    }
}
