using System;
using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>图片节点契约：四种 Stretch 的目标矩形、UniformToFill 裁剪、属性变更失效。</summary>
public sealed class ImageTests
{
    private sealed class FakeImage(double width, double height) : IImage
    {
        public Size Size { get; } = new(width, height);
    }

    static (ImageNode Node, List<DrawOp> Ops) DrawWith(Stretch stretch, Size imageSize, Size nodeSize)
    {
        var node = new ImageNode(new FakeImage(imageSize.Width, imageSize.Height)) { Stretch = stretch };
        node.Measure(Constraints.Tight(nodeSize.Width, nodeSize.Height), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        var list = new DrawList();
        node.Draw(list, new DrawContext());
        return (node, new List<DrawOp>(list.Ops));
    }

    static DrawImageOp ImageOf(List<DrawOp> ops)
    {
        foreach (var op in ops)
        {
            if (op is DrawImageOp image)
                return image;
        }

        throw new InvalidOperationException("No image op.");
    }

    [Fact]
    public void Fill_Covers_Bounds()
    {
        var (_, ops) = DrawWith(Stretch.Fill, new Size(50, 50), new Size(200, 100));
        Assert.Equal(new Rect(0, 0, 200, 100), ImageOf(ops).Rect);
    }

    [Fact]
    public void Uniform_Fits_Inside_Centered()
    {
        var (_, ops) = DrawWith(Stretch.Uniform, new Size(100, 100), new Size(200, 100));
        Assert.Equal(new Rect(50, 0, 100, 100), ImageOf(ops).Rect);

        // 小图放大等比。
        var (_, ops2) = DrawWith(Stretch.Uniform, new Size(50, 50), new Size(200, 100));
        Assert.Equal(new Rect(50, 0, 100, 100), ImageOf(ops2).Rect);
    }

    [Fact]
    public void None_Keeps_Natural_Size_Centered()
    {
        var (_, ops) = DrawWith(Stretch.None, new Size(50, 50), new Size(200, 100));
        Assert.Equal(new Rect(75, 25, 50, 50), ImageOf(ops).Rect);
    }

    [Fact]
    public void UniformToFill_Covers_And_Clips()
    {
        var (_, ops) = DrawWith(Stretch.UniformToFill, new Size(100, 100), new Size(200, 100));

        Assert.Equal(new Rect(0, -50, 200, 200), ImageOf(ops).Rect);
        Assert.Contains(ops, op => op is PushClipOp);
    }

    [Fact]
    public void Changing_Stretch_Invalidates_Draw()
    {
        var node = new ImageNode(new FakeImage(50, 50));
        node.Measure(Constraints.Tight(200, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        node.Stretch = Stretch.None;

        var list = new DrawList();
        node.Draw(list, new DrawContext());
        Assert.Equal(new Rect(75, 25, 50, 50), ImageOf(new List<DrawOp>(list.Ops)).Rect);
    }
}
