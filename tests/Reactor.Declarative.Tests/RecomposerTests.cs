using System;
using System.Threading.Tasks;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>
/// 重组合调度的行为契约：状态写入只登记，执行时机由调度器决定，
/// 同一批内合并成一次组合�?/// </summary>
public sealed class RecomposerTests
{
    [Fact]
    public void Mount_Is_Synchronous_And_Composes_Once()
    {
        var component = new CounterComponent();
        var scheduler = new ManualRecomposerScheduler();
        using var host = new ComponentEngine(component, new FixedTextShaper(), scheduler: scheduler);

        host.Mount();

        Assert.Equal(1, host.CompositionCount);
        Assert.NotNull(host.Root);
        Assert.False(host.HasPendingRecomposition);
        Assert.False(scheduler.HasPending);
    }

    [Fact]
    public void UseCompositionRef_Is_Stable_Per_Hook_Slot_Across_Renders()
    {
        var context = new RenderContext();

        context.BeginRender();
        var first = context.UseCompositionRef();
        var otherSlot = context.UseCompositionRef();

        context.BeginRender();
        var again = context.UseCompositionRef();

        Assert.Same(first, again);
        Assert.NotSame(first, otherSlot);
    }

    [Fact]
    public void Many_State_Writes_In_One_Batch_Compose_Once()
    {
        var component = new CounterComponent();
        var scheduler = new ManualRecomposerScheduler();
        using var host = new ComponentEngine(component, new FixedTextShaper(), scheduler: scheduler);
        host.Mount();

        component.Set(1);
        component.Set(2);
        component.Set(3);

        // 写入没有触发任何组合�?        Assert.Equal(1, host.CompositionCount);
        Assert.True(host.HasPendingRecomposition);
        Assert.True(scheduler.HasPending);

        scheduler.RunFrame();

        Assert.Equal(2, host.CompositionCount);
        Assert.False(host.HasPendingRecomposition);
    }

    [Fact]
    public void State_Written_During_Compose_Runs_Another_Pass_In_The_Same_Drain()
    {
        var component = new CounterComponent { WriteOnFirstRender = true };
        var scheduler = new ManualRecomposerScheduler();
        using var host = new ComponentEngine(component, new FixedTextShaper(), scheduler: scheduler);

        var committed = 0;
        host.Committed += _ => committed++;

        host.Mount();

        // 第一次组合写入状�?�?同一批里再跑一轮�?        Assert.Equal(2, host.CompositionCount);
        Assert.Equal(2, component.RenderCount);

        // 但对外仍然只算“一次”提交结束�?        Assert.Equal(1, committed);
    }

    [Fact]
    public void Synchronous_Scheduler_Keeps_Immediate_Semantics()
    {
        var component = new CounterComponent();
        using var host = new ComponentEngine(component, new FixedTextShaper());
        host.Mount();

        component.Set(5);

        Assert.Equal(2, host.CompositionCount);
        Assert.False(host.HasPendingRecomposition);
    }

    [Fact]
    public void Explicit_Render_Runs_Pending_Work_And_Makes_Queued_Frame_NoOp()
    {
        var component = new CounterComponent();
        var scheduler = new ManualRecomposerScheduler();
        using var host = new ComponentEngine(component, new FixedTextShaper(), scheduler: scheduler);
        host.Mount();

        component.Set(1);
        Assert.True(scheduler.HasPending);

        host.Render();
        Assert.Equal(2, host.CompositionCount);

        // 排队的那一帧已经被提前执行过，不应再组合一次�?        scheduler.RunFrame();
        Assert.Equal(2, host.CompositionCount);
    }

    [Fact]
    public void Dispose_Makes_Pending_Frame_NoOp()
    {
        var component = new CounterComponent();
        var scheduler = new ManualRecomposerScheduler();
        var host = new ComponentEngine(component, new FixedTextShaper(), scheduler: scheduler);
        host.Mount();

        component.Set(1);
        host.Dispose();

        scheduler.RunFrame();

        Assert.Equal(1, host.CompositionCount);
        Assert.False(host.HasPendingRecomposition);
    }

    [Fact]
    public void Zero_Sized_Scheduler_Requests_Are_Not_Counted_As_Composition()
    {
        var scheduler = new ManualRecomposerScheduler();

        Assert.False(scheduler.RunFrame());
        Assert.False(scheduler.HasPending);
    }

    [Fact]
    public void Runaway_Recomposition_Throws_Instead_Of_Looping_Forever()
    {
        var component = new CounterComponent { AlwaysWrites = true };
        using var host = new ComponentEngine(component, new FixedTextShaper());

        var error = Assert.Throws<InvalidOperationException>(() => host.Mount());

        Assert.Contains(Recomposer.MaxPassesPerDrain.ToString(), error.Message);
    }

    [Fact]
    public void Recomposer_Coalesces_Without_Host()
    {
        var passes = 0;
        var scheduler = new ManualRecomposerScheduler();
        var recomposer = new Recomposer(() => passes++, scheduler);

        recomposer.Invalidate();
        recomposer.Invalidate();
        recomposer.Invalidate();

        Assert.Equal(0, passes);
        Assert.True(recomposer.HasPendingWork);

        scheduler.RunFrame();
        Assert.Equal(1, passes);

        // 收敛之后没有待办�?        scheduler.RunFrame();
        Assert.Equal(1, passes);
        Assert.False(recomposer.HasPendingWork);
    }

