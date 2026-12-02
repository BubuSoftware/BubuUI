using BubuUI.Controls;
using Xunit;

namespace BubuUI.Headless.Tests;

public partial class UnifiedPropertyRuntimeTests
{
    public partial class Counter : StackPanel
    {
        [UiProperty(DefaultValue = 1, Coerce = nameof(Clamp), Validate = nameof(Valid))]
        public partial int Value { get; set; }
        [UiProperty(Styleable = true, Effects = PropertyEffects.Paint)]
        public partial double Highlight { get; set; }
        private static int Clamp(int value) => Math.Max(0, value);
        private static bool Valid(int value) => value < 100;
        public int Updates;
        public int Last;
        protected override void Render() { Updates++; Last = Value; }
    }
    public partial class NonVisual : UiObject
    {
        [UiProperty(DefaultValue = "default")]
        public partial string Input { get; set; }
        public string Last = "";
        protected override void Render() => Last = Input;
    }

    public partial class Inherited : StackPanel
    {
        [UiProperty(Inherits = true, Effects = PropertyEffects.Arrange)]
        public partial int Value { get; set; }
        public int Updates;
        protected override void Render() => Updates++;
    }
    public sealed class Suppressed : Counter
    {
        protected override bool ShouldRender() => false;
    }

    public partial class Oscillating : UiObject
    {
        [UiProperty] public partial bool Value { get; set; }
        protected override void Render() => Value = !Value;
    }

    private sealed class OwnerSensitive : Border
    {
        [UiPropertyMetadata(Styleable = true)]
        public static readonly UiProperty<double> SpecialProperty = UiProperty<double>.Register<OwnerSensitive>("Special", 0,
            new UiPropertyOptions<double> { Styleable = true, Coerce = static (owner, value) => ((OwnerSensitive)owner).Offset + value });
        public double Offset = 1;
    }

    private sealed class Defaults : IElementThemeDefaults
    {
        public T GetDefault<T>(Element element, UiProperty<T> property) => property.DefaultValue;
    }

    [Fact]
    public void ThemeChangesDoNotEvaluateUnrelatedOwnersPropertyCallbacks()
    {
        _ = OwnerSensitive.SpecialProperty;
        using var root = new Border();
        root.SetThemeDefaults(new Defaults());
        root.ProcessInvalidations();
        root.SetThemeDefaults(new Defaults());
        root.ProcessInvalidations();
    }

    [Fact]
    public void UpdateLoopDiagnosticIdentifiesPropertyAndOrigin()
    {
        using var control = new Oscillating();
        control.EnsureInitialized();
        control.Invalidate();
        var error = Assert.Throws<InvalidOperationException>(() => control.ProcessInvalidations());
        Assert.Contains("Oscillating.Value", error.Message);
        Assert.Contains("Local", error.Message);
    }

    [Fact]
    public void BindingRefreshAcceptsNormalizationByTheSourceSetter()
    {
        using var control = new Counter();
        var source = 1;
        using var binding = UiBinding.TwoWay(control, Counter.ValueProperty, () => control.Value,
            value => control.Value = value, () => source, value => source = Math.Min(5, value), () => { });
        control.Value = 9;
        Assert.Equal(5, source);
        binding.Refresh();
        Assert.Equal(5, control.Value);
    }

    [Fact]
    public void TemplatesUpdateEvenWhenComponentRenderIsSuppressed()
    {
        int updates = 0, seen = 0;
        using var owner = new Suppressed();
        owner.Template = new FuncControlTemplate<Suppressed>(o => new(new Border(), () => { updates++; seen = o.Value; }));
        using var host = new HeadlessRoot(owner); host.UpdateLayout();
        var before = updates;
        owner.Value = 9;
        Assert.Equal(before, updates);
        host.UpdateLayout();
        Assert.True(updates > before); Assert.Equal(9, seen); Assert.Equal(0, owner.Updates);
    }

    [Fact]
    public void InheritanceHonorsMasksReparentingAndThrowingCallbacks()
    {
        using var first = new Inherited { Value = 1 };
        using var second = new Inherited { Value = 2 };
        var child = new Inherited(); var masked = new Inherited { Value = 5 };
        first.Children.Add(child); first.Children.Add(masked);
        first.ProcessInvalidations();
        var notices = new List<UiPropertyChange>(); child.PropertyValueChanged += notices.Add;
        first.PropertyChanged += (_, property) => { if (property == Inherited.ValueProperty) throw new InvalidOperationException("callback"); };
        Assert.Throws<InvalidOperationException>(() => first.Value = 3);
        Assert.Equal(3, child.Value); Assert.Equal(5, masked.Value);
        Assert.Equal(PropertyChangeOrigin.Inheritance, notices.Single().Origin);
        Assert.True(first.ProcessInvalidations());
        first.Children.Remove(child); second.Children.Add(child);
        Assert.Equal(2, child.Value);
    }

