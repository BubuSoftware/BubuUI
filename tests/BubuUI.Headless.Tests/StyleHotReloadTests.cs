using BubuUI.Elements;
using BubuUI.Rendering;
using Xunit;

namespace BubuUI.Headless.Tests;

public sealed class StyleHotReloadTests : IDisposable
{
    [StyleModule] private static class Module { }
    [StyleModule] private static class OtherModule { }
    private readonly IStyleProvider? _previous = Styling.Provider;
    private readonly StyleRegistry _registry = new();
    public StyleHotReloadTests() => Styling.Provider = _registry;
    public void Dispose() => Styling.Provider = _previous;
    private static void Changed() => HotReload.UpdateApplication([typeof(Module)]);

    [Fact]
    public void WorkerUpdateRefreshesExistingElementsAndRemovesLastRule()
    {
        var width = 80d; var enabled = true; var builds = 0; var thread = 0;
        _registry.RegisterModule(typeof(Module), null, 0, (r, scope, order) =>
        {
            builds++; thread = Environment.CurrentManagedThreadId;
            if (enabled) r.ModuleRules(scope, order).AddRule(e => e is Border, null, 0, ThemeSetter.Value(Element.WidthProperty, width));
        });
        using var element = new Border();
        using var host = new HeadlessRoot(element);
        host.UpdateLayout(); Assert.Equal(80, element.Width);
        width = 120;
        var worker = new Thread(() => { Changed(); Changed(); });
        worker.Start(); Assert.True(worker.Join(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, builds); Assert.Equal(80, element.Width);
        host.UpdateLayout();
        Assert.Equal(120, element.Width); Assert.Equal(2, builds);
        Assert.Equal(Environment.CurrentManagedThreadId, thread);
        enabled = false; Changed(); host.UpdateLayout();
        Assert.True(double.IsNaN(element.Width));
        Assert.False(element.IsDisposed);
    }

    [Fact]
    public void RemovingAnimatedRuleClearsItsTransitionAndDisplayedValue()
    {
        var enabled = true; var radius = 20d;
        _registry.RegisterModule(typeof(Module), null, 0, (r, _, _) =>
        {
            if (enabled) r.AddRule(_ => true, null, 0,
                ThemeSetter.Value(Element.CornerRadiusProperty, radius),
                ThemeSetter.Transition(Element.CornerRadiusProperty, new TransitionSpec(TimeSpan.FromMilliseconds(100))));
        });
        using var element = new Border(); using var host = new HeadlessRoot(element);
        host.UpdateLayout(); host.AdvanceAnimations(TimeSpan.FromMilliseconds(100));
        Assert.Equal(20, element.CornerRadius);
        radius = 40; Changed(); host.UpdateLayout(); host.AdvanceAnimations(TimeSpan.FromMilliseconds(50));
        Assert.InRange(element.CornerRadius, 20.1, 39.9);
        enabled = false; Changed(); host.UpdateLayout();
        Assert.Equal(0, element.CornerRadius);
        host.AdvanceAnimations(TimeSpan.FromMilliseconds(100)); Assert.Equal(0, element.CornerRadius);
    }

    [Fact]
    public void RemovingImportClearsItsScopedRulesButKeepsGlobalInstallation()
    {
        var imported = true;
        void Build(StyleRegistry r, Type? scope, int order) => r.ModuleRules(scope, order)
            .AddRule(_ => true, null, 0, ThemeSetter.Value(Element.WidthProperty, scope is null ? 30d : 90d));
        _registry.RegisterModule(typeof(Module), null, 0, Build);
        _registry.RegisterComponent(typeof(StyleHotReloadTests), provider =>
        {
            if (imported) ((StyleRegistry)provider).RegisterModule(typeof(Module), typeof(StyleHotReloadTests), 0, Build);
        });
        using var element = new Border(); element.AddStyleScope(typeof(StyleHotReloadTests), this);
        _registry.ApplyRules(element); Assert.Equal(90, element.Width);
        imported = false; Changed(); _registry.ApplyRules(element); Assert.Equal(30, element.Width);
        imported = true; Changed(); _registry.ApplyRules(element); Assert.Equal(90, element.Width);
    }

    [Fact]
    public void RepeatedUpdatesPreserveExplicitOrderingAndLocalPriority()
    {
        var width = 10d; var local = true;
        _registry.RegisterModule(typeof(Module), null, 0, (r, _, _) => r.AddRule(_ => true, null, 0, ThemeSetter.Value(Element.WidthProperty, width)));
        _registry.AddRule(_ => true, null, 0, ThemeSetter.Value(Element.WidthProperty, 20d));
        _registry.RegisterComponent(typeof(StyleHotReloadTests), provider =>
        {
            if (local) ((StyleRegistry)provider).AddScopedRule(typeof(StyleHotReloadTests), _ => true, null, 0, ThemeSetter.Value(Element.WidthProperty, 50d));
        });
        using var element = new Border(); element.AddStyleScope(typeof(StyleHotReloadTests), this);
        for (var i = 0; i < 3; i++) { width++; Changed(); _registry.ApplyRules(element); Assert.Equal(50, element.Width); }
        local = false; Changed(); _registry.ApplyRules(element); Assert.Equal(20, element.Width);
    }

    [Fact]
    public void FailedRuleUpdateKeepsLastSnapshotAndCanRecover()
    {
        var width = 10d; var fail = false;
        _registry.RegisterModule(typeof(Module), null, 0, (r, _, _) =>
        {
            r.AddRule(_ => true, null, 0, ThemeSetter.Value(Element.WidthProperty, width));
            if (fail) throw new InvalidOperationException("broken definition");
        });
        using var element = new Border(); _registry.ApplyRules(element); Assert.Equal(10, element.Width);
        fail = true; width = 20; Changed(); _registry.ApplyRules(element); Assert.Equal(10, element.Width);
        fail = false; Changed(); _registry.ApplyRules(element); Assert.Equal(20, element.Width);
    }

    [Fact]
    public void InitialRegistrationFailureRollsBackNestedModules()
    {
        void Child(StyleRegistry r, Type? scope, int order) => r.ModuleRules(scope, order).AddRule(_ => true, null, 0, ThemeSetter.Value(Element.WidthProperty, 42d));
        Assert.Throws<InvalidOperationException>(() => _registry.RegisterModule(typeof(Module), null, 0, (r, _, _) =>
        {
            r.RegisterModule(typeof(OtherModule), null, 0, Child);
            throw new InvalidOperationException();
        }));
        _registry.RegisterModule(typeof(OtherModule), null, 0, Child);
        using var element = new Border(); _registry.ApplyRules(element); Assert.Equal(42, element.Width);
    }

    [Fact]
    public void ThemeRefreshKeepsIdentityClearsRemovedValuesAndRebuildsTemplate()
    {
        var radius = 5d; var include = true;
        var theme = ControlTheme.CreateReloadable(() => new(typeof(Button),
            new FuncControlTemplate<Button>(_ => new(new Border())),
            new ThemeRule(PseudoStates.None, null, include ? [ThemeSetter.Value(Element.CornerRadiusProperty, radius)] : [])));
        using var button = new Button { Theme = theme };
        using var host = new HeadlessRoot(button);
        host.UpdateLayout(); var old = button.TemplateRoot;
        Assert.Equal(5, button.CornerRadius);
        radius = 12; Changed(); host.UpdateLayout();
        Assert.Same(theme, button.Theme); Assert.Equal(12, button.CornerRadius);
        Assert.NotSame(old, button.TemplateRoot); Assert.True(old!.IsDisposed);
        include = false; Changed(); host.UpdateLayout(); Assert.Equal(0, button.CornerRadius);
    }

    [Fact]
    public void FailedThemeUpdateRetainsSnapshotAndRetriesNextNotification()
    {
        var fail = false; var builds = 0;
        var theme = ControlTheme.CreateReloadable(() =>
        {
            builds++;
            if (fail) throw new InvalidOperationException();
            return new(typeof(Button), new FuncControlTemplate<Button>(_ => new(new Border())));
        });
        var template = theme.Template; fail = true; Changed();
        Assert.Same(template, theme.Template); Assert.Same(template, theme.Template); Assert.Equal(2, builds);
        fail = false; Changed(); Assert.NotSame(template, theme.Template); Assert.Equal(3, builds);
    }
}
