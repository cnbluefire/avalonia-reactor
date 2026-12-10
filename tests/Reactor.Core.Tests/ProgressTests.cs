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
        var node = ProgressControl.Create(ProgressKind.Linear, 0.25f, null);
        Layout(node, 200, 8);

        var fills = DrawOps(node).OfType<FillRoundedRectOp>().ToList();
        Assert.Equal(2, fills.Count);
        Assert.Equal(200, fills[0].Rect.Width);
        Assert.Equal(50, fills[1].Rect.Width);
    }

    [Fact]
    public void Progress_Is_Clamped_And_NaN_Is_Indeterminate()
    {
        var node = ProgressControl.Create(ProgressKind.Linear, 1.5f, null);
        Assert.Equal(1f, DrawOf(node).Progress);

        ProgressControl.Update(node, -0.5f);
        Assert.Equal(0f, DrawOf(node).Progress);

        ProgressControl.Update(node, float.NaN);
        Assert.Null(DrawOf(node).Progress);
        Assert.True(DrawOf(node).IsIndeterminate);
    }

    [Fact]
    public async Task Indeterminate_Phase_Advances_With_Frame_Clock()
    {
        var clock = new ManualFrameClock();
        var node = ProgressControl.Create(ProgressKind.Linear, null, clock);
        Layout(node, 200, 8);

        for (var i = 0; i < 600 && DrawOf(node).PhaseValue < 0.9f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.True(DrawOf(node).PhaseValue > 0.5f, $"phase={DrawOf(node).PhaseValue}");

        // 转回确定型：相位循环停止，值保留。
        var stoppedAt = DrawOf(node).PhaseValue;
        ProgressControl.Update(node, 0.5f);
        clock.Advance(50_000_000);
        await Task.Delay(20);
        Assert.Equal(stoppedAt, DrawOf(node).PhaseValue);
    }

    [Fact]
    public void Circular_Determinate_Arc_Sweeps_From_Top()
    {
        var node = ProgressControl.Create(ProgressKind.Circular, 0.25f, null);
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
        var node = ProgressControl.Create(ProgressKind.Linear, 0.4f, null);
        var semantics = node.Modifiers.Find<Semantics>()!;
        Assert.Equal(new ProgressBarRangeInfo(0.4f, 0f, 1f), semantics.ProgressBarRangeInfo);
        Assert.Null(semantics.SetProgress);

        ProgressControl.Update(node, null);
        Assert.Null(semantics.Configuration.Get(SemanticsProperties.ProgressBarRangeInfo));
    }

    static ProgressDrawModifierNode DrawOf(Node node) => node.Modifiers.Find<ProgressDrawModifierNode>()!;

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
