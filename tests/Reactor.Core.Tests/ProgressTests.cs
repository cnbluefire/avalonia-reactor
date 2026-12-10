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
    public async Task Circular_Indeterminate_Uses_Composition_Rotation_When_Bound()
    {
        var clock = new ManualFrameClock();
        var node = ProgressControl.Create(ProgressKind.Circular, null, clock);
        var state = DrawOf(node);
        var target = new RecordingCompositionTarget();
        state.CompositionRef!.Target = target;

        Layout(node, 40, 40);

        // 绑定后量测即接入合成旋转，不再启动相位循环。
        var start = Assert.Single(target.ScalarStarts);
        Assert.Equal("RotationAngle", start.Property);
        var spec = Assert.IsType<InfiniteRepeatableSpec<float>>(start.Spec);
        Assert.Equal(1600, Assert.IsType<TweenSpec<float>>(spec.Animation).DurationMillis);

        // 绘制为固定 160° 扫掠（ModernWpf 默认）：视觉整体在服务端旋转，UI 线程不再读相位推进。
        var arcs = DrawOps(node).OfType<StrokeArcOp>().ToList();
        Assert.Equal(2, arcs.Count);
        Assert.Equal(160, arcs[1].SweepAngleDegrees);

        clock.Advance(500_000_000);
        await Task.Delay(2);
        Assert.Equal(0f, state.PhaseValue);

        // 重复量测/绘制不重复启动同一目标上的旋转。
        Layout(node, 40, 40);
        _ = DrawOps(node);
        Assert.Single(target.ScalarStarts);

        // 转确定型：停播并把角度复位到 0；再转不确定应重新启动（新一轮观测）。
        ProgressControl.Update(node, 0.5f);
        Assert.Contains("RotationAngle", target.Stopped);
        Assert.Contains(("RotationAngle", 0f), target.SetProperties);

        ProgressControl.Update(node, null);
        Assert.Equal(2, target.ScalarStarts.Count);
    }

    [Fact]
    public async Task Linear_Indeterminate_Uses_Composition_Translation_When_Bound()
    {
        var clock = new ManualFrameClock();
        var node = ProgressControl.Create(ProgressKind.Linear, null, clock);
        var state = DrawOf(node);
        var target1 = new RecordingCompositionTarget();
        var target2 = new RecordingCompositionTarget();
        state.Indicator1Ref!.Target = target1;
        state.Indicator2Ref!.Target = target2;

        Layout(node, 200, 3);
        _ = DrawOps(node);

        var start1 = Assert.Single(target1.VectorStarts);
        Assert.Equal("Translation", start1.Property);
        Assert.Equal(3, start1.Keyframes.Count);
        Assert.Equal(-80f, start1.Keyframes[0].Value.X, 2);
        Assert.Equal(240f, start1.Keyframes[1].Value.X, 2);
        Assert.Equal(240f, start1.Keyframes[2].Value.X, 2);
        var spec1 = Assert.IsType<InfiniteRepeatableSpec<float>>(start1.Spec);
        Assert.Equal(2000, Assert.IsType<TweenSpec<float>>(spec1.Animation).DurationMillis);

        var start2 = Assert.Single(target2.VectorStarts);
        Assert.Equal("Translation", start2.Property);
        Assert.Equal(-180f, start2.Keyframes[0].Value.X, 2);
        Assert.Equal(-180f, start2.Keyframes[1].Value.X, 2);
        Assert.Equal(199.2f, start2.Keyframes[2].Value.X, 2);

        // 已走 composition：相位循环被停掉，推进时钟相位不再前进。
        clock.Advance(500_000_000);
        await Task.Delay(2);
        Assert.Equal(0f, state.PhaseValue);

        // 转确定型：停播两指示器。
        ProgressControl.Update(node, 0.5f);
        Assert.Contains("Translation", target1.Stopped);
        Assert.Contains("Translation", target2.Stopped);
    }

    [Fact]
    public async Task Linear_Indeterminate_Fallback_Draws_Two_Indicators_Clipped_To_Bounds()
    {
        var clock = new ManualFrameClock();
        var node = ProgressControl.Create(ProgressKind.Linear, null, clock);
        Layout(node, 200, 3);

        for (var i = 0; i < 600 && DrawOf(node).PhaseValue < 0.45f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        // 未绑定时走兜底：双指示器按模板端点绘制，越界段钳到条内，轨道不绘制。
        var fills = DrawOps(node).OfType<FillRoundedRectOp>().ToList();
        Assert.NotEmpty(fills);
        foreach (var fill in fills)
        {
            Assert.True(fill.Rect.X >= 0 && fill.Rect.Right <= 200, $"fill={fill.Rect}");
            Assert.Equal(3, fill.Rect.Height);
        }
    }

    [Fact]
    public void Linear_Indicators_Measure_Against_Bar_Width_Not_Available_Width()
    {
        var node = ProgressControl.Create(ProgressKind.Linear, null, null);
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
        var node = ProgressControl.Create(ProgressKind.Linear, null, null);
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
        var node = ProgressControl.Create(ProgressKind.Linear, 0.4f, null);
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
