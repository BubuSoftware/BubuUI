using System.Buffers.Binary;
using BubuUI.Controls;
using BubuUI.Rendering;
using BubuUI.Text;
using BubuUI.Themes.Fluent;
using Gallery;
using Gallery.Services;
using Microsoft.Extensions.DependencyInjection;

namespace BubuUI.Samples.GalleryBrowser;

/// <summary>
/// Owns the real shared Gallery element tree in the browser. The same instance is
/// kept alive across frames and input events, so clicks, focus, text and scrolling
/// mutate the actual .bui controls instead of a freshly rebuilt tree.
/// </summary>
internal sealed class BrowserGalleryHost : IDisposable
{
    private readonly Application _app;
    private readonly Window _window;
    // HeadlessRoot attaches the element tree to a host, which fires OnAttached on
    // every element. Without it, animatable glyph state such as ToggleSwitch.Progress
    // stays at its default (0), so an "on" switch renders its thumb on the left.
    // Mobile hosts use the same HeadlessRoot for exactly this reason.
    private readonly HeadlessRoot _host;
    private readonly Element _root;
    private readonly ThemeBinding _themeBinding;
    private readonly ElementPainter _painter;
    private IHostTheme _themeSource;
    private int _width;
    private int _height;

    public InputRouter Input => _host.Input;

    private BrowserGalleryHost(
        Application app, Window window, HeadlessRoot host, IHostTheme themeSource,
        ElementPainter painter, int width, int height)
    {
        _app = app;
        _window = window;
        _host = host;
        _root = host.Content;
        _themeBinding = new ThemeBinding(themeSource);
        _themeSource = themeSource;
        _painter = painter;
        _width = width;
        _height = height;
    }

    public static BrowserGalleryHost Create(byte[] fontBytes, int width, int height)
    {
        var font = FontFace.FromBytes("Roboto", fontBytes);
        var textPainter = new TtfTextPainter(font, fontBytes);
        TextMeasurer.Current = textPainter;

        var options = new GalleryLaunchOptions
        {
            Theme = ThemeVariant.Light,
            Width = width,
            Height = height,
            Offscreen = true,
        };

        var app = AppBuilder.Configure<GalleryApp>()
            .UseFluentTheme(ThemeVariant.Light)
            .ConfigureServices(services =>
            {
                services.AddSingleton(options);
                services.AddSingleton<IGalleryDemoState, GalleryDemoState>();
                services.AddSingleton<ITextPainter>(textPainter);
            })
            .Build();

        var window = app.MainWindow ?? throw new InvalidOperationException("GalleryApp did not create a window.");
        if (window.Content is null) throw new InvalidOperationException("Gallery window has no content.");
        var themeSource = window.Theme ?? app.DefaultTheme ?? FluentTheme.Light;
        var themeBinding = new ThemeBinding(themeSource);
        var painter = new ElementPainter(themeBinding.Current, textPainter);
        // Attach the Window (a root with no content parent), not window.Content —
        // HeadlessRoot resolves the window's ContentElement itself and propagating
        // attachment from the window satisfies ValidateHostRoot.
        var host = new HeadlessRoot(window);

        return new BrowserGalleryHost(app, window, host, themeSource, painter, width, height);
    }

    public void SetSize(int width, int height)
    {
        _width = width;
        _height = height;
    }

    public DisplayList BuildFrame()
    {
        // GalleryApp.SetTheme updates Application.DefaultTheme; there is no native
        // host here to push it into the painter, so do the same sync as WindowHost.
        var themeSource = _window.Theme ?? _app.DefaultTheme ?? FluentTheme.Light;
        if (!ReferenceEquals(themeSource, _themeSource))
        {
            _themeBinding.SetSource(themeSource);
            _themeBinding.Update(_painter, _root);
            _themeSource = themeSource;
        }

        var theme = _themeBinding.Current;
        var size = new Size(_width, _height);
        _root.EnsureInitialized();
        _root.SetThemeDefaults(theme as IElementThemeDefaults);

        // Control templates materialize during layout invalidation; the desktop host
        // runs the same measure/arrange stabilization loop before painting a frame.
        for (var round = 0; ; round++)
        {
            _root.Measure(size);
            _root.Arrange(new Rect(Point.Zero, size));
            if (!_root.ProcessInvalidations()) break;
            if (round >= 99) throw new InvalidOperationException("Gallery layout did not stabilize.");
        }

        _painter.Prepare(_root);
        return _painter.Build(_root, size, 1.0);
    }

