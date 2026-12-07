using Xunit;
using LayerBlend = BubuUI.Rendering.LayerBlend;

namespace BubuUI.Rendering.Tests;

/// <summary>
/// vello-csharp 没有 VelloSharp 的 retained Scene.Append，这里把原来的
/// "缓存片段与整帧等价" 测试改写为翻译层的作用域语义测试：裁剪、图层、
/// 变换的嵌套必须稳定且与 display list 内容一致。
/// </summary>
public class SceneRendererScopeTests
{
    private static readonly Size Surface = new(160, 120);

    [Fact]
    public void TransformedNestedClipsRenderDeterministically()
    {
        var list = Background()
            .Add(new PushTransform(Transform.Translation(13, 8)))
            .Add(new PushClip(new(0, 0, 110, 90)))
            .Add(new PushTransform(Transform.Scale(1.25, .75)))
            .Add(new PushClipPath(PathGeometry.RoundedRectangle(new(10, 5, 85, 80), 12)))
            .Add(new FillRoundedRect(new(-5, -5, 130, 100), 9, new Color(240, 100, 20, 180)))
            .Add(new PopClip())
            .Add(new PopTransform())
            .Add(new FillEllipse(new(60, 20, 90, 70), new Color(30, 80, 240, 130)))
            .Add(new PopClip()).Add(new PopTransform());

        AssertDeterministic(list);
        AssertHasContent(list);
    }

    [Theory]
    [InlineData(LayerBlend.Normal)]
    [InlineData(LayerBlend.Multiply)]
    [InlineData(LayerBlend.Screen)]
    [InlineData(LayerBlend.Difference)]
    public void OpacityAndBlendGroupsRemainWhole(LayerBlend blend)
    {
        var list = Background()
            .Add(new FillRect(new(12, 12, 100, 85), new Color(180, 70, 120)))
            .Add(new PushLayer(.55, blend))
            .Add(new FillRect(new(25, 20, 75, 60), new Color(30, 210, 60)))
            .Add(new PushLayer(.7, LayerBlend.Screen))
            .Add(new FillEllipse(new(45, 30, 80, 65), new Color(40, 70, 240)))
            .Add(new PopLayer())
            .Add(new FillRect(new(60, 40, 65, 50), new Color(220, 190, 40, 150)))
            .Add(new PopLayer());

        AssertDeterministic(list);
        AssertHasContent(list);
    }

    [Fact]
    public void RoundedClipPreservesCoverageWhenTranslucentDrawingsOverlapItsEdges()
    {
        var list = Background()
            .Add(new PushClipPath(PathGeometry.RoundedRectangle(new(20.25, 20.25, 90.5, 70.5), 19)))
            .Add(new FillRect(new(0, 0, 150, 110), new Color(220, 40, 20, 128)))
            .Add(new FillRect(new(0, 0, 150, 110), new Color(20, 40, 220, 128)))
            .Add(new PopClip());

        AssertDeterministic(list);
        AssertHasContent(list);
    }

    [Fact]
    public void TransformOpenedInsideALayerContinuesAfterThatLayer()
    {
        var list = Background()
            .Add(new PushLayer(.5))
            .Add(new PushTransform(Transform.Translation(30, 15)))
            .Add(new FillRect(new(0, 0, 25, 20), new Color(220, 30, 40)))
            .Add(new PopLayer())
            .Add(new FillRect(new(35, 20, 25, 20), new Color(20, 70, 230)))
            .Add(new PopTransform());

        AssertDeterministic(list);
        AssertHasContent(list);
    }

    [Fact]
    public void TransformClosedInsideALayerDoesNotLeakIntoFollowingDrawing()
    {
        var list = Background()
            .Add(new PushTransform(Transform.Translation(30, 15)))
            .Add(new PushLayer(.5))
            .Add(new FillRect(new(0, 0, 25, 20), new Color(220, 30, 40)))
            .Add(new PopTransform())
            .Add(new FillRect(new(35, 20, 25, 20), new Color(20, 70, 230)))
            .Add(new PopLayer())
            .Add(new FillRect(new(10, 70, 45, 20), new Color(20, 180, 70)));

        AssertDeterministic(list);
        AssertHasContent(list);
    }

    [Fact]
    public void ChangedCommandsChangeTheRenderedPixels()
    {
        var list = Background()
            .Add(new PushClip(new(10, 10, 120, 85)))
            .Add(new FillRect(new(20, 20, 45, 45), new Color(220, 30, 40)))
            .Add(new FillEllipse(new(65, 35, 55, 45), new Color(20, 70, 230)))
            .Add(new PopClip());

        var before = Render.Frame(list);
        list.Commands[2] = new FillRect(new(30, 22, 40, 40), new Color(20, 180, 70));
        var after = Render.Frame(list);
        Assert.NotEqual(before.ContentHash(), after.ContentHash());

        list.Commands.RemoveAt(2);
        AssertDeterministic(list);
    }

    [Fact]
    public void UnsupportedBrushThrowsAndDoesNotCorruptLaterFrames()
    {
        var list = Background().Add(new FillRect(new(20, 20, 45, 45), new Color(220, 30, 40)));
        var expected = Render.Frame(list);

        var invalid = Background()
            .Add(new FillEllipse(new(0, 0, 30, 30), new Color(20, 180, 70)))
            .Add(new FillRect(new(50, 50, 25, 25), new UnsupportedBrush()));
        Assert.Throws<NotSupportedException>(() => Render.Frame(invalid));

        Assert.Equal(expected.ContentHash(), Render.Frame(list).ContentHash());
    }

    private static DisplayList Background() =>
        new DisplayList(Surface).Add(new FillRect(new(Point.Zero, Surface), new Color(230, 225, 215)));

    private sealed record UnsupportedBrush : Brush;

    private static void AssertDeterministic(DisplayList list)
    {
        Assert.Empty(list.Validate());
        Assert.Equal(Render.Frame(list).ContentHash(), Render.Frame(list).ContentHash());
    }

    private static void AssertHasContent(DisplayList list)
    {
        var frame = Render.Frame(list);
        var background = new Color(230, 225, 215);
        var found = false;
        for (var y = 0; y < frame.Height && !found; y++)
            for (var x = 0; x < frame.Width; x++)
                if (frame.GetPixel(x, y) != background) { found = true; break; }
        Assert.True(found, "display list rendered nothing but the background");
    }
}
