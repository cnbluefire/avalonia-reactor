using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>进度指示器契约：确定填充比例、弧扫掠角、未绑定时不确定型静态呈现、语义有无与钳制。</summary>
public sealed class ProgressTests
{
    [Fact]
    public void Linear_Determinate_Fills_Proportion_Of_Track()
    {
        var scheduler = new ManualRecomposerScheduler();
        var host = new ProgressHost(ProgressKind.Linear, 0.25f);
        using var engine = MountProgress(host, scheduler, out var node, out _);
        Layout(node, 200, 8);

        var fills = DrawOps(node).OfType<FillRoundedRectOp>().ToList();
        Assert.Equal(2, fills.Count);
        Assert.Equal(200, fills[0].Rect.Width);
        Assert.Equal(50, fills[1].Rect.Width);
    }

    [Fact]
    public void Progress_Is_Clamped_And_NaN_Is_Indeterminate()
    {
        var scheduler = new ManualRecomposerScheduler();
        var host = new ProgressHost(ProgressKind.Linear, 1.5f);
        using var engine = MountProgress(host, scheduler, out var node, out var state);
        Assert.Equal(1f, state.Progress);

        UpdateProgress(host, scheduler, -0.5f);
        Assert.Equal(0f, state.Progress);

        UpdateProgress(host, scheduler, float.NaN);
        Assert.Null(state.Progress);
        Assert.True(state.IsIndeterminate);
    }

    [Fact]
    public void Linear_Indeterminate_Unbound_Draws_Nothing_And_Indicators_Inactive()
    {
        var scheduler = new ManualRecomposerScheduler();
        var host = new ProgressHost(ProgressKind.Linear, null);
        using var engine = MountProgress(host, scheduler, out var node, out var state);
        Layout(node, 200, 3);

        // 未绑定 composition：本节点与双指示器都不画（动画只在服务端，无 UI 线程逐帧回退）。
        Assert.Empty(DrawOps(node).OfType<FillRoundedRectOp>());
        Assert.False(state.IndicatorsActive);
    }

    [Fact]
    public void Circular_Indeterminate_Unbound_Draws_Static_Top_Arc()
    {
        var scheduler = new ManualRecomposerScheduler();
        var host = new ProgressHost(ProgressKind.Circular, null);
        using var engine = MountProgress(host, scheduler, out var node, out var state);
        Layout(node, 40, 40);

        var arcs = DrawOps(node).OfType<StrokeArcOp>().ToList();
        Assert.Equal(2, arcs.Count);
        Assert.Equal(360, arcs[0].SweepAngleDegrees);
        Assert.Equal(-90, arcs[1].StartAngleDegrees);
        Assert.Equal(160, arcs[1].SweepAngleDegrees);
        Assert.False(state.RotationActive);
    }

    [Fact]
    public void Circular_Determinate_Arc_Sweeps_From_Top()
    {
        var scheduler = new ManualRecomposerScheduler();
        var host = new ProgressHost(ProgressKind.Circular, 0.25f);
        using var engine = MountProgress(host, scheduler, out var node, out _);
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
        var scheduler = new ManualRecomposerScheduler();
        var host = new ProgressHost(ProgressKind.Linear, null);
        using var engine = MountProgress(host, scheduler, out var node, out _);

        // 可用宽 800、条期望宽 200：指示器应按条宽的 40%/60%（80/120），不是可用宽的比例。
        node.Measure(Constraints.Loose(800, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        Assert.Equal(200, node.Size.Width);
        Assert.Equal(80, node.Children[0].Size.Width);
        Assert.Equal(120, node.Children[1].Size.Width);
        Assert.Equal(3, node.Children[0].Size.Height);
    }

    [Fact]
    public void Linear_Clip_Is_Before_CustomDraw_Layout_Modifier()
    {
        // 裁剪空间按链上在先的布局修饰符收窄：Clip 若排在 CustomDraw 之后，
        // 空间会取内容测量宽（120）而把指示器裁到半条外。排在前面取节点全幅。
        var scheduler = new ManualRecomposerScheduler();
        var host = new ProgressHost(ProgressKind.Linear, null);
        using var engine = MountProgress(host, scheduler, out var node, out _);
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
        var scheduler = new ManualRecomposerScheduler();
        var host = new ProgressHost(ProgressKind.Linear, 0.4f);
        using var engine = MountProgress(host, scheduler, out var node, out _);
        var semantics = node.Modifiers.Find<Semantics>()!;
        Assert.Equal(new ProgressBarRangeInfo(0.4f, 0f, 1f), semantics.ProgressBarRangeInfo);
        Assert.Null(semantics.SetProgress);

        UpdateProgress(host, scheduler, null);
        Assert.Null(semantics.Configuration.Get(SemanticsProperties.ProgressBarRangeInfo));
    }

    static ComponentEngine MountProgress(
        ProgressHost host, ManualRecomposerScheduler scheduler,
        out ContainerNode node, out ProgressState state)
    {
        var engine = new ComponentEngine(host, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        node = FindProgress(engine.Root!);
        state = ((ProgressState)node.Modifiers.Find<CustomDrawModifierNode>()!.Holder!);
        return engine;
    }

    static ContainerNode FindProgress(Node root)
    {
        if (root.Modifiers.Find<CustomDrawModifierNode>()?.Holder is ProgressState)
            return (ContainerNode)root;

        foreach (var child in root.Children)
        {
            try { return FindProgress(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("进度组装根未找到。");
    }

    static void UpdateProgress(ProgressHost host, ManualRecomposerScheduler scheduler, float? progress)
    {
        host.Progress = progress;
        host.Refresh!();
        scheduler.RunFrame();
    }

    private sealed record ProgressHost : Element
    {
        public ProgressHost(ProgressKind kind, float? progress)
        {
            Kind = kind;
            Progress = progress;
        }

        public ProgressKind Kind;
        public float? Progress;
        public Action? Refresh;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (tick, setTick) = ctx.UseState(0);
            Refresh = () => setTick(tick + 1);
            return new Controls.Progress(Kind, Progress);
        }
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
