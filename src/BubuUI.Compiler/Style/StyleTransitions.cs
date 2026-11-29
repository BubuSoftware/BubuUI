using System;
using System.Collections.Generic;
using System.Globalization;
namespace BubuUI.Compiler;

public static class StyleTransitions
{
    public static IReadOnlyList<string> EasingNames { get; } = Array.AsReadOnly(new[] { "Linear", "CubicOut" });
    public static bool TryParseTransition(IEnumerable<(string Name, string Value)> fields,
        out double milliseconds, out string easing, out string error)
    {
        milliseconds = 0; easing = "Linear"; error = "";
        var hasDuration = false;
        var hasEasing = false;
        foreach (var (name, raw) in fields)
        {
            if (name == "Duration")
            {
                if (hasDuration) { error = "duplicate transition Duration"; return false; }
                hasDuration = true;
                var text = raw.Trim();
                var factor = text.EndsWith("ms", StringComparison.Ordinal) ? 1d :
                    text.EndsWith("s", StringComparison.Ordinal) ? 1000d : 0d;
                var suffix = factor == 1 ? 2 : 1;
                if (factor == 0 || !double.TryParse(text.Substring(0, text.Length - suffix), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var value) || double.IsNaN(value) || double.IsInfinity(value) ||
                    value < 0 || value * factor > TimeSpan.MaxValue.TotalMilliseconds)
                { error = "transition Duration must be a nonnegative finite time with ms or s units"; return false; }
                milliseconds = value * factor;
            }
            else if (name == "Easing")
            {
                if (hasEasing) { error = "duplicate transition Easing"; return false; }
                hasEasing = true; easing = raw.Trim();
                if (!System.Linq.Enumerable.Contains(EasingNames, easing))
                { error = "transition Easing must be Linear or CubicOut"; return false; }
            }
            else { error = $"unknown transition field '{name}'"; return false; }
        }
        if (!hasDuration) { error = "transition Duration is required"; return false; }
        return true;
    }

}
