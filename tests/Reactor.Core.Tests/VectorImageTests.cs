using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>矢量图模型与节点：构建器树结构、单次使用、测量与绘制指令、染色与透明连乘。</summary>
public sealed class VectorImageTests
{
    static readonly Color Accent = Color.FromRgb(0x00, 0x78, 0xD4);

    static VectorImage Heart(Color? fill = null) =>
        new VectorImageBuilder("heart")
            .AddPath("M4 4H20V20H4Z", fill: fill ?? Accent)
            .Build();

    [Fact]
    public void Builder_Assembles_Group_Tree_With_Transforms()
    {
        var image = new VectorImageBuilder("icon", defaultWidth: 48, defaultHeight: 48)
            .AddPath("M0 0H24V24H0Z", fill: Accent)
            .BeginGroup("badge", rotation: 45, pivotX: 12, pivotY: 12, alpha: 0.5)
            .AddPath("M0 0L24 24", stroke: Accent, strokeLineWidth: 2, strokeLineCap: StrokeLineCap.Round)
            .BeginGroup("inner", scaleX: 2, scaleY: 2)
            .AddPath(PathParser.Parse("M1 1H2V2H1Z"))
            .EndGroup()
            .EndGroup()
            .Build();

        Assert.Equal("icon", image.Name);
        Assert.Equal(48, image.DefaultWidth);
        Assert.Equal(24, image.ViewportWidth);
        Assert.Equal(2, image.Root.Children.Count);

        var badge = Assert.IsType<VectorGroup>(image.Root.Children[1]);
        Assert.Equal("badge", badge.Name);
        Assert.Equal(45, badge.Rotation);
        Assert.Equal(0.5, badge.Alpha);

        var diagonal = Assert.IsType<VectorPath>(badge.Children[0]);
        Assert.Equal(2, diagonal.StrokeLineWidth);
        Assert.Equal(StrokeLineCap.Round, diagonal.StrokeLineCap);

        var inner = Assert.IsType<VectorGroup>(badge.Children[1]);
        Assert.Equal(2, inner.ScaleX);
    }

    [Fact]
    public void Builder_Is_Single_Use_And_Balanced()
    {
        var builder = new VectorImageBuilder().AddPath("M0 0H1V1H0Z");
        Assert.Throws<InvalidOperationException>(() => builder.EndGroup());

        builder.Build();
        Assert.Throws<InvalidOperationException>(() => builder.Build());
        Assert.Throws<InvalidOperationException>(() => builder.AddPath("M0 0H1V1H0Z"));
    }

    [Fact]
    public void Builder_Auto_Closes_Open_Groups()
    {
        var image = new VectorImageBuilder()
            .AddPath("M0 0H24V24H0Z")
            .BeginGroup("open")
            .AddPath("M1 1H2V2H1Z")
            .Build();

        Assert.IsType<VectorGroup>(image.Root.Children[1]);
    }

    [Fact]
    public void Node_Measures_To_Intrinsic_Size_Under_Loose_Constraints()
    {
        var node = new VectorImageNode(Heart());
        node.Measure(Constraints.Loose(500, 500), new MeasureContext());

        Assert.Equal(24, node.Size.Width);
        Assert.Equal(24, node.Size.Height);
    }

    [Fact]
    public void Node_Draw_Emits_ViewTransform_And_Fill()
    {
        var node = new VectorImageNode(Heart());
        Layout(node, 48, 48);

        var ops = DrawOps(node);
        Assert.Contains(ops, op => op is PushTransformOp);
        var fill = Assert.Single(ops.OfType<FillPathOp>());
        Assert.Equal(Accent, SolidOf(fill.Fill));
        Assert.Equal(PathFillType.NonZero, fill.FillType);
    }

    [Fact]
    public void Node_Tint_Replaces_Fill_And_Stroke_Colors()
    {
        var image = new VectorImageBuilder()
            .AddPath("M0 0H24V24H0Z", fill: Accent, stroke: Accent, strokeLineWidth: 1)
            .Build();
        var node = new VectorImageNode(image) { TintColor = Color.FromRgb(0xFF, 0x00, 0x00) };
        Layout(node, 24, 24);

        var ops = DrawOps(node);
        Assert.Equal(Color.FromRgb(0xFF, 0x00, 0x00), SolidOf(Assert.Single(ops.OfType<FillPathOp>()).Fill));
        Assert.Equal(Color.FromRgb(0xFF, 0x00, 0x00), SolidOf(Assert.Single(ops.OfType<StrokePathOp>()).Stroke));
    }

    [Fact]
    public void Group_And_Path_Alpha_Multiply()
    {
        var image = new VectorImageBuilder()
            .BeginGroup(alpha: 0.5)
            .AddPath("M0 0H24V24H0Z", fill: Color.FromArgb(200, 1, 2, 3), fillAlpha: 0.5)
            .EndGroup()
            .Build();
        var node = new VectorImageNode(image);
        Layout(node, 24, 24);

        var fill = Assert.Single(DrawOps(node).OfType<FillPathOp>());
        Assert.Equal(50, SolidOf(fill.Fill).A); // 200 * 0.5(组) * 0.5(路径)
    }

    [Fact]
    public void Group_Clip_Emits_Path_Clip_Op()
    {
        var image = new VectorImageBuilder()
            .BeginGroup(clipPathData: PathParser.Parse("M4 4H20V20H4Z"))
            .AddPath("M0 0H24V24H0Z", fill: Accent)
            .EndGroup()
            .Build();
        var node = new VectorImageNode(image);
        Layout(node, 24, 24);

        Assert.Contains(DrawOps(node), op => op is PushPathClipOp);
    }

    [Fact]
    public void Image_Change_Invalidates_Measure()
    {
        var node = new VectorImageNode(Heart());
        node.Measure(Constraints.Loose(500, 500), new MeasureContext());
        Assert.Equal(24, node.Size.Width);

        node.Image = new VectorImageBuilder(defaultWidth: 48, defaultHeight: 12)
            .AddPath("M0 0H24V24H0Z", fill: Accent)
            .Build();
        node.Measure(Constraints.Loose(500, 500), new MeasureContext());

        Assert.Equal(48, node.Size.Width);
        Assert.Equal(12, node.Size.Height);
    }

    static Color SolidOf(Brush brush) => Assert.IsType<SolidColor>(brush).Color;

    static List<DrawOp> DrawOps(Node node)
    {
        var list = new DrawList();
        node.Draw(list, new DrawContext());
        return new List<DrawOp>(list.Ops);
    }

    static void Layout(Node node, double width, double height)
    {
        node.Measure(Constraints.Tight(width, height), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
    }
}
