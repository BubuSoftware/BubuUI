using System;

namespace BubuUI;

/// <summary>Identifies the generated, versioned style module contract across assemblies.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class StyleModuleAttribute(params string[] classes) : Attribute
{
    public string[] Classes { get; } = classes;
}

/// <summary>Preserves a control theme's target type for compile-time resource checking.</summary>
[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class StyleThemeAttribute(Type targetType) : Attribute
{
    public Type TargetType { get; } = targetType;
}
