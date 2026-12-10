using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>进度指示器契约：确定填充比例、弧扫掠角、未绑定时不确定型静态呈现、语义有无与钳制。</summary>
public sealed class ProgressTests
{
    [Fact]
    public void Linear_Determinate_Fills_Proportion_Of_Track()
    {
        var node = ProgressControl.Create(ProgressKind.Linear, 0.25f);
        Layout(node, 200, 8);

        var fills = DrawOps(node).OfType<FillRoundedRectOp>().ToList();
        Assert.Equal(2, fills.Count);
        Assert.Equal(200, fills[0].Rect.Width);
        Assert.Equal(50, fills[1].Rect.Width);
    }

    [Fact]
    public void Progress_Is_Clamped_And_NaN_Is_Indeterminate()
    {
        var node = ProgressControl.Create(ProgressKind.Linear, 1.5f);
        Assert.Equal(1f, DrawOf(node).Progress);

        ProgressControl.Update(node, -0.5f);
        Assert.Equal(0f, DrawOf(node).Progress);

        ProgressControl.Update(node, float.NaN);
        Assert.Null(DrawOf(node).Progress);
        Assert.True(DrawOf(node).IsIndeterminate);
    }

    [Fact]
    public void Linear_Indeterminate_Unbound_Draws_Nothing_And_Indicators_Hidden()
    {
        var node = ProgressControl.Create(ProgressKind.Linear, null);
        Layout(node, 200, 3);

        // 未绑定 composition：本节点留白、双指示器隐藏（动画只在服务端，无 UI 线程逐帧回退）。
        Assert.Empty(DrawOps(node).OfType<FillRoundedRectOp>());
        var state = DrawOf(node);
        Assert.False(state.Indicator1Node!.IsVisible);
        Assert.False(state.Indicator2Node!.IsVisible);
    }

    [Fact]
    public void Circular_Indeterminate_Unbound_Draws_Static_Top_Arc()
    {
        var node = ProgressControl.Create(ProgressKind.Circular, null);
        Layout(node, 40, 40);

        var arcs = DrawOps(node).OfType<StrokeArcOp>().ToList();
        Assert.Equal(2, arcs.Count);
        Assert.Equal(360, arcs[0].SweepAngleDegrees);
        Assert.Equal(-90, arcs[1].StartAngleDegrees);
        Assert.Equal(160, arcs[1].SweepAngleDegrees);
        Assert.False(DrawOf(node).ForegroundNode!.IsVisible);
    }

    [Fact]
    public void Circular_Determinate_Arc_Sweeps_From_Top()
    {
        var node = ProgressControl.Create(ProgressKind.Circular, 0.25f);
        Layout(node, 40, 40);

        var arcs = DrawOps(node).OfType<StrokeArcOp>().ToList();
        Assert.Equal(2, arcs.Count);
        Assert.Equal(360, arcs[0].SweepAngleDegrees);
        Assert.Equal(-90, arcs[1].StartAngleDegrees);
        Assert.Equal(90, arcs[1].SweepAngleDegrees);
    }

    [Fact]
    public void Linear_Indicators_Measure_Against_Bar_Width_Not_Available_Width()
    {
        var node = ProgressControl.Create(ProgressKind.Linear, null);
        var state = DrawOf(node);

        // 可用宽 800、条期望宽 200：指示器应按条宽的 40%/60%（80/120），不是可用宽的比例。
        node.Measure(Constraints.Loose(800, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        Assert.Equal(200, node.Size.Width);
        Assert.Equal(80, state.Indicator1Node!.Size.Width);
        Assert.Equal(120, state.Indicator2Node!.Size.Width);
        Assert.Equal(3, state.Indicator1Node.Size.Height);
    }

    [Fact]
    public void Linear_Clip_Is_Pinned_Before_CustomDraw_Layout_Modifier()
    {
        // 裁剪空间按链上在先的布局修饰符收窄：Clip 若钉在 CustomDraw 之后，
        // 空间会取内容测量宽（120）而把指示器裁到半条外。钉在前面取节点全幅。
        var node = ProgressControl.Create(ProgressKind.Linear, null);
        var clipIndex = -1;
        var customIndex = -1;
        for (var i = 0; i < node.Modifiers.Count; i++)
        {
            if (node.Modifiers[i] is Clip)
                clipIndex = i;
            if (node.Modifiers[i] is CustomDrawModifierNode)
                customIndex = i;
        }

        Assert.True(clipIndex >= 0 && customIndex >= 0 && clipIndex < customIndex,
            $"clip={clipIndex} custom={customIndex}");
    }

    [Fact]
    public void Semantics_RangeInfo_Only_When_Determinate()
    {
        var node = ProgressControl.Create(ProgressKind.Linear, 0.4f);
        var semantics = node.Modifiers.Find<Semantics>()!;
        Assert.Equal(new ProgressBarRangeInfo(0.4f, 0f, 1f), semantics.ProgressBarRangeInfo);
        Assert.Null(semantics.SetProgress);

        ProgressControl.Update(node, null);
        Assert.Null(semantics.Configuration.Get(SemanticsProperties.ProgressBarRangeInfo));
    }

    static ProgressState DrawOf(Node node) => ProgressControl.StateOf((ContainerNode)node);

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
