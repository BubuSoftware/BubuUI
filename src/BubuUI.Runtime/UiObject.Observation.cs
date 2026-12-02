using System.Collections.Specialized;
using System.ComponentModel;

namespace BubuUI;

public abstract partial class UiObject
{
    private Dictionary<object, ObservedInput>? _observedInputs;

    // Only the effective base value is observed. Hidden values must not keep invalidating us.
    protected T ObservePropertyValue<T>(UiProperty<T> property, T value)
    {
        if (!typeof(T).IsValueType) ObserveInput(property, value);
        return value;
    }

    /// <summary>Observe an input's own notifications, replacing the subscription for this slot.
    /// Notifications enqueue an update; they do not replace the input or write bindings back.</summary>
    protected void ObserveInput(object slot, object? value)
    {
        if (IsDisposed) return;
        if (_observedInputs?.TryGetValue(slot, out var existing) == true)
        {
            if (ReferenceEquals(existing.Source, value)) return;
            _observedInputs.Remove(slot);
            existing.Dispose();
        }
        if (value is not INotifyPropertyChanged && value is not INotifyCollectionChanged) return;
        (_observedInputs ??= new())[slot] = new ObservedInput(this, value);
    }

    protected void SetInjectedInput<T>(ref T field, T value, string slot)
    {
        UiThreadGuard.AssertUiThread(this, nameof(SetInjectedInput));
        var changed = !ReferenceEquals(field, value);
        field = value;
        ObserveInput(slot, value);
        if (changed) RequestPropertyUpdate();
    }

    private void ClearInjectedObservations()
    {
        if (_observedInputs is null) return;
        foreach (var slot in _observedInputs.Keys.OfType<string>().Where(s => s.StartsWith("@inject:", StringComparison.Ordinal)).ToArray())
        {
            _observedInputs[slot].Dispose();
            _observedInputs.Remove(slot);
        }
    }

    private void ClearObservedInputs()
    {
        if (_observedInputs is null) return;
        foreach (var observed in _observedInputs.Values) observed.Dispose();
        _observedInputs.Clear();
    }

    private sealed class ObservedInput : IDisposable
    {
        private readonly WeakReference<UiObject> _owner;
        private int _disposed;
        internal object Source { get; }
        internal ObservedInput(UiObject owner, object source)
        {
            _owner = new(owner);
            Source = source;
            if (source is INotifyPropertyChanged properties) properties.PropertyChanged += PropertyChanged;
            if (source is INotifyCollectionChanged collection) collection.CollectionChanged += CollectionChanged;
        }
        private void PropertyChanged(object? sender, PropertyChangedEventArgs args) => Changed();
        private void CollectionChanged(object? sender, NotifyCollectionChangedEventArgs args) => Changed();
        private void Changed()
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            if (_owner.TryGetTarget(out var owner) && !owner.IsDisposed) owner.RequestPropertyUpdate();
            else Dispose();
        }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            if (Source is INotifyPropertyChanged properties) properties.PropertyChanged -= PropertyChanged;
            if (Source is INotifyCollectionChanged collection) collection.CollectionChanged -= CollectionChanged;
        }
    }
}
