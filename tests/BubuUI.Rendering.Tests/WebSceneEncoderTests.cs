using System;
using BubuUI.Rendering;
using BubuUI.Rendering.Web;
using BubuUI.Text;
using Xunit;

namespace BubuUI.Rendering.Tests;

public class WebSceneEncoderTests
{
    private static DisplayList CreateList()
    {
        var font = FontFace.FromBytes("test", [1, 2, 3, 4]);
        var shaped = new ShapedBuffer
        {
            Text = "Hi",
            FontSize = 20,
            Direction = TextDirection.LeftToRight,
            Glyphs =
            [
                new ShapedGlyph(1, 0, 10, 0, 0),
                new ShapedGlyph(2, 1, 10, 0, 0),
            ],
        };
        var gradient = new LinearGradient(
            new Point(0, 0), new Point(100, 0),
            [GradientStop.At(0, Color.FromRgb(255, 0, 0)), GradientStop.At(1, Color.FromRgb(0, 0, 255))]);

        return new DisplayList(new Size(200, 100))
            .Add(new FillRect(new Rect(0, 0, 200, 40), gradient))
            .Add(new DrawGlyphs(font, shaped, new Point(10, 60), Color.White))
            .Add(new DrawImage(ImageHandle.Solid(4, 4, Color.FromRgb(10, 20, 30)), new Rect(10, 70, 16, 16), 0.5))
            .Add(new DropShadow(new Rect(120, 60, 60, 20), 8, 12, new Point(3, 4), Color.FromRgb(40, 40, 40)))
            .Add(new PushLayer(0.7, LayerBlend.Multiply))
            .Add(new StrokePath(PathGeometry.Rectangle(new Rect(120, 10, 60, 30)), Color.White, 2, [4d, 2d], 1))
            .Add(new PopLayer());
    }

    [Fact]
    public void EncodesV2Commands()
    {
        var encoder = new WebSceneEncoder();
        Assert.True(encoder.TryEncode(CreateList(), out var bytes));

        Assert.Equal(0x5057_4756u, BitConverter.ToUInt32(bytes, 0));
        Assert.Equal((ushort)2, BitConverter.ToUInt16(bytes, 4));
        Assert.True(BitConverter.ToUInt32(bytes, 6) > 0);
        Assert.Contains((byte)9, bytes);  // linear gradient
        Assert.Contains((byte)18, bytes); // font upload
        Assert.Contains((byte)19, bytes); // glyph run
        Assert.Contains((byte)20, bytes); // image upload
        Assert.Contains((byte)21, bytes); // image paint
        Assert.Contains((byte)23, bytes); // drop shadow
        Assert.Contains((byte)24, bytes); // dashed stroke
        Assert.Contains((byte)25, bytes); // image fill
    }

    [Fact]
    public void WritesCurveControlPointsBeforeEndPoint()
    {
        var path = new PathGeometryBuilder()
            .MoveTo(0, 0)
            .CubicTo(10, 20, 30, 40, 50, 60)
            .Close()
            .Build();
        var list = new DisplayList(new Size(100, 100))
            .Add(new FillPath(path, Color.White));

        var encoder = new WebSceneEncoder();
        Assert.True(encoder.TryEncode(list, out var bytes));

        // VWGP cubic payload is c1, c2, end — not the PathSegment field order.
        var expected = new byte[48];
        for (var i = 0; i < 6; i++)
            Array.Copy(BitConverter.GetBytes((double)(i * 10 + 10)), 0, expected, i * 8, 8);
        Assert.True(IndexOf(bytes, expected) >= 0, "cubic control points must precede the end point");
    }

    private static int IndexOf(byte[] source, byte[] pattern)
    {
        for (var i = 0; i + pattern.Length <= source.Length; i++)
        {
            var match = true;
            for (var j = 0; j < pattern.Length; j++)
                if (source[i + j] != pattern[j]) { match = false; break; }
            if (match) return i;
        }
        return -1;
    }

    [Fact]
    public void DoesNotResendResourcesOnSecondFrame()
    {
        var encoder = new WebSceneEncoder();
        var list = CreateList();
        Assert.True(encoder.TryEncode(list, out var first));
        Assert.True(encoder.TryEncode(list, out var second));

        Assert.Contains((byte)18, first);
        Assert.Contains((byte)20, first);
        Assert.DoesNotContain((byte)18, second);
        Assert.DoesNotContain((byte)20, second);
    }
}
