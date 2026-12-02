namespace BubuUI;

public abstract partial class UiObject
{
    private protected Dictionary<UiProperty, IValueBox>? _localValues;
    private protected Dictionary<UiProperty, IValueBox>? _templateValues;
    protected int _templateValueDepth;
    private bool _propertiesChangedDuringInitialization;
    private UiProperty? _lastChangedProperty;
    private PropertyChangeOrigin _lastPropertyOrigin;
    public event Action<UiObject, UiProperty>? PropertyChanged;
    public event Action<UiPropertyChange>? PropertyValueChanged;

    public virtual T GetValue<T>(UiProperty<T> property) => GetBaseValue(property);
    public virtual T GetBaseValue<T>(UiProperty<T> property)
    {
        if (_localValues?.TryGetValue(property, out var local) == true && local is ValueBox<T> value) return ObservePropertyValue(property, value.Resolve(this));
        if (_templateValues?.TryGetValue(property, out var template) == true && template is ValueBox<T> fallback) return ObservePropertyValue(property, fallback.Resolve(this));
        return ObservePropertyValue(property, property.Normalize(this, property.GetDefaultValue(this)));
    }
    public virtual void SetValue<T>(UiProperty<T> property, T value)
    {
        if (_templateValueDepth > 0) { SetTemplateValue(property, value); return; }
        WriteProperty(property, value, false);
    }
    public virtual void SetTemplateValue<T>(UiProperty<T> property, T value) => WriteProperty(property, value, true);
    private void WriteProperty<T>(UiProperty<T> property, T value, bool template)
    {
        UiThreadGuard.AssertUiThread(this, nameof(SetValue));
        value = property.Normalize(this, value);
        var old = GetBaseValue(property);
        var values = template ? _templateValues ??= new() : _localValues ??= new();
        if (values.TryGetValue(property, out var box) && box is ValueBox<T> existing) existing.Value = value;
        else values[property] = new ValueBox<T>(value);
        var current = GetBaseValue(property);
        if (!EqualityComparer<T>.Default.Equals(old, current)) PublishPropertyChange(property, old, current, template ? PropertyChangeOrigin.Template : PropertyChangeOrigin.Local);
    }
    public virtual void ClearLocalValue<T>(UiProperty<T> property)
    {
        UiThreadGuard.AssertUiThread(this, nameof(ClearLocalValue));
        var old = GetBaseValue(property);
        if (_localValues?.Remove(property) == true)
        {
            var value = GetBaseValue(property);
            if (!EqualityComparer<T>.Default.Equals(old, value)) PublishPropertyChange(property, old, value, PropertyChangeOrigin.Local);
        }
    }
    public IDisposable BeginTemplateValues()
    {
        UiThreadGuard.AssertUiThread(this, nameof(BeginTemplateValues));
        _templateValueDepth++;
        return new PropertyScope(this);
    }
    private sealed class PropertyScope(UiObject owner) : IDisposable
    {
        private UiObject? _owner = owner;
        public void Dispose() { if (_owner is { } o) { _owner = null; o._templateValueDepth--; } }
    }
    protected bool SetField<T>(ref T field, T value)
    {
        UiThreadGuard.AssertUiThread(this, nameof(SetField));
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        RequestPropertyUpdate();
        return true;
    }
    protected void RequestPropertyUpdate()
    {
        if (_initializing) _propertiesChangedDuringInitialization = true;
        Invalidate();
    }
    protected void PublishPropertyChange<T>(UiProperty<T> property, T oldValue, T newValue, PropertyChangeOrigin origin)
    {
        if (IsDisposed) return;
        _lastChangedProperty = property;
        _lastPropertyOrigin = origin;
        RequestPropertyUpdate();
        PropertyValueChanged?.Invoke(new(this, property, oldValue, newValue, origin));
        PropertyChanged?.Invoke(this, property);
    }
    private protected void PublishPropertyChange(UiProperty property, IPropertySnapshot snapshot, PropertyChangeOrigin origin)
    {
        if (IsDisposed) return;
        _lastChangedProperty = property;
        _lastPropertyOrigin = origin;
        RequestPropertyUpdate();
        // Copy the event payload before callbacks can reenter and reuse the snapshot.
        var detail = PropertyValueChanged;
        if (detail is not null) detail(new(this, property, snapshot.OldValue, snapshot.NewValue, origin));
        PropertyChanged?.Invoke(this, property);
    }
    private void ClearPropertySubscriptions() { ClearObservedInputs(); PropertyChanged = null; PropertyValueChanged = null; }
}