    [Fact]
    public void ThrowingInheritedSubscriberDoesNotLeaveSiblingsStale()
    {
        using var parent = new Inherited();
        var first = new Inherited();
        var second = new Inherited();
        parent.Children.Add(first);
        parent.Children.Add(second);
        parent.ProcessInvalidations();
        var notices = new List<UiPropertyChange>();
        first.PropertyChanged += (_, _) => throw new InvalidOperationException("subscriber");
        second.PropertyValueChanged += notices.Add;
        Assert.Throws<InvalidOperationException>(() => parent.Value = 3);
        Assert.Equal(3, second.Value);
        Assert.Equal(PropertyChangeOrigin.Inheritance, Assert.Single(notices).Origin);
        Assert.True(parent.ProcessInvalidations());
    }

    [Fact]
    public void BuiltInCoercionAlsoAppliesToStylesAndRawPropertyWrites()
    {
        using var border = new Border();
        border.SetRuleValue(Border.CornerRadiusProperty, -3d);
        Assert.Equal(0, border.CornerRadius);
        border.SetValue(Border.CornerRadiusProperty, -2d);
        Assert.Equal(0, border.CornerRadius);
        Assert.Throws<ArgumentException>(() => UiProperty<int>.Register<Counter>("WrongOptions", 0, new UiPropertyOptions<string>()));
        Assert.Equal(InvalidateKind.None, Counter.ValueProperty.Invalidate);
        Assert.Equal(InvalidateKind.Render, Counter.HighlightProperty.Invalidate);
        Assert.Equal(InvalidateKind.Arrange, Inherited.ValueProperty.Invalidate);
    }

    [Fact]
    public void DirectAssignmentUpdatesOwnExpressionsAndCoalescesWrites()
    {
        using var control = new Counter();
        control.EnsureInitialized();
        control.ProcessInvalidations();
        var count = control.Updates;
        control.Value = 3;
        control.Value = 4;
        Assert.Equal(count, control.Updates);
        control.ProcessInvalidations();
        Assert.Equal(count + 1, control.Updates);
        Assert.Equal(4, control.Last);
        control.Value = 4;
        Assert.False(control.ProcessInvalidations());
    }

    [Fact]
    public void NonVisualObjectsSharePropertyAndTemplateValues()
    {
        using var model = new NonVisual();
        model.EnsureInitialized();
        using (model.BeginTemplateValues()) model.Input = "template";
        model.ProcessInvalidations();
        Assert.Equal("template", model.Last);
        model.Input = "local";
        using (model.BeginTemplateValues()) model.Input = "hidden";
        model.ProcessInvalidations();
        Assert.Equal("local", model.Last);
        model.ClearLocalValue(NonVisual.InputProperty);
        model.ProcessInvalidations();
        Assert.Equal("hidden", model.Last);
    }

    [Fact]
    public void ValidationAndCoercionApplyToAllWritesAndFailedWritesAreAtomic()
    {
        using var control = new Counter();
        control.Value = -10;
        Assert.Equal(0, control.Value);
        Assert.Throws<ArgumentException>(() => control.Value = 100);
        Assert.Equal(0, control.Value);
        Assert.Throws<ArgumentException>(() => ThemeSetter.Value(Counter.ValueProperty, 4));
        Assert.Throws<ArgumentException>(() => control.SetRuleValue(Counter.ValueProperty, 4));
        ThemeSetter.Value(Counter.HighlightProperty, 3d).ApplyStyle(control);
        Assert.Equal(3, control.Highlight);
    }

    [Fact]
    public void EqualLocalValueStillMasksTemplateAndHiddenWritesDoNotNotify()
    {
        using var control = new Counter();
        int events = 0;
        control.PropertyChanged += (_, p) => { if (p == Counter.ValueProperty) events++; };
        control.Value = 1;
        control.SetTemplateValue(Counter.ValueProperty, 5);
        Assert.Equal(0, events);
        control.ClearLocalValue(Counter.ValueProperty);
        Assert.Equal(5, control.Value);
        Assert.Equal(1, events);
    }

    [Fact]
    public void CoercedBindingDoesNotResubmitUnchangedSourceOrWriteBackDuringPush()
    {
        using var control = new Counter();
        int source = -5, writes = 0, back = 0;
        using var binding = UiBinding.TwoWay(control, Counter.ValueProperty, () => control.Value,
            value => { writes++; control.Value = value; }, () => source, value => { source = value; back++; }, () => { });
        binding.Refresh(); binding.Refresh();
        Assert.Equal(1, writes);
        Assert.Equal(0, back);
        control.Value = 3;
        Assert.Equal(3, source);
        Assert.Equal(1, back);
    }
}