    [Fact]
    public void Snapshot_State_Is_Stable_And_Writes_Do_Not_Recompose()
    {
        var component = new SnapshotComponent();
        var scheduler = new ManualRecomposerScheduler();
        using var host = new ComponentEngine(component, new FixedTextShaper(), scheduler: scheduler);
        host.Mount();

        var first = component.State;
        Assert.NotNull(first);
        Assert.Equal(1, host.CompositionCount);

        // 写入快照状态：不要求重组合�?        first!.Value = 42;

        Assert.False(host.HasPendingRecomposition);
        Assert.Equal(1, host.CompositionCount);

        host.Render();
        Assert.Same(first, component.State);
    }

    [Fact]
    public async Task AnimateValueAsState_Animates_While_Running_And_Stops_At_Target()
    {
        var component = new ProgressComponent();
        var scheduler = new ManualRecomposerScheduler();
        var clock = new ManualFrameClock();
        using var host = new ComponentEngine(
            component, new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        host.Mount();

        Assert.Equal(0f, component.Progress!.Value);

        component.SetClicks!(5);
        scheduler.RunFrame();

        // 推进时钟并处理帧间失效，直到动画到达目标（0.5）。
        for (var i = 0; i < 50 && component.Progress!.Value < 0.5f; i++)
        {
            clock.Advance(100_000_000);
            await Task.Delay(5);
            scheduler.RunFrame();
        }

        Assert.Equal(0.5f, component.Progress!.Value);
        var settledCount = host.CompositionCount;
        Assert.True(settledCount > 2, $"动画期间应有多次重组，实际 CompositionCount={settledCount}");

        // 静止后不再请求帧：推进时钟 + 处理调度也不应再重组。
        clock.Advance(100_000_000);
        await Task.Delay(5);
        scheduler.RunFrame();

        Assert.Equal(settledCount, host.CompositionCount);
    }

    private sealed record ProgressComponent : Element
    {
        public Action<int>? SetClicks;
        public Animatable<float, AnimationVector1D>? Progress;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (clicks, setClicks) = ctx.UseState(0);
            SetClicks = setClicks;

            var progress = ctx.AnimateValueAsState(
                Math.Min(clicks, 10) / 10f,
                new TweenSpec<float>(durationMillis: 300, easing: EasingFunctions.Linear),
                TwoWayConverters.Float);
            Progress = progress;

            return new TextElement { Text = progress.Value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) };
        }
    }

    [Fact]
    public async Task WithAnimation_Spec_Overrides_Declared_Spec_On_Next_Render()
    {
        var component = new AmbientProgressComponent();
        var scheduler = new ManualRecomposerScheduler();
        var clock = new ManualFrameClock();
        using var host = new ComponentEngine(
            component, new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        host.Mount();

        // 声明处是 10000ms 长动画；环境事务给出 100ms 短动画，setter 写下时捕获它。
        AnimationAmbient.WithAnimation(
            new TweenSpec<float>(durationMillis: 100, easing: EasingFunctions.Linear),
            () => component.SetClicks!(5));
        scheduler.RunFrame();

        for (var i = 0; i < 20 && component.Progress!.Value < 0.5f; i++)
        {
            clock.Advance(100_000_000);
            await Task.Delay(5);
            scheduler.RunFrame();
        }

        // 若用声明规格，200ms 后进度仅约 0.01；到达 0.5 证明环境规格生效。
        Assert.Equal(0.5f, component.Progress!.Value);
    }

    private sealed record AmbientProgressComponent : Element
    {
        public Action<int>? SetClicks;
        public Animatable<float, AnimationVector1D>? Progress;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (clicks, setClicks) = ctx.UseState(0);
            SetClicks = setClicks;

            var progress = ctx.AnimateValueAsState(
                Math.Min(clicks, 10) / 10f,
                new TweenSpec<float>(durationMillis: 10_000, easing: EasingFunctions.Linear),
                TwoWayConverters.Float);
            Progress = progress;

            return new TextElement { Text = progress.Value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) };
        }
    }

    [Fact]
    public void Snapshot_Read_In_Render_Requests_Recomposition_On_Write()
    {
        var component = new SnapshotRenderComponent(readTracked: true);
        var scheduler = new ManualRecomposerScheduler();
        using var host = new ComponentEngine(component, new FixedTextShaper(), scheduler: scheduler);
        host.Mount();

        Assert.Equal(1, host.CompositionCount);

        component.State!.Value = 7;

        Assert.True(host.HasPendingRecomposition);

        scheduler.RunFrame();

        Assert.Equal(2, host.CompositionCount);
    }

    [Fact]
    public void Peek_In_Render_Does_Not_Request_Recomposition()
    {
        var component = new SnapshotRenderComponent(readTracked: false);
        var scheduler = new ManualRecomposerScheduler();
        using var host = new ComponentEngine(component, new FixedTextShaper(), scheduler: scheduler);
        host.Mount();

        component.State!.Value = 7;

        Assert.False(host.HasPendingRecomposition);
    }

    private sealed record SnapshotRenderComponent(bool readTracked) : Element
    {
        public SnapshotState<int>? State;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            State = ctx.UseSnapshotState(0);
            var value = readTracked ? State.Value : State.Peek();
            return new TextElement { Text = value.ToString() };
        }
    }

    private sealed record SnapshotComponent : Element
    {
        public SnapshotState<int>? State;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            State = ctx.UseSnapshotState(0);
            return new TextElement { Text = State.Peek().ToString() };
        }
    }

    private sealed record CounterComponent : Element
    {
        public Action<int> Set = _ => throw new InvalidOperationException("尚未挂载");
        public int RenderCount;
        public bool WriteOnFirstRender;
        public bool AlwaysWrites;
        private bool _wrote;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            RenderCount++;
            var (value, set) = ctx.UseState(0);
            Set = set;

            if (AlwaysWrites || (WriteOnFirstRender && !_wrote))
            {
                _wrote = true;
                set(value + 1);
            }

            return new TextElement { Text = value.ToString() };
        }
    }
}
