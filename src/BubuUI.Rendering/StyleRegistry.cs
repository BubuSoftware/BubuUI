using BubuUI;
using BubuUI.Elements;

namespace BubuUI.Rendering;

/// <summary>Applies typed rules in specificity and registration order within component/template scopes.</summary>
public sealed class StyleRegistry : IStyleProvider
{
    private static readonly IReadOnlyDictionary<StyledProperty, ThemeSetter> EmptySetters = new Dictionary<StyledProperty, ThemeSetter>();
    private List<(Func<Element, bool> Owner, Func<Element, bool>? Part, int Specificity, ThemeSetter[] Setters, Type? Scope, int Layer, int Order)> _rules = [];
    private HashSet<(Type Module, Type? Scope)> _modules = [];
    private readonly List<Action<StyleRegistry>> _registrations = [];
    private int _building;
    private long _revision = HotReload.StyleRevision;

    /// <summary>Registers once per scope and retains the current generated method for hot reload.</summary>
    public void RegisterModule(Type module, Type? scope, int order, Action<StyleRegistry, Type?, int> build)
    {
        if (!_modules.Add((module, scope))) return;
        var ruleCount = _rules.Count;
        var installed = _modules.ToHashSet();
        try
        {
            _building++;
            build(this, scope, order);
        }
        catch
        {
            _rules.RemoveRange(ruleCount, _rules.Count - ruleCount);
            _modules = installed;
            _modules.Remove((module, scope));
            throw;
        }
        finally { _building--; }
        if (_building == 0) _registrations.Add(r => r.RegisterModule(module, scope, order, build));
    }

    public void RegisterComponent(Type component, Action<IStyleProvider> build) =>
        RegisterModule(component, component, 0, (registry, _, _) => build(registry));

    private void RefreshRegistrations()
    {
        var revision = HotReload.StyleRevision;
        if (_building != 0 || revision == _revision) return;
        _revision = revision;
        // Build in isolation. Removed imports and declarations disappear; failed edits keep all old rules.
        var next = new StyleRegistry { _building = 1 };
        try
        {
            foreach (var registration in _registrations) registration(next);
            _rules = next._rules;
            _modules = next._modules;
        }
        catch (Exception error) { System.Diagnostics.Trace.TraceError($"BubuUI style hot reload failed: {error}"); }
    }
    public void AddRule(Func<Element, bool> owner, Func<Element, bool>? part, params ThemeSetter[] setters) => AddRule(owner, part, 0, setters);
    public void AddRule(Func<Element, bool> owner, Func<Element, bool>? part, int specificity, params ThemeSetter[] setters)
    {
        var snapshot = setters.ToArray();
        _rules.Add((owner, part, specificity, snapshot, null, 0, 0));
        if (_building == 0) _registrations.Add(r => r.AddRule(owner, part, specificity, snapshot));
    }
    public void AddScopedRule(Type scope, Func<Element, bool> owner, Func<Element, bool>? part, int specificity, params ThemeSetter[] setters)
    {
        var snapshot = setters.ToArray();
        _rules.Add((owner, part, specificity, snapshot, scope, 2, 0));
        if (_building == 0) _registrations.Add(r => r.AddScopedRule(scope, owner, part, specificity, snapshot));
    }

    public RuleRegistration ModuleRules(Type? scope, int order) => new(this, scope, order);

    public sealed class RuleRegistration(StyleRegistry registry, Type? scope, int order)
    {
        public void AddRule(Func<Element, bool> owner, Func<Element, bool>? part, int specificity, params ThemeSetter[] setters)
        {
            var snapshot = setters.ToArray();
            registry._rules.Add((owner, part, specificity, snapshot, scope, scope is null ? 0 : 1, order));
            if (registry._building == 0) registry._registrations.Add(r => r.ModuleRules(scope, order).AddRule(owner, part, specificity, snapshot));
        }
    }
    public void ApplyRules(Element element)
    {
        RefreshRegistrations();
        if (_rules.Count == 0)
        {
            element.ReplaceRuleTransitions(EmptySetters);
            element.ReplaceRuleValues(EmptySetters);
            return;
        }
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
        if (owner.TemplateRoot is null) return;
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
