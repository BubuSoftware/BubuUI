using System;
using System.Collections.Generic;

namespace BubuUI;

/// <summary>
/// Applies typed application rules and explicit template rules through a host-installed provider.
/// Values share StyledProperty identity with local/template/skin values; precedence is defined by Element.
/// </summary>
public interface IStyleProvider
{
    void ApplyRules(Element element) { }
    void ApplyTemplateStyles(Element owner) { }
    /// <summary>Retains the generated component's registration entry point for metadata updates.</summary>
    void RegisterComponent(Type component, Action<IStyleProvider> build) { }
}

/// <summary>样式系统装配点：宿主启动时设置实现；null（默认）时 <see cref="Element.Classes"/> 只存储不生效。</summary>
public static class Styling
{
    private static IStyleProvider? _provider;

    /// <summary>全局样式提供者。setter 必须在元素挂载前装配（宿主 Main 早期）。</summary>
    public static IStyleProvider? Provider
    {
        get => _provider;
        set
        {
            _provider = value;
            // 装配时机晚于元素建树的自检场景：对已声明 Classes 的存量元素补应用一次。
            if (value is null || PendingClasses.Count == 0)
                return;
            foreach (var (element, classes) in PendingClasses)
            {
                value.ApplyRules(element);
            }
            PendingClasses.Clear();
        }
    }

    /// <summary>Provider 未装配时声明过 Classes 的元素（装配时补应用）。</summary>
    internal static readonly List<(Element Element, IReadOnlyList<string> Classes)> PendingClasses = new();
}
