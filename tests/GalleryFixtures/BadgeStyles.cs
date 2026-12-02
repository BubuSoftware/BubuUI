using BubuUI;

namespace Gallery;

/// <summary>演示用枚举：样式表里写 keyword（<c>Tone: Success</c>）。</summary>
public enum BadgeTone
{
    Neutral,
    Success,
    Danger,
}

/// <summary>
/// A custom control exposes real styled properties for numeric, enum and string values.
/// Typed selectors and inline Style bind these same fields on BadgeStyles instances.
/// </summary>
public class BadgeStyles : BubuUI.Controls.Button
{
    /// <summary>裸数字形态：<c>Glow: 6</c>。属性名缺省 = 字段名去 Property 后缀。</summary>
    public static readonly UiProperty<double> GlowProperty =
        UiProperty<double>.Register<BadgeStyles>("Glow", 0d, options: new PropertyOptions());

    /// <summary>枚举 keyword 形态：<c>Tone: Success</c>（成员表编译期校验，发射 T.Member）。</summary>
    public static readonly UiProperty<BadgeTone> ToneProperty =
        UiProperty<BadgeTone>.Register<BadgeStyles>("Tone", BadgeTone.Neutral, options: new PropertyOptions());

    /// <summary>字符串形态：<c>BadgeLabel: "bss"</c>。</summary>
    public static readonly UiProperty<string> BadgeLabelProperty =
        UiProperty<string>.Register<BadgeStyles>("BadgeLabel", "", options: new PropertyOptions());
    public double Glow { get => GetValue(GlowProperty); set => SetValue(GlowProperty, value); }
    public BadgeTone Tone { get => GetValue(ToneProperty); set => SetValue(ToneProperty, value); }
    public string BadgeLabel { get => GetValue(BadgeLabelProperty); set => SetValue(BadgeLabelProperty, value); }
}