    /// <summary>Progress running transitions by one frame (toggle thumb, hover colours, etc.).</summary>
    public void AdvanceAnimations(TimeSpan elapsed) => _host.AdvanceAnimations(elapsed);

    public void Dispose() => _host.Dispose();
}

/// <summary>
/// Minimal Unicode TTF shaper for browser use: HarfBuzzSharp ships no WebAssembly
/// native asset here, so layout and painting share plain cmap/hmtx lookups on the
/// Roboto file already downloaded by the host page.
/// </summary>
internal sealed class TtfTextPainter : ITextPainter, ITextMeasurer
{
    private readonly FontFace _face;
    private readonly TtfFont _font;
    private readonly Dictionary<(string Text, double Size), ShapedBuffer> _cache = new();

    public TtfTextPainter(FontFace face, byte[] data)
    {
        _face = face;
        _font = new TtfFont(data);
    }

    public TextLineMetrics Measure(string text, double fontSize)
    {
        var shaped = Shape(text, fontSize);
        return new(_font.Ascent(fontSize), _font.Descent(fontSize), shaped.Width);
    }

    TextMetrics ITextMeasurer.Measure(string text, double fontSize)
    {
        var metrics = Measure(text, fontSize);
        return new(metrics.Width, metrics.Height);
    }

    public void Paint(DisplayList list, string text, double fontSize, Point topLeft, Color color)
    {
        var shaped = Shape(text, fontSize);
        if (shaped.Glyphs.Count == 0) return;
        var baseline = new Point(topLeft.X, topLeft.Y + _font.Ascent(fontSize));
        list.Add(new DrawGlyphs(_face, shaped, baseline, color));
    }

    private ShapedBuffer Shape(string text, double fontSize)
    {
        if (_cache.TryGetValue((text, fontSize), out var cached)) return cached;
        var glyphs = new List<ShapedGlyph>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var codePoint = (int)text[i];
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                codePoint = char.ConvertToUtf32(text[i], text[i + 1]);
                i++;
            }

            var glyphId = _font.GlyphFor(codePoint);
            glyphs.Add(new ShapedGlyph(glyphId, i, _font.Advance(glyphId, fontSize), 0, 0));
        }

        var shaped = new ShapedBuffer
        {
            Text = text,
            FontSize = fontSize,
            Direction = TextDirection.LeftToRight,
            Glyphs = glyphs,
        };
        _cache[(text, fontSize)] = shaped;
        return shaped;
    }
}

internal sealed class TtfFont
{
    private const uint Cmap = 0x636D6170; // 'cmap'
    private const uint Head = 0x68656164; // 'head'
    private const uint Hhea = 0x68686561; // 'hhea'
    private const uint Hmtx = 0x686D7478; // 'hmtx'
    private const uint Maxp = 0x6D617870; // 'maxp'

    private readonly byte[] _data;
    private readonly ushort[]? _endCodes;
    private readonly ushort[]? _startCodes;
    private readonly short[]? _deltas;
    private readonly ushort[]? _rangeOffsets;
    private readonly (uint Start, uint End, uint Glyph)[]? _groups;
    private readonly int _cmapOffset;
    private readonly ushort[] _advances;
    private readonly ushort _unitsPerEm;
    private readonly short _ascender;
    private readonly short _descender;

