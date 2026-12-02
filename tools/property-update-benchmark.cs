using System.Diagnostics;
using System.Text.Json;
using BubuUI;
using BubuUI.Elements;

// Used by bench-properties.ps1 against the old and current runtime, with identical inputs.
Run("writes-10000", () => {
    using var owner = new Probe();
    using var host = new HeadlessRoot(owner);
    host.UpdateLayout();
    return Measure(() => { for (var i = 1; i <= 10000; i++) owner.Value = i; host.UpdateLayout(); });
});
Run("animation-60-frames", () => {
    using var owner = new Probe();
    using var host = new HeadlessRoot(owner);
    host.UpdateLayout();
    Transitions.Set(owner, Probe.ValueProperty, new TransitionSpec(TimeSpan.FromSeconds(1), Easings.Linear));
    owner.Value = 100;
    return Measure(() => { for (var i = 0; i < 60; i++) { host.AdvanceAnimations(TimeSpan.FromMilliseconds(1000d / 60)); host.UpdateLayout(); } });
});
Run("theme-1000-controls-10-switches", () => {
    using var root = new StackPanel();
    for (var i = 0; i < 1000; i++) root.Children.Add(new Probe());
    using var host = new HeadlessRoot(root);
    var first = new Theme(1); var second = new Theme(2);
    root.SetThemeDefaults(first); host.UpdateLayout();
    return Measure(() => { for (var i = 0; i < 10; i++) { root.SetThemeDefaults(i % 2 == 0 ? second : first); host.UpdateLayout(); } });
});

static Measurement Measure(Action action)
{
    Probe.Renders = Probe.Templates = 0;
    var bytes = GC.GetAllocatedBytesForCurrentThread();
    var started = Stopwatch.GetTimestamp();
    action();
    var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    return new(elapsed, GC.GetAllocatedBytesForCurrentThread() - bytes, Probe.Renders, Probe.Templates);
}
static void Run(string name, Func<Measurement> run)
{
    run(); // Warm up JIT and metadata caches before collecting three independent samples.
    var samples = Enumerable.Range(0, 3).Select(_ => run()).OrderBy(x => x.Milliseconds).ToArray();
    Console.WriteLine(JsonSerializer.Serialize(new { Name = name, Median = samples[1], Samples = samples }));
}
record Measurement(double Milliseconds, long Bytes, int Renders, int Templates);
sealed class Probe : Border
{
    public static int Renders, Templates;
    public static readonly UiProperty<double> ValueProperty = UiProperty<double>.Register<Probe>(nameof(Value), 0,
        new PropertyOptions { Invalidate = InvalidateKind.Render, Animatable = true });
    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Probe() => Template = new FuncControlTemplate<Probe>(_ => new(new Border(), () => Templates++));
    protected override void Render() { Renders++; _ = Value; }
}
sealed class Theme(double value) : IElementThemeDefaults
{
    public T GetDefault<T>(Element element, UiProperty<T> property) =>
        ReferenceEquals(property, Probe.ValueProperty) ? (T)(object)value : property.DefaultValue;
}
