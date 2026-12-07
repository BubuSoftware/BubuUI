using BubuUI.Rendering;
using BubuUI.Rendering.Web;
using BubuUI.Text;

namespace BubuUI.Samples.WebFrame;

internal static class Program
{
    private static void Main(string[] args)
    {
        var fontPath = Path.Combine(AppContext.BaseDirectory, "wwwroot", "Roboto-Regular.ttf");
        var font = FontFace.FromBytes("Roboto", File.ReadAllBytes(fontPath));

        // Glyph ids were resolved from Roboto's cmap for this fixed sample text.
        var glyphIds = new Dictionary<char, ushort>
        {
            ['V'] = 58, ['e'] = 73, ['l'] = 80, ['o'] = 83, [' '] = 4,
            ['W'] = 59, ['b'] = 70, ['G'] = 43, ['P'] = 52, ['U'] = 57,
        };
        const string text = "Vello WebGPU";
        var glyphs = new List<ShapedGlyph>();
        double pen = 0;
        var cluster = 0;
        foreach (var ch in text)
        {
            glyphs.Add(new ShapedGlyph(glyphIds[ch], cluster++, 30, 0, 0));
            pen += 30;
        }
        var shaped = new ShapedBuffer
        {
            Text = text,
            FontSize = 48,
            Direction = TextDirection.LeftToRight,
            Glyphs = glyphs,
        };

        var list = new DisplayList(new Size(960, 540));
        list.Add(new FillRect(new Rect(0, 0, 960, 70),
            new LinearGradient(new Point(0, 0), new Point(960, 70),
            [
                GradientStop.At(0, Color.FromRgb(40, 80, 190)),
                GradientStop.At(0.5, Color.FromRgb(60, 200, 180)),
                GradientStop.At(1, Color.FromRgb(220, 90, 120)),
            ])));
        list.Add(new DropShadow(new Rect(70, 120, 320, 90), 18, 20, new Point(10, 12), Color.FromRgb(120, 40, 80)));
        list.Add(new PushLayer(0.75, LayerBlend.Multiply));
        list.Add(new FillEllipse(new Rect(540, 110, 300, 180),
            new RadialGradient(new Point(690, 200), 150,
            [
                GradientStop.At(0, Color.FromRgb(255, 220, 80)),
                GradientStop.At(1, Color.FromRgb(30, 90, 220)),
            ])));
        list.Add(new PopLayer());
        list.Add(new StrokePath(PathGeometry.Rectangle(new Rect(70, 270, 820, 40)), Color.White, 8, [16d, 10d], 3));
        list.Add(new DrawImage(ImageHandle.Checkerboard(32, 32, 8, Color.FromRgb(20, 60, 120), Color.FromRgb(240, 220, 90)),
            new Rect(80, 360, 128, 128)));
        list.Add(new DrawGlyphs(font, shaped, new Point(280, 430), Color.FromRgb(255, 240, 170)));
        list.Add(new FillPath(
            new PathGeometryBuilder().MoveTo(700, 350).LineTo(880, 480).LineTo(620, 480).Close().Build(),
            new SweepGradient(new Point(750, 440), 0, Math.PI * 2,
            [
                GradientStop.At(0, Color.FromRgb(255, 70, 70)),
                GradientStop.At(0.5, Color.FromRgb(70, 255, 120)),
                GradientStop.At(1, Color.FromRgb(255, 70, 70)),
            ], GradientExtend.Repeat)));

        var encoder = new WebSceneEncoder();
        if (!encoder.TryEncode(list, out var frame))
            throw new InvalidOperationException("DisplayList contains commands unsupported by VWGP v2.");

        var outputDir = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "wwwroot");
        Directory.CreateDirectory(outputDir);
        var framePath = Path.Combine(outputDir, "frame.vwgp");
        File.WriteAllBytes(framePath, frame);
        Console.WriteLine($"Wrote {framePath} ({frame.Length} bytes, {list.Commands.Count} display commands)");
    }
}