    public TtfFont(byte[] data)
    {
        _data = data;
        var tables = ReadTables(data);
        _unitsPerEm = U16(data, tables[Head] + 18);
        var hhea = tables[Hhea];
        _ascender = I16(data, hhea + 4);
        _descender = I16(data, hhea + 6);
        var numGlyphs = U16(data, tables[Maxp] + 4);
        var numHMetrics = U16(data, hhea + 34);
        var hmtx = tables[Hmtx];
        _advances = new ushort[numGlyphs];
        for (var i = 0; i < numGlyphs; i++)
            _advances[i] = i < numHMetrics
                ? U16(data, hmtx + i * 4)
                : _advances[Math.Max(0, numHMetrics - 1)];

        var cmap = tables[Cmap];
        var candidates = new List<(int Priority, int Offset, int Format)>();
        for (var i = 0; i < U16(data, cmap + 2); i++)
        {
            var record = cmap + 4 + i * 8;
            var platform = U16(data, record);
            var offset = cmap + (int)U32(data, record + 4);
            var format = U16(data, offset);
            var priority = (platform, format) switch
            {
                (3, 12) => 3,
                (0, 12) => 2,
                (3, _) => 1,
                (0, _) => 1,
                _ => 0,
            };
            if (priority > 0 && (format == 4 || format == 12)) candidates.Add((priority, offset, format));
        }

        var best = candidates.OrderByDescending(c => c.Priority).FirstOrDefault();
        if (best.Priority == 0) throw new InvalidDataException("Font has no Unicode cmap subtable.");

        _cmapOffset = best.Offset;
        if (best.Format == 12)
        {
            var count = (int)U32(data, best.Offset + 12);
            _groups = new (uint, uint, uint)[count];
            for (var i = 0; i < count; i++)
            {
                var group = best.Offset + 16 + i * 12;
                _groups[i] = (U32(data, group), U32(data, group + 4), U32(data, group + 8));
            }
        }
        else
        {
            var segCount = U16(data, best.Offset + 6) / 2;
            _endCodes = new ushort[segCount];
            _startCodes = new ushort[segCount];
            _deltas = new short[segCount];
            _rangeOffsets = new ushort[segCount];
            var endBase = best.Offset + 14;
            var startBase = endBase + segCount * 2 + 2;
            var deltaBase = startBase + segCount * 2;
            var rangeBase = deltaBase + segCount * 2;
            for (var i = 0; i < segCount; i++)
            {
                _endCodes[i] = U16(data, endBase + i * 2);
                _startCodes[i] = U16(data, startBase + i * 2);
                _deltas[i] = I16(data, deltaBase + i * 2);
                _rangeOffsets[i] = U16(data, rangeBase + i * 2);
            }
        }
    }

    public double Ascent(double fontSize) => _ascender * fontSize / _unitsPerEm;
    public double Descent(double fontSize) => -_descender * fontSize / _unitsPerEm;

    public double Advance(ushort glyphId, double fontSize) =>
        glyphId < _advances.Length ? _advances[glyphId] * fontSize / _unitsPerEm : 0;

    public ushort GlyphFor(int codePoint)
    {
        if (_groups is not null)
        {
            foreach (var (start, end, glyph) in _groups)
                if (codePoint >= start && codePoint <= end)
                    return (ushort)(glyph + (codePoint - start));
            return 0;
        }

        if (_endCodes is null || _startCodes is null || _deltas is null || _rangeOffsets is null) return 0;
        for (var i = 0; i < _endCodes.Length; i++)
        {
            if (codePoint > _endCodes[i]) continue;
            if (codePoint < _startCodes[i]) return 0;
            ushort glyph;
            if (_rangeOffsets[i] == 0)
            {
                glyph = (ushort)(codePoint + _deltas[i]);
            }
            else
            {
                // idRangeOffset is measured from the idRangeOffset array entry itself.
                var address = _cmapOffset + (16 + _endCodes.Length * 6) + i * 2 + _rangeOffsets[i]
                              + (codePoint - _startCodes[i]) * 2;
                glyph = U16(_data, address);
                if (glyph != 0) glyph = (ushort)(glyph + _deltas[i]);
            }
            return glyph;
        }
        return 0;
    }

    private static Dictionary<uint, int> ReadTables(byte[] data)
    {
        var count = U16(data, 4);
        var tables = new Dictionary<uint, int>(count);
        for (var i = 0; i < count; i++)
        {
            var record = 12 + i * 16;
            tables[U32(data, record)] = (int)U32(data, record + 8);
        }
        return tables;
    }

    private static ushort U16(byte[] data, int offset) =>
        BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset, 2));

    private static short I16(byte[] data, int offset) =>
        BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(offset, 2));

    private static uint U32(byte[] data, int offset) =>
        BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset, 4));
}
