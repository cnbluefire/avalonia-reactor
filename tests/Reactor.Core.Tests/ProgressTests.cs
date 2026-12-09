using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>进度指示器契约：确定填充比例、弧扫掠角、不确定相位推进、语义有无与钳制。</summary>
public sealed class ProgressTests
{
    [Fact]
    public void Linear_Determinate_Fills_Proportion_Of_Track()
    {
        var node = new LinearProgressNode(0.25f);
        Layout(node, 200, 8);

        var fills = DrawOps(node).OfType<FillRoundedRectOp>().ToList();
        Assert.Equal(2, fills.Count);
        Assert.Equal(200, fills[0].Rect.Width);
        Assert.Equal(50, fills[1].Rect.Width);
    }

    [Fact]
    public void Progress_Is_Clamped_And_NaN_Is_Indeterminate()
    {
        var node = new LinearProgressNode(1.5f);
        Assert.Equal(1f, node.Progress);

        node.Progress = -0.5f;
        Assert.Equal(0f, node.Progress);

        node.Progress = float.NaN;
        Assert.Null(node.Progress);
        Assert.True(node.IsIndeterminate);
    }

    [Fact]
    public async Task Indeterminate_Phase_Advances_With_Frame_Clock()
    {
        var clock = new ManualFrameClock();
        var node = new LinearProgressNode(null, clock);
        Layout(node, 200, 8);

        for (var i = 0; i < 600 && node.PhaseValue < 0.9f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.True(node.PhaseValue > 0.5f, $"phase={node.PhaseValue}");

        // 转回确定型：相位循环停止，值保留。
        var stoppedAt = node.PhaseValue;
        node.Progress = 0.5f;
        clock.Advance(50_000_000);
        await Task.Delay(20);
        Assert.Equal(stoppedAt, node.PhaseValue);
    }

    [Fact]
    public void Circular_Determinate_Arc_Sweeps_From_Top()
    {
        var node = new CircularProgressNode(0.25f);
        Layout(node, 40, 40);

        var arcs = DrawOps(node).OfType<StrokeArcOp>().ToList();
        Assert.Equal(2, arcs.Count);
        Assert.Equal(360, arcs[0].SweepAngleDegrees);
        Assert.Equal(-90, arcs[1].StartAngleDegrees);
        Assert.Equal(90, arcs[1].SweepAngleDegrees);
    }

    [Fact]
    public void Semantics_RangeInfo_Only_When_Determinate()
    {
        var node = new LinearProgressNode(0.4f);
        var semantics = node.Modifiers.Find<Semantics>()!;
        Assert.Equal(new ProgressBarRangeInfo(0.4f, 0f, 1f), semantics.ProgressBarRangeInfo);
        Assert.Null(semantics.SetProgress);

        node.Progress = null;
        Assert.Null(semantics.Configuration.Get(SemanticsProperties.ProgressBarRangeInfo));
    }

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
