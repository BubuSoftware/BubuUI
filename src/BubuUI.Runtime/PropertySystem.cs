using System;
using System.Collections.Generic;

namespace BubuUI;

/// <summary>属性失效分级：变更后需要重做的最小工作。</summary>
public enum InvalidateKind
{
    None,
    Measure,
    Arrange,
    Render,
}

public class PropertyOptions
{
    public bool Styleable { get; init; } = true;
    public bool Inherits { get; init; }
    public InvalidateKind Invalidate { get; init; } = InvalidateKind.Render;
    public bool Animatable { get; init; }
}

[Flags]
public enum PropertyEffects { None = 0, Paint = 1, Arrange = 3, Measure = 7 }

public sealed class UiPropertyOptions<T> : PropertyOptions
{
    public UiPropertyOptions() { Styleable = false; }
    public PropertyEffects Effects { get; init; }
    public Func<UiObject, T, T>? Coerce { get; init; }
    public Func<UiObject, T, bool>? Validate { get; init; }
    /// <summary>Reads an owner's stable instance default. Called on fallback reads; must not allocate a new value per read.</summary>
    public Func<UiObject, T>? DefaultValueProvider { get; init; }
}

[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class UiPropertyAttribute : Attribute
{
    public object? DefaultValue { get; set; }
    public bool Styleable { get; set; }
    public PropertyEffects Effects { get; set; }
    public bool Inherits { get; set; }
    public bool Animatable { get; set; }
    public string? Coerce { get; set; }
    public string? Validate { get; set; }
}

/// <summary>Exported style capability for compiled, manually registered properties.</summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class UiPropertyMetadataAttribute : Attribute
{
    public bool Styleable { get; set; }
}

public enum PropertyChangeOrigin { Local, Template, Style, Theme, Inheritance, Resource }
public sealed record UiPropertyChange(UiObject Owner, UiProperty Property, object? OldValue, object? NewValue, PropertyChangeOrigin Origin);

[AttributeUsage(AttributeTargets.Field)]
public sealed class UiAnimatableAttribute : Attribute { }

public abstract class UiProperty
{
    protected UiProperty(string name, Type ownerType, Type valueType, PropertyOptions options)
    {
        Name = name;
        OwnerType = ownerType;
        ValueType = valueType;
        Options = options;
    }

    public string Name { get; }
    public Type OwnerType { get; }
    public Type ValueType { get; }
    internal PropertyOptions Options { get; }
    public bool Inherits => Options.Inherits;
    public InvalidateKind Invalidate => Effects switch
    {
        PropertyEffects.Measure => InvalidateKind.Measure,
        PropertyEffects.Arrange => InvalidateKind.Arrange,
        PropertyEffects.Paint => InvalidateKind.Render,
        _ => InvalidateKind.None
    };
    public bool Animatable => Options.Animatable;
    public bool Styleable => Options.Styleable;
    public virtual PropertyEffects Effects => Options.Invalidate switch
    {
        InvalidateKind.Measure => PropertyEffects.Measure,
        InvalidateKind.Arrange => PropertyEffects.Arrange,
        InvalidateKind.Render => PropertyEffects.Paint,
        _ => PropertyEffects.None
    };
    internal abstract object? ReadBase(UiObject owner);
    internal abstract bool ValuesEqual(object? left, object? right);
    internal abstract IPropertySnapshot CreateSnapshot(UiObject owner);

    internal abstract ITransitionState CreateTransitionState();

    public override string ToString() => $"{OwnerType.Name}.{Name}";
}

public sealed class UiProperty<T> : UiProperty
{
    private UiProperty(string name, Type ownerType, T defaultValue, PropertyOptions options)
        : base(name, ownerType, typeof(T), options)
    {
        DefaultValue = defaultValue;
    }

    public T DefaultValue { get; }
    /// <summary>Returns the raw default for an owner, before coercion and validation.</summary>
    public T GetDefaultValue(UiObject owner) => Options is UiPropertyOptions<T> { DefaultValueProvider: { } provider }
        ? provider(owner) : DefaultValue;
    public override PropertyEffects Effects => Options is UiPropertyOptions<T> typed ? typed.Effects : base.Effects;
    internal override object? ReadBase(UiObject owner) => owner.GetBaseValue(this);
    internal override bool ValuesEqual(object? left, object? right) => EqualityComparer<T>.Default.Equals((T)left!, (T)right!);
    internal override IPropertySnapshot CreateSnapshot(UiObject owner) => new PropertySnapshot<T>(this, owner);
    internal T Normalize(UiObject owner, T value)
    {
        if (Options is UiPropertyOptions<T> options)
        {
            if (options.Coerce is { } coerce) value = coerce(owner, value);
            if (options.Validate is { } validate && !validate(owner, value)) throw new ArgumentException($"Invalid value for '{this}'.");
        }
        return value;
    }

    internal override ITransitionState CreateTransitionState() => new TransitionState<T>(this);

    public static UiProperty<T> Register<TOwner>(string name, T defaultValue = default!, PropertyOptions? options = null)
    {
        options ??= new UiPropertyOptions<T>();
        if (options.GetType().IsGenericType && options is not UiPropertyOptions<T>) throw new ArgumentException("Property options must have the same value type as the property.", nameof(options));
        if (options is UiPropertyOptions<T> typed && typed.Effects is not (PropertyEffects.None or PropertyEffects.Paint or PropertyEffects.Arrange or PropertyEffects.Measure)) throw new ArgumentException("Invalid property effects.", nameof(options));
        if (!typeof(UiObject).IsAssignableFrom(typeof(TOwner))) throw new ArgumentException("Property owners must derive from UiObject.");
        var property = new UiProperty<T>(name, typeof(TOwner), defaultValue, options);
        if (!typeof(Element).IsAssignableFrom(typeof(TOwner)) && (property.Styleable || property.Inherits || property.Animatable || property.Effects != PropertyEffects.None))
            throw new ArgumentException("Visual property options require an Element owner.");
        if (property.Animatable && !property.Styleable) throw new ArgumentException("Animation requires Styleable=true.");
        UiPropertyRegistry.Register(property);
        return property;
    }
}

internal interface IPropertySnapshot
{
    PropertyChangeOrigin Origin { get; set; }
    bool Pending { get; }
    void Capture(UiObject owner);
    bool Commit(UiObject owner);
    object? OldValue { get; }
    object? NewValue { get; }
}
internal sealed class PropertySnapshot<T>(UiProperty<T> property, UiObject owner) : IPropertySnapshot
{
    public PropertyChangeOrigin Origin { get; set; }
    private T _old = owner.GetBaseValue(property), _current = owner.GetBaseValue(property);
    public bool Pending { get; private set; }
    public void Capture(UiObject target)
    {
        if (Pending) return;
        _old = target.GetBaseValue(property);
        Pending = true;
    }
    public bool Commit(UiObject target)
    {
        if (!Pending) _old = _current;
        _current = target.GetBaseValue(property);
        Pending = false;
        return !EqualityComparer<T>.Default.Equals(_old, _current);
    }
    public object? OldValue => _old;
    public object? NewValue => _current;
}

/// <summary>
/// 属性本地值的存储标记。值以 <see cref="ValueBox{T}"/> 的泛型字段内联保存，
/// 再以引用类型身份存入字典，避免把值类型装箱成 <see cref="object"/>（A1 去装箱）。
/// </summary>
internal interface IValueBox
{
}

/// <summary>
/// 强类型值盒：<typeparamref name="T"/> 以字段内联，命中已有盒子时只改
/// <see cref="Value"/> 即可复用，重复赋值不再产生装箱与新对象分配。
/// </summary>
internal sealed class ValueBox<T> : IValueBox
{
    private T _value;
    private Func<UiObject, T>? _resource;
    public bool IsDynamic => _resource is not null;
    public T Value { get => _value; set { _resource = null; _value = value; } }
    public T Resolve(UiObject element) => _resource is { } resolve ? resolve(element) : _value;
    public ValueBox(T value) => _value = value;
    public ValueBox(Func<UiObject, T> resource) { _resource = resource; _value = default!; }
}

/// <summary>属性注册表：编译器与 LSP 未来的组件元数据查询入口。</summary>
public static class UiPropertyRegistry
{
    internal static IEnumerable<UiProperty> All => s_properties.Values;
    // 各类型的静态构造器可能在多线程并行触发首次注册，必须线程安全
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(Type Owner, string Name), UiProperty> s_properties = new();

    internal static void Register(UiProperty property)
    {
        if (!s_properties.TryAdd((property.OwnerType, property.Name), property))
            throw new InvalidOperationException($"Property '{property.OwnerType.Name}.{property.Name}' is already registered.");
    }

    public static UiProperty? Find(Type ownerType, string name)
        => s_properties.TryGetValue((ownerType, name), out var property) ? property : null;
}
