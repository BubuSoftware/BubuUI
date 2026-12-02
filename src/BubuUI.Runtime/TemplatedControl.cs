namespace BubuUI.Controls;

/// <summary>Convenient panel base for controls whose content is provided by a visual template.</summary>
public class TemplatedControl : Panel
{
    protected override double TemplatePadding => Padding;
    protected internal override Size MeasureCore(Size available)
    {
        var inner = new Size(Math.Max(0, available.Width - Padding * 2), Math.Max(0, available.Height - Padding * 2));
        foreach (var child in Children) child.Measure(inner);
        return new(Children.Select(c => c.DesiredSize.Width).DefaultIfEmpty().Max() + Padding * 2,
            Children.Select(c => c.DesiredSize.Height).DefaultIfEmpty().Max() + Padding * 2);
    }
    protected internal override void ArrangeCore(Rect final)
    {
        foreach (var child in Children) child.Arrange(new(Padding, Padding, Math.Max(0, final.Width - Padding * 2), Math.Max(0, final.Height - Padding * 2)));
    }
}

/// <summary>Projects caller-owned content. Replacing a template detaches it without disposing it.</summary>
[UiContent(UiContentKind.None)]
public class ContentPresenter : ContentControl
{
    [UiPropertyMetadata(Styleable = true)]
    public static readonly UiProperty<Element?> ContentProperty = UiProperty<Element?>.Register<ContentPresenter>(nameof(Content), null, new() { Invalidate = InvalidateKind.Measure });
    public ContentPresenter() => PropertyChanged += (_, property) => { if (property == ContentProperty) SyncContent(); };
    [UiPropertyMetadata(Styleable = true)]
    public static readonly UiProperty<string> LabelProperty = UiProperty<string>.Register<ContentPresenter>(nameof(Label), "", new() { Invalidate = InvalidateKind.Measure });
    [UiPropertyMetadata(Styleable = true)]
    public static readonly UiProperty<double> HorizontalPaddingProperty = UiProperty<double>.Register<ContentPresenter>(nameof(HorizontalPadding), 0, new UiPropertyOptions<double> { Styleable = true, Coerce = static (_, value) => Math.Max(0, value), Effects = PropertyEffects.Measure });
    [UiPropertyMetadata(Styleable = true)]
    public static readonly UiProperty<double> VerticalPaddingProperty = UiProperty<double>.Register<ContentPresenter>(nameof(VerticalPadding), 0, new UiPropertyOptions<double> { Styleable = true, Coerce = static (_, value) => Math.Max(0, value), Effects = PropertyEffects.Measure });
    [UiPropertyMetadata(Styleable = true)]
    public static readonly UiProperty<HorizontalAlignment> TextAlignmentProperty = UiProperty<HorizontalAlignment>.Register<ContentPresenter>(nameof(TextAlignment), HorizontalAlignment.Center, new() { Invalidate = InvalidateKind.Render });
    public string Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public double HorizontalPadding { get => GetValue(HorizontalPaddingProperty); set => SetValue(HorizontalPaddingProperty, value); }
    public double VerticalPadding { get => GetValue(VerticalPaddingProperty); set => SetValue(VerticalPaddingProperty, value); }
    public HorizontalAlignment TextAlignment { get => GetValue(TextAlignmentProperty); set => SetValue(TextAlignmentProperty, value); }
    private Element? _presented;
    public new Element? Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }
    internal void SyncContent()
    {
        if (TemplatedParent?.IsBuildingTemplate == true) return;
        var value = Content;
        // Handwritten factories assign Content before the template engine can set
        // TemplatedParent. Keep the current projection intact until validation ends.
        for (var owner = value; owner is not null; owner = owner.Parent)
            if (owner.IsBuildingTemplate) return;
        if (ReferenceEquals(value, _presented)) return;
        for (Element? ancestor = this; ancestor is not null; ancestor = ancestor.Parent)
            if (ReferenceEquals(value, ancestor)) throw new InvalidOperationException("Content cannot contain its presenter or an ancestor.");
        if (value?.Parent is Panel old) old.Children.Remove(value);
        _presented = value;
        base.Content = value;
    }
    internal void ReleaseContent() { base.Content = null; _presented = null; }
    public override void Dispose() { ReleaseContent(); base.Dispose(); }
    private double HPad => Padding + HorizontalPadding;
    private double VPad => Padding + VerticalPadding;
    protected internal override Size MeasureCore(Size available)
    {
        var inner = new Size(Math.Max(0, available.Width - 2 * HPad), Math.Max(0, available.Height - 2 * VPad));
        Content?.Measure(inner);
        var text = TextMeasurer.Current.Measure(Label, GetValue(TextBlock.FontSizeProperty));
        var size = Content?.DesiredSize ?? new Size(text.Width, text.Height);
        return new(size.Width + 2 * HPad, size.Height + 2 * VPad);
    }
    protected internal override void ArrangeCore(Rect final) => Content?.Arrange(new(HPad, VPad,
        Math.Max(0, final.Width - 2 * HPad), Math.Max(0, final.Height - 2 * VPad)));
    public override Rect? GetContentClip() => new Rect(HPad, VPad,
        Math.Max(0, FinalRect.Width - 2 * HPad), Math.Max(0, FinalRect.Height - 2 * VPad));
    public override void Render(IElementDrawingContext context)
    {
        base.Render(context);
        if (Content is not null) return;
        var font = GetValue(TextBlock.FontSizeProperty);
        var text = TextMeasurer.Current.Measure(Label, font);
        var x = TextAlignment is HorizontalAlignment.Left or HorizontalAlignment.Stretch ? HPad : TextAlignment == HorizontalAlignment.Right ? FinalRect.Width - HPad - text.Width : (FinalRect.Width - text.Width) / 2;
        context.PushClip(new(HPad, VPad,
            Math.Max(0, FinalRect.Width - HPad * 2), Math.Max(0, FinalRect.Height - VPad * 2)));
        context.Text(Label, new(x, (FinalRect.Height - text.Height) / 2), font, Foreground);
        context.PopClip();
    }
}
