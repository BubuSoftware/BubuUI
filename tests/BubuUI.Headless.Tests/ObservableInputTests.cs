using System.Collections.ObjectModel;
using System.ComponentModel;
using BubuUI.Controls;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BubuUI.Headless.Tests;

public partial class ObservableInputTests
{
    public sealed class Model : INotifyPropertyChanged, IInjectGreeter
    {
        private PropertyChangedEventHandler? _changed;
        public int Subscribers { get; private set; }
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { Subscribers++; _changed += value; }
            remove { Subscribers--; _changed -= value; }
        }
        public string Name { get; set; } = "before";
        public void Notify(string? name = null) => _changed?.Invoke(this, new(name));
        public string Greet() => Name;
    }
    public partial class View : StackPanel
    {
        [UiProperty] public partial Model? Data { get; set; }
        [UiProperty] public partial ObservableCollection<int>? Items { get; set; }
        public int Updates;
        public string? Last;
        public int Count;
        protected override void Render() { Updates++; Last = Data?.Name; Count = Items?.Count ?? 0; }
    }
    private sealed class TestApp : Application { }

    [Fact]
    public void MembersUpdateWithoutReplacingPropertyOrWritingBindingBack()
    {
        var model = new Model();
        using var view = new View { Data = model };
        view.EnsureInitialized(); view.ProcessInvalidations();
        int changes = 0, back = 0;
        view.PropertyChanged += (_, _) => changes++;
        using var binding = UiBinding.TwoWay(view, View.DataProperty, () => view.Data,
            v => view.Data = v, () => model, _ => back++, () => { });
        var before = view.Updates;
        model.Name = "after"; model.Notify("Name"); model.Notify(""); model.Notify();
        Assert.Equal(before, view.Updates);
        view.ProcessInvalidations();
        Assert.Equal(before + 1, view.Updates);
        Assert.Equal("after", view.Last);
        Assert.Equal(0, changes); Assert.Equal(0, back); Assert.Equal(1, model.Subscribers);
    }

    [Fact]
    public void ReplacementNullAndDisposeReleaseSubscriptionsAndMaskedValuesAreIgnored()
    {
        var first = new Model(); var second = new Model();
        using var view = new View { Data = first };
        view.EnsureInitialized(); view.ProcessInvalidations();
        view.SetTemplateValue(View.DataProperty, second);
        Assert.Equal(0, second.Subscribers);
        view.ClearLocalValue(View.DataProperty);
        Assert.Equal(0, first.Subscribers); Assert.Equal(1, second.Subscribers);
        view.ProcessInvalidations(); first.Notify(); Assert.False(view.ProcessInvalidations());
        view.Data = null; Assert.Equal(0, second.Subscribers);
        view.Data = first; view.Dispose(); Assert.Equal(0, first.Subscribers);
    }

    [Fact]
    public async Task CollectionAndWorkerNotificationsOnlyEnqueueUpdates()
    {
        var model = new Model(); var items = new ObservableCollection<int>();
        using var view = new View { Data = model, Items = items };
        view.EnsureInitialized(); view.ProcessInvalidations();
        var before = view.Updates;
        items.Add(1); items.Add(2); items.Remove(1);
        await Task.Run(() => model.Notify("Name"));
        Assert.Equal(before, view.Updates);
        view.ProcessInvalidations();
        Assert.Equal(before + 1, view.Updates); Assert.Equal(1, view.Count);
    }

    [Fact]
    public void InjectedRuntimeInterfaceIsObservedAndReleased()
    {
        var previous = Application.Current;
        var model = new Model();
        var app = AppBuilder.Configure<TestApp>().ConfigureServices(s => s.AddSingleton<IInjectGreeter>(model)).Build();
        try
        {
            using var view = new InjectProbe();
            using var host = new HeadlessRoot(view);
            host.UpdateLayout();
            Assert.Equal(1, model.Subscribers);
            model.Name = "injected"; model.Notify("Name"); host.UpdateLayout();
            Assert.Equal("injected", view.Descendants().OfType<TextBlock>().Single().FullText());
            var replacement = new Model { Name = "replacement" };
            view.ReplaceGreeter(replacement); host.UpdateLayout();
            Assert.Equal(0, model.Subscribers); Assert.Equal(1, replacement.Subscribers);
            Assert.Equal("replacement", view.Descendants().OfType<TextBlock>().Single().FullText());
            view.Dispose(); Assert.Equal(0, replacement.Subscribers);
        }
        finally { Application.Current = previous; (app.Services as IDisposable)?.Dispose(); }
    }
}
