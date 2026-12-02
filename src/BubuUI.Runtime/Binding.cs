using System;
using System.Collections.Generic;

namespace BubuUI;

/// <summary>
/// 控件双向绑定：构造时源 → 目标，目标变化时回写源并失效所属组件。
/// Refresh 幂等；Dispose 解除属性监听。
/// </summary>
public sealed class UiBinding : IDisposable
{
    private readonly Action _refresh;
    private Action? _dispose;

    private UiBinding(Action refresh, Action dispose)
    {
        _refresh = refresh;
        _dispose = dispose;
    }

    public void Refresh()
    {
        if (_dispose is not null)
            _refresh();
    }

    public void Dispose()
    {
        var dispose = _dispose;
        _dispose = null;
        dispose?.Invoke();
    }

    public static UiBinding TwoWay<T>(
        UiObject element,
        UiProperty<T> property,
        Func<T> readTarget,
        Action<T> writeTarget,
        Func<T> readSource,
        Action<T> writeSource,
        Action invalidate)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(readTarget);
        ArgumentNullException.ThrowIfNull(writeTarget);
        ArgumentNullException.ThrowIfNull(readSource);
        ArgumentNullException.ThrowIfNull(writeSource);
        ArgumentNullException.ThrowIfNull(invalidate);

        bool syncing = false;
        bool pushed = false;
        T lastSource = default!;

        void PushSourceToTarget()
        {
            syncing = true;
            try
            {
                var source = readSource();
                writeTarget(source);
                lastSource = source;
                pushed = true;
            }
            finally
            {
                syncing = false;
            }
        }

        void OnPropertyChanged(UiObject sender, UiProperty changed)
        {
            if (syncing || (element is Element visual && visual.IsAnimationNotification) || !ReferenceEquals(changed, property)) return;

            var value = (element is Element visualTarget ? visualTarget.ReadBindingTarget(property, readTarget) : readTarget());
            if (EqualityComparer<T>.Default.Equals(value, readSource())) return;

            pushed = false; // An independent target change may be normalized again by the source setter.
            writeSource(value);
            invalidate();
        }

        PushSourceToTarget();
        element.PropertyChanged += OnPropertyChanged;

        return new UiBinding(
            () =>
            {
                if (!pushed || !EqualityComparer<T>.Default.Equals(lastSource, readSource()))
                    PushSourceToTarget();
            },
            () => element.PropertyChanged -= OnPropertyChanged);
    }
}
