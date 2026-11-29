using BubuUI;
using BubuUI.Elements;

namespace BubuUI.Rendering;

/// <summary>Applies typed rules in specificity and registration order within component/template scopes.</summary>
public sealed class StyleRegistry : IStyleProvider
{
    private readonly List<(Func<Element, bool> Owner, Func<Element, bool>? Part, int Specificity, ThemeSetter[] Setters, Type? Scope, int Layer, int Order)> _rules = [];
    private readonly HashSet<(Type Module, Type? Scope)> _modules = [];
    public bool InstallModule(Type module, Type? scope = null) => _modules.Add((module, scope));
    public void AddRule(Func<Element, bool> owner, Func<Element, bool>? part, params ThemeSetter[] setters) => AddRule(owner, part, 0, setters);
    public void AddRule(Func<Element, bool> owner, Func<Element, bool>? part, int specificity, params ThemeSetter[] setters) => _rules.Add((owner, part, specificity, setters.ToArray(), null, 0, 0));
    public void AddScopedRule(Type scope, Func<Element, bool> owner, Func<Element, bool>? part, int specificity, params ThemeSetter[] setters)
        => _rules.Add((owner, part, specificity, setters.ToArray(), scope, 2, 0));

    public RuleRegistration ModuleRules(Type? scope, int order) => new(this, scope, order);

    public sealed class RuleRegistration(StyleRegistry registry, Type? scope, int order)
    {
        public void AddRule(Func<Element, bool> owner, Func<Element, bool>? part, int specificity, params ThemeSetter[] setters)
            => registry._rules.Add((owner, part, specificity, setters.ToArray(), scope, scope is null ? 0 : 1, order));
    }
    public void ApplyRules(Element element)
    {
        if (_rules.Count == 0) return;
        var values = new Dictionary<StyledProperty, ThemeSetter>();
        var transitions = new Dictionary<StyledProperty, ThemeSetter>();
        foreach (var rule in _rules.OrderBy(r => r.Layer).ThenBy(r => r.Specificity)
            .ThenBy(r => r.Scope is null ? -1 : (r.Part is null ? element : element.TemplatedParent)?.StyleScopeOrder(r.Scope) ?? -1)
            .ThenBy(r => r.Order))
            if (rule.Part is null
                ? (rule.Scope is { } scope ? element.HasStyleScope(scope) : element.TemplatedParent is null) && rule.Owner(element)
                : element.TemplatedParent is { } owner && (rule.Scope is null || owner.HasStyleScope(rule.Scope)) && rule.Owner(owner) && rule.Part(element))
                foreach (var setter in rule.Setters) (setter.IsTransition ? transitions : values)[setter.TargetProperty] = setter;
        using var batch = element.BeginValueBatch();
        element.ReplaceRuleTransitions(transitions);
        element.ReplaceRuleValues(values);
    }
    public void ApplyTemplateStyles(Element owner)
    {
        if (_rules.Count == 0 || owner.TemplateRoot is null) return;
        foreach (var part in new[] { owner.TemplateRoot }.Concat(owner.TemplateRoot.Descendants()))
        {
            if (!ReferenceEquals(part.TemplatedParent, owner)) continue;
            ApplyRules(part);
        }
    }
    public static StyleRegistry Instance { get; } = new();

    /// <summary>Structural selectors stay within the same template scope.</summary>
    public static bool MatchesAncestor(Element element, Func<Element, bool> predicate, bool direct, Type? scope = null)
    {
        for (var parent = element.Parent; parent is not null && ReferenceEquals(parent.TemplatedParent, element.TemplatedParent); parent = parent.Parent)
        {
            if (scope is not null && !element.SharesStyleScope(parent, scope)) break;
            if (predicate(parent)) return true;
            if (direct) return false;
        }
        return false;
    }
}
