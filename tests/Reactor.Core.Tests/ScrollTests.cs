using System;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>滚动容器的契约：视口钳制、拖动跟随、松手惯性、偏移钳制。</summary>
public sealed class ScrollTests
{
    [Fact]
    public void Measure_Clamps_Viewport_And_Computes_MaxOffset()
    {
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 300);

        node.Measure(Constraints.Tight(100, 100), new MeasureContext());

        Assert.Equal(new Size(100, 100), node.Size);
        Assert.Equal(200, state.MaxValue);
    }

    [Fact]
    public void Offset_Shifts_Content_And_Clamps()
    {
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 300);
        node.Measure(Constraints.Tight(100, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        state.ScrollTo(50);
        node.Place(Point.Zero, new PlacementContext());

        Assert.Equal(-50, node.Children[0].Position.Y);

        state.ScrollTo(10_000);
        Assert.Equal(200, state.Offset);
    }

    [Fact]
    public void Drag_Follows_Finger()
    {
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 300);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 0);
        Send(processor, node, PointerEventType.Move, new Point(10, 20), pressed: true, previousPressed: true, timestamp: 16_000_000);

        // 手指上移 30px → 内容上移，偏移 +30。
        Assert.Equal(30, state.Offset);

        Send(processor, node, PointerEventType.Release, new Point(10, 20), pressed: false, previousPressed: true, timestamp: 32_000_000);
    }

    [Fact]
    public void Drag_To_Scroll_Does_Not_Click_On_Release_But_Tap_Does()
    {
        var state = new ScrollState();
        var clicks = 0;
        var scroll = new ScrollNode(state, ScrollOrientation.Vertical);
        var content = new FixedNode(new Size(100, 300));
        content.Modifiers.Add(new Clickable(() => clicks++));
        scroll.Add(content);
        Layout(scroll);
        var processor = new PointerInputEventProcessor();

        // 纯点按：按下→松手触发点击（对照组）。
        Send(processor, scroll, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 0);
        Send(processor, scroll, PointerEventType.Release, new Point(10, 50), pressed: false, previousPressed: true, timestamp: 16_000_000);
        Assert.Equal(1, clicks);

        // 按下后拖动滚动：内容跟手滚动使指针本地坐标恒在界内，松手不得误发点击。
        Send(processor, scroll, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 32_000_000);
        Send(processor, scroll, PointerEventType.Move, new Point(10, 20), pressed: true, previousPressed: true, timestamp: 48_000_000);
        Assert.Equal(30, state.Offset);
        Send(processor, scroll, PointerEventType.Release, new Point(10, 20), pressed: false, previousPressed: true, timestamp: 64_000_000);
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void SecondaryDrag_Does_Not_Scroll()
    {
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 1000);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        void SendSecondary(PointerEventType type, Point position, bool pressed, bool previousPressed) =>
            processor.Process(node, new PointerEvent(
                type,
                new[] { new PointerInputChange(1, position, position, pressed, previousPressed) },
                PointerButtons.Secondary));

        // 右键按下并拖动：不启动滚动拖拽（仅菜单唤起归 ContextMenu 一类处理器）。
        SendSecondary(PointerEventType.Press, new Point(10, 50), false, false);
        SendSecondary(PointerEventType.Move, new Point(10, 20), false, true);
        Assert.Equal(0, state.Offset);

        // 对照：主键拖动仍滚动。
        Send(processor, node, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 32_000_000);
        Send(processor, node, PointerEventType.Move, new Point(10, 20), pressed: true, previousPressed: true, timestamp: 48_000_000);
        Assert.Equal(30, state.Offset);
    }

    [Fact]
    public async Task Fling_Settles_After_Release_With_Velocity()
    {
        var clock = new ManualFrameClock();
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 1000, clock);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 0);
        Send(processor, node, PointerEventType.Move, new Point(10, 40), pressed: true, previousPressed: true, timestamp: 16_000_000);
        Send(processor, node, PointerEventType.Move, new Point(10, 30), pressed: true, previousPressed: true, timestamp: 32_000_000);
        Send(processor, node, PointerEventType.Release, new Point(10, 30), pressed: false, previousPressed: true, timestamp: 32_000_000);

        var afterDrag = state.Offset;
        Assert.True(afterDrag > 0);

        for (var i = 0; i < 30 && state.IsScrollInProgress; i++)
        {
            clock.Advance(100_000_000);
            await Task.Delay(5);
        }

        Assert.False(state.IsScrollInProgress);
        Assert.True(state.Offset > afterDrag, $"惯性应继续前进：{afterDrag} -> {state.Offset}");
        Assert.True(state.Offset <= state.MaxValue);
    }

    [Fact]
    public async Task Release_After_Holding_Still_Does_Not_Fling()
    {
        // 复现：快速拖动后按住不动 300ms 再松手——不应拿停留前的速度播一段减速动画
        //（Compose VelocityTracker：松手帧与上一帧间隔 >40ms 即断点，样本不足 2 帧速度归零）。
        var clock = new ManualFrameClock();
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 1000, clock);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 0);
        Send(processor, node, PointerEventType.Move, new Point(10, 40), pressed: true, previousPressed: true, timestamp: 16_000_000);
        Send(processor, node, PointerEventType.Move, new Point(10, 30), pressed: true, previousPressed: true, timestamp: 32_000_000);
        Assert.Equal(20, state.Offset);

        Send(processor, node, PointerEventType.Release, new Point(10, 30), pressed: false, previousPressed: true, timestamp: 332_000_000);

        Assert.False(state.IsScrollInProgress);

        for (var i = 0; i < 10; i++)
        {
            clock.Advance(100_000_000);
            await Task.Delay(5);
        }

        Assert.Equal(20, state.Offset);
        Assert.False(state.IsScrollInProgress);
    }

    [Fact]
    public async Task Mouse_Wheel_Notch_Responds_Immediately_And_Settles()
    {
        var clock = new ManualFrameClock();
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 300, clock);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        // 滚轮下滚一格（Delta.Y = -1）：先即时落一截（消除迟钝感），剩余由衰减速度续行到 64px。
        var change = SendWheel(processor, node, new Point(10, 50), new Point(0, -1));

        Assert.True(change.IsConsumed);
        Assert.True(state.Offset > 10, $"首格应立即响应，实际偏移 {state.Offset}");

        await AdvanceUntilSettled(clock, state);

        Assert.True(Math.Abs(state.Offset - 64) < 1.5f, $"落点应约 64，实际 {state.Offset}");
    }

    [Fact]
    public async Task Mouse_Wheel_Rapid_Notches_Accumulate_Velocity()
    {
        var clock = new ManualFrameClock();
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 300, clock);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        SendWheel(processor, node, new Point(10, 50), new Point(0, -1));
        SendWheel(processor, node, new Point(10, 50), new Point(0, -1));

        await AdvanceUntilSettled(clock, state);

        Assert.True(Math.Abs(state.Offset - 128) < 1.5f, $"两格应约 128，实际 {state.Offset}");
    }

    [Fact]
    public void Mouse_Wheel_At_Top_No_Bounce_Not_Consumed()
    {
        // 默认带回弹效果时，鼠标整数格到顶也不回弹、不消费（只有触控板分数/拖动才回弹）。
        var clock = new ManualFrameClock();
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 300, clock);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        var change = SendWheel(processor, node, new Point(10, 50), new Point(0, 1));

        Assert.False(change.IsConsumed);
        Assert.Equal(0, state.Offset);
    }

    [Fact]
    public async Task Continuous_Mouse_Wheel_Moves_Monotonically_And_Settles()
    {
        var clock = new ManualFrameClock();
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 1000, clock);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        var last = state.Offset;
        for (var k = 0; k < 4; k++)
        {
            SendWheel(processor, node, new Point(10, 50), new Point(0, -1));
            clock.Advance(33_000_000);
            await Task.Delay(2);
            Assert.True(state.Offset >= last, $"连续滚轮应单调前进：{last} -> {state.Offset}");
            last = state.Offset;
        }

        await AdvanceUntilSettled(clock, state);

        Assert.True(Math.Abs(state.Offset - 256) < 2f, $"四格应约 256，实际 {state.Offset}");
    }

    [Fact]
    public void Fractional_Wheel_Applies_Immediately_Without_Animation()
    {
        // Avalonia 把触控板报成 Mouse、增量为分数：不播动画，半格立刻落 32px。
        var clock = new ManualFrameClock();
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 300, clock);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        var change = SendWheel(processor, node, new Point(10, 50), new Point(0, -0.5));

        Assert.True(change.IsConsumed);
        Assert.Equal(32, state.Offset);
        Assert.False(state.IsScrollInProgress);
    }

    [Fact]
    public void Mouse_Wheel_Up_At_Top_Is_Not_Consumed_With_OverscrollDisabled()
    {
        var clock = new ManualFrameClock();
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 300, clock, IOverscrollEffect.None);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        var change = SendWheel(processor, node, new Point(10, 50), new Point(0, 1));

        Assert.False(change.IsConsumed);
        Assert.Equal(0, state.Offset);
    }

    /// <summary>越界发光渐变方向：发光最强色必须贴越界边沿（底边向下溢出时在带底边）、向内容侧淡出。
    /// 回归：底/右侧两支色标顺序曾写反，边缘为透明、带顶为最强（画反）。</summary>
    [Fact]
    public void OverscrollGlow_Gradient_StrongestAtOverscrollEdge()
    {
        var clock = new ManualFrameClock();
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 300, clock);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        LinearGradientBrush GlowAt(double expectedRectY)
        {
            var list = new DrawList();
            node.Draw(list, new DrawContext());
            var op = list.Ops.OfType<FillRoundedRectOp>()
                .Single(o => o.Fill is LinearGradientBrush && Math.Abs(o.Rect.Y - expectedRectY) < 0.5);
            return (LinearGradientBrush)op.Fill!;
        }

        // 顶部越界（负）：上滚饱和后，顶边带最强色在带顶（渐变起点）。
        for (var i = 0; i < 30; i++)
            SendWheel(processor, node, new Point(10, 50), new Point(0, 0.1));
        Assert.True(Display(node) < 0, $"顶部应饱和负越界，实际 {Display(node)}");
        var topGlow = GlowAt(0);
        Assert.True(topGlow.Colors[0].A > 0 && topGlow.Colors[^1].A == 0,
            $"顶边渐变应自边缘最强向内淡出：colors alpha=[{topGlow.Colors[0].A}..{topGlow.Colors[^1].A}] start={topGlow.Start} end={topGlow.End}");
        Assert.True(topGlow.Start.Y < topGlow.End.Y, $"顶边渐变起点应在顶边：start={topGlow.Start} end={topGlow.End}");

        // 底部越界（正）：下滚到底再饱和，底边带最强色必须在带底边（渐变起点在下）。
        for (var i = 0; i < 60; i++)
            SendWheel(processor, node, new Point(10, 50), new Point(0, -0.1));
        Assert.True(Display(node) > 0, $"底部应饱和正越界，实际 {Display(node)}");
        var bottomGlow = GlowAt(76);
        Assert.True(bottomGlow.Colors[0].A > 0 && bottomGlow.Colors[^1].A == 0,
            $"底边渐变应自底边最强向内淡出：colors alpha=[{bottomGlow.Colors[0].A}..{bottomGlow.Colors[^1].A}] start={bottomGlow.Start} end={bottomGlow.End}");
        Assert.True(bottomGlow.Start.Y > bottomGlow.End.Y, $"底边渐变起点应在底边：start={bottomGlow.Start} end={bottomGlow.End}");
    }

    [Fact]
    public async Task Drag_Overscroll_Resists_And_Springs_Back_On_Release()
    {
        var clock = new ManualFrameClock();
        var state = new ScrollState();
        var effect = new SpringOverscrollEffect();
        var node = BuildScrollNode(state, contentHeight: 300, clock, effect);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        // 顶端继续向下拉 30px：逻辑滚不动（不消费留给 Final），Final 趟吃成回弹，展示 = -Resist(30, 视口100)
        // （逻辑偏移恒 0，越界深度在效果量里，展示 = 逻辑位 + 越界量）。
        Send(processor, node, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 0);
        Send(processor, node, PointerEventType.Move, new Point(10, 80), pressed: true, previousPressed: true, timestamp: 16_000_000, previousPosition: new Point(10, 50));

        var expected = effect.Resist(30, 100);
        Assert.True(Math.Abs(Display(node) + expected) < 0.5f, $"越界展示应为 {-expected}，实际 {Display(node)}");
        Assert.Equal(0, state.Offset);

        Send(processor, node, PointerEventType.Release, new Point(10, 80), pressed: false, previousPressed: true, timestamp: 32_000_000);

        for (var i = 0; i < 100 && (state.IsScrollInProgress || Display(node) != 0f); i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(5);
        }

        Assert.Equal(0, Display(node));
        Assert.False(state.IsScrollInProgress);
    }

    [Fact]
    public void Wheel_Into_Top_Bounce_Repeatedly_Then_Reverse_Responds_Immediately()
    {
        var clock = new ManualFrameClock();
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 300, clock);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        // 持续向上滚入顶部回弹（分数小步）：展示饱和在渐近线附近（约 -48），原始量不许无限累积。
        for (var i = 0; i < 30; i++)
            SendWheel(processor, node, new Point(10, 50), new Point(0, 0.1));

        var saturated = Display(node);
        Assert.True(saturated < 0 && saturated > -60, $"应饱和在渐近线附近，实际 {saturated}");

        // 反向滚一格（6.4px）：展示应立即回弹（释放行程有界，第一格就动）。
        SendWheel(processor, node, new Point(10, 50), new Point(0, -0.1));

        Assert.True(Display(node) > saturated, $"反向第一格应立即响应：{saturated} -> {Display(node)}");
    }

    [Fact]
    public async Task Wheel_Overscroll_Returns_When_Idle()
    {
        var clock = new ManualFrameClock();
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 300, clock);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        var change = SendWheel(processor, node, new Point(10, 50), new Point(0, 0.5));

        Assert.True(change.IsConsumed);
        Assert.True(Display(node) < 0, $"顶端上滚应吃出负越界，实际展示 {Display(node)}");

        for (var i = 0; i < 100 && Display(node) != 0f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(5);
        }

        Assert.Equal(0, Display(node));
    }

    [Fact]
    public async Task Nested_Wheel_At_Inner_Limit_Falls_Through_To_Outer()
    {
        var clock = new ManualFrameClock();
        var innerState = new ScrollState();
        var inner = new ScrollNode(innerState, ScrollOrientation.Vertical, clock);
        inner.Add(new FixedNode(new Size(100, 300)));
        var wrapper = new ContainerNode(new FixedSize(100, 150, new ColumnLayout()));
        wrapper.Add(inner);

        var outerState = new ScrollState();
        var outer = new ScrollNode(outerState, ScrollOrientation.Vertical, clock);
        outer.Add(wrapper);
        outer.Measure(Constraints.Tight(100, 100), new MeasureContext());
        outer.Place(Point.Zero, new PlacementContext());

        innerState.ScrollTo(innerState.MaxValue);
        var processor = new PointerInputEventProcessor();

        var change = SendWheel(processor, outer, new Point(10, 50), new Point(0, -1));

        await AdvanceUntilSettled(clock, outerState);

        Assert.Equal(innerState.MaxValue, innerState.Offset);
        Assert.True(Math.Abs(outerState.Offset - outerState.MaxValue) < 1.5f, $"外层应落到顶，实际 {outerState.Offset} vs Max {outerState.MaxValue}");
        Assert.True(change.IsConsumed);
    }

    [Fact]
    public async Task Horizontal_Wheel_Consumes_X_Not_Y()
    {
        var clock = new ManualFrameClock();
        var state = new ScrollState();
        var node = new ScrollNode(state, ScrollOrientation.Horizontal, clock);
        node.Add(new FixedNode(new Size(300, 100)));
        node.Measure(Constraints.Tight(100, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        var processor = new PointerInputEventProcessor();

        var vertical = SendWheel(processor, node, new Point(50, 10), new Point(0, -1));
        Assert.False(vertical.IsConsumed);
        Assert.Equal(0, state.Offset);

        var horizontal = SendWheel(processor, node, new Point(50, 10), new Point(-1, 0));
        Assert.True(horizontal.IsConsumed);

        await AdvanceUntilSettled(clock, state);
        Assert.True(Math.Abs(state.Offset - 64) < 1.5f, $"横向一格应约 64，实际 {state.Offset}");
    }

    static async Task AdvanceUntilSettled(ManualFrameClock clock, ScrollState state)
    {
        for (var i = 0; i < 40 && state.IsScrollInProgress; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(5);
        }
    }

    static PointerInputChange SendWheel(
        PointerInputEventProcessor processor,
        Node root,
        Point position,
        Point delta)
    {
        var change = new PointerInputChange(
            7,
            position,
            position,
            pressed: false,
            previousPressed: false,
            scrollDelta: delta);
        processor.Process(
            root,
            new PointerEvent(PointerEventType.Scroll, new[] { change }));
        return change;
    }

    [Fact]
    public void Nested_Drag_Scrolls_Inner_Only()
    {
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        var outer = BuildNested(outerState, innerState);
        var processor = new PointerInputEventProcessor();

        Send(processor, outer, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 0);
        Send(processor, outer, PointerEventType.Move, new Point(10, 20), pressed: true, previousPressed: true, timestamp: 16_000_000);

        // 内层先行且消费：外层只保持跟踪，不跟着滚。
        Assert.Equal(30, innerState.Offset);
        Assert.Equal(0, outerState.Offset);

        Send(processor, outer, PointerEventType.Release, new Point(10, 20), pressed: false, previousPressed: true, timestamp: 32_000_000);
    }

    [Fact]
    public void Nested_Drag_Hands_Off_To_Outer_At_Inner_Limit()
    {
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        var outer = BuildNested(outerState, innerState);
        innerState.ScrollTo(innerState.MaxValue);
        var processor = new PointerInputEventProcessor();

        Send(processor, outer, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 0);
        Send(processor, outer, PointerEventType.Move, new Point(10, 20), pressed: true, previousPressed: true, timestamp: 16_000_000);

        // 内层已到顶滚不动：不消费，外层在同一趟接住继续滚 30。
        Assert.Equal(innerState.MaxValue, innerState.Offset);
        Assert.Equal(30, outerState.Offset);

        Send(processor, outer, PointerEventType.Move, new Point(10, 0), pressed: true, previousPressed: true, timestamp: 32_000_000);
        Assert.Equal(50, outerState.Offset);

        Send(processor, outer, PointerEventType.Release, new Point(10, 0), pressed: false, previousPressed: true, timestamp: 48_000_000);
    }

    [Fact]
    public void Nested_Wheel_Falls_To_Outer_Partially_Then_Bounces_At_Outer_Limit()
    {
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        var outer = BuildNested(outerState, innerState);
        innerState.ScrollTo(innerState.MaxValue);
        var processor = new PointerInputEventProcessor();

        // 分数增量直通：内层到顶不消费，外层吃 32；再滚一格外层到顶（50）。
        var first = SendWheel(processor, outer, new Point(10, 50), new Point(0, -0.5));
        Assert.True(first.IsConsumed);
        Assert.Equal(32, outerState.Offset);

        var second = SendWheel(processor, outer, new Point(10, 50), new Point(0, -0.5));
        Assert.True(second.IsConsumed);
        Assert.Equal(outerState.MaxValue, outerState.Offset);

        // 两层都到顶：回弹归链顶（外层），内层不显示回弹。
        var inner = InnerOf(outer);
        var third = SendWheel(processor, outer, new Point(10, 50), new Point(0, -0.5));
        Assert.True(third.IsConsumed);
        Assert.True(Display(outer) > outerState.MaxValue, $"外层应越界回弹，实际展示 {Display(outer)} vs Max {outerState.MaxValue}");
        Assert.Equal(innerState.MaxValue, Display(inner));
        Assert.Equal(outerState.MaxValue, outerState.Offset);

        // 反向滚一格：先释放外层回弹存量（无论持有在哪一级），余量再逻辑滚动入内。
        var fourth = SendWheel(processor, outer, new Point(10, 50), new Point(0, 0.5));
        Assert.True(fourth.IsConsumed);
        Assert.Equal(outerState.MaxValue, Display(outer));
        Assert.True(
            Display(inner) < innerState.MaxValue && Display(inner) > innerState.MaxValue - 16,
            $"反向一格应释放回弹并略入内，实际展示 {Display(inner)} vs Max {innerState.MaxValue}");
    }

    /// <summary>
    /// 嵌套拖动行程比（用户复现）：拖拽不可滚内层（到界）上移，外层行程必须等于拖拽行程。
    /// 根因：追踪器用本地坐标算增量——外层滚动后内层节点根坐标位移，手指本地坐标不变，
    /// 隔一格增量被吞（行程减半）。修复：轴向位置改用根坐标（本地往返常量偏移作差抵消）。
    /// Core 夹具两帧间不自动布局，须手动重新 Place 模拟帧间重排（内层节点位置漂移）才复现。
    /// </summary>
    [Fact]
    public void Nested_Drag_OuterTravel_Equals_DragTravel_AcrossFrames()
    {
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        // 外层内容加高（可滚 200）：内层视口随之 300、内容 300 → 内层不可滚（MaxValue=0），即用户场景。
        var outer = BuildNested(outerState, innerState, outerContentHeight: 300);
        var processor = new PointerInputEventProcessor();

        Send(processor, outer, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 0);

        // 每步上拖 20px，步间重新 Place（模拟真实宿主帧间布局：外层偏移已生效、内层节点上移）。
        for (var k = 1; k <= 5; k++)
        {
            Send(processor, outer, PointerEventType.Move, new Point(10, 50 - 20 * k), pressed: true, previousPressed: true, timestamp: 16_000_000L * k);
            outer.Place(Point.Zero, new PlacementContext());
        }

        Assert.Equal(100, outerState.Offset);
        Assert.Equal(innerState.MaxValue, innerState.Offset);

        Send(processor, outer, PointerEventType.Release, new Point(10, -50), pressed: false, previousPressed: true, timestamp: 96_000_000);
    }

    /// <summary>
    /// 鼠标整数格嵌套（用户复现）：滚轮把内层滚到尽头、等速度动画播完停稳后，再滚一格必须由外层接住。
    /// 触控板分数路径有 Nested_Wheel_Falls_To_Outer_* 覆盖，但整数格的速度脉冲路径（触底清速度、下一格返回
    /// false 留外层）此前无嵌套到底停稳的组合断言——停稳瞬间残留的越界存量/速度状态都可能把下一格吞掉。
    /// </summary>
    [Fact]
    public async Task Nested_MouseWheel_AtInnerLimit_AfterSettle_OuterScrolls()
    {
        var clock = new ManualFrameClock();
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        var outer = BuildNested(outerState, innerState, clock);
        var processor = new PointerInputEventProcessor();

        // 整数格连滚把内层推到尽头（内层可滚 150；每格名义 64，速度脉冲叠加）。
        for (var k = 0; k < 5; k++)
        {
            SendWheel(processor, outer, new Point(10, 50), new Point(0, -1));
            clock.Advance(33_000_000);
            await Task.Delay(2);
        }

        // 等动画播完：无论状态如何标志，推进足够帧时让速度回路与回弹弹簧都收尾。
        for (var i = 0; i < 60; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(5);
            if (!innerState.IsScrollInProgress && !outerState.IsScrollInProgress)
                break;
        }

        Assert.True(Math.Abs(innerState.Offset - innerState.MaxValue) < 1,
            $"内层应停稳在尽头：off={innerState.Offset} max={innerState.MaxValue} 外层off={outerState.Offset}");
        var outerBefore = outerState.Offset;

        // 停稳后再滚一格：内层到界不消费，外层必须接住（立即截断 + 后续速度续行）。
        var change = SendWheel(processor, outer, new Point(10, 50), new Point(0, -1));
        for (var i = 0; i < 60 && outerState.IsScrollInProgress; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(5);
        }

        Assert.True(outerState.Offset > outerBefore,
            $"停稳后再滚一格外层应滚动：before={outerBefore} after={outerState.Offset} consumed={change.IsConsumed} 内层off={innerState.Offset}");
    }

    /// <summary>向上对称用例：内层停稳在顶（offset=0）后继续向上滚，外层必须接住上滚（偏移减小）。
    /// 与向下用例同源怀疑面（速度尾步清零/越界存量残留），方向相反单独锁定。</summary>
    [Fact]
    public async Task Nested_MouseWheel_AtInnerTop_AfterSettle_OuterScrollsUp()
    {
        var clock = new ManualFrameClock();
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        var outer = BuildNested(outerState, innerState, clock);
        var processor = new PointerInputEventProcessor();

        // 外层先滚下去 30（内层仍停在顶）。
        outerState.ScrollTo(30);

        // 内层向下两格再向上滚回顶（整数格速度脉冲），等动画播完。
        for (var k = 0; k < 2; k++)
        {
            SendWheel(processor, outer, new Point(10, 50), new Point(0, -1));
            clock.Advance(33_000_000);
            await Task.Delay(2);
        }

        for (var k = 0; k < 4; k++)
        {
            SendWheel(processor, outer, new Point(10, 50), new Point(0, 1));
            clock.Advance(33_000_000);
            await Task.Delay(2);
        }

        for (var i = 0; i < 60; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(5);
            if (!innerState.IsScrollInProgress && !outerState.IsScrollInProgress)
                break;
        }

        Assert.True(innerState.Offset < 1,
            $"内层应停稳在顶：off={innerState.Offset} 外层off={outerState.Offset}");
        var outerBefore = outerState.Offset;

        var change = SendWheel(processor, outer, new Point(10, 50), new Point(0, 1));
        for (var i = 0; i < 60 && outerState.IsScrollInProgress; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(5);
        }

        Assert.True(outerState.Offset < outerBefore,
            $"停稳后继续向上外层应上滚：before={outerBefore} after={outerState.Offset} consumed={change.IsConsumed} 内层off={innerState.Offset}");
    }

    [Fact]
    public void Ancestor_Connection_PreScroll_Consumes_Before_Inner_Scrolls()
    {
        // 祖先链前置派发（M67）：外层连接先行消费 10px（内层尚未滚动时回调），内层只滚剩余 20。
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        var outerConnection = new RecordingConnection();
        var offsetAtPre = -1f;
        outerConnection.PreScroll = (available, _) =>
        {
            offsetAtPre = innerState.Offset;
            return Math.Min(available, 10f);
        };
        var outer = BuildNested(outerState, innerState, outerConnection: outerConnection);
        var processor = new PointerInputEventProcessor();

        Send(processor, outer, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 0);
        Send(processor, outer, PointerEventType.Move, new Point(10, 20), pressed: true, previousPressed: true, timestamp: 16_000_000);

        Assert.Equal(0, offsetAtPre);
        Assert.Equal(20, innerState.Offset);
        Assert.Equal(0, outerState.Offset);
        Assert.Equal(new[] { (30f, NestedScrollSource.UserInput) }, outerConnection.PreScrollCalls);

        Send(processor, outer, PointerEventType.Release, new Point(10, 20), pressed: false, previousPressed: true, timestamp: 32_000_000);
    }

    [Fact]
    public void Nested_Drag_Partial_Hands_Off_Same_Move()
    {
        // 内层部分消费触顶后，剩余量在同一次移动内由链式后置派发交给外层（不再等下一次移动事件）。
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        var outer = BuildNested(outerState, innerState);
        innerState.ScrollTo(140);
        var processor = new PointerInputEventProcessor();

        Send(processor, outer, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 0);
        Send(processor, outer, PointerEventType.Move, new Point(10, 20), pressed: true, previousPressed: true, timestamp: 16_000_000);

        Assert.Equal(innerState.MaxValue, innerState.Offset);
        Assert.Equal(20, outerState.Offset);

        Send(processor, outer, PointerEventType.Release, new Point(10, 20), pressed: false, previousPressed: true, timestamp: 32_000_000);
    }

    [Fact]
    public void BringIntoView_Bypasses_Connection()
    {
        // 程序化定位走纯逻辑滚动（M67）：连接全吃前置也不拦截，偏移照常滚到位。
        var connection = new RecordingConnection
        {
            PreScroll = (available, _) => available,
        };
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 1000, nestedScrollConnection: connection);
        Layout(node);

        var scrolled = node.Behavior.BringIntoView(new Rect(0, 300, 100, 50));

        Assert.True(scrolled > 0);
        Assert.Equal(250, state.Offset);
        Assert.Empty(connection.PreScrollCalls);
    }

    [Fact]
    public async Task Nested_Fling_Chains_Remainder_To_Outer()
    {
        var clock = new ManualFrameClock();
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        var outer = BuildNested(outerState, innerState, clock);
        innerState.ScrollTo(140);
        var processor = new PointerInputEventProcessor();

        // 内层接近边界时快速上甩：内层飞到顶（150）停下，剩余速度链给外层继续飞到顶（50）。
        Send(processor, outer, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 0);
        Send(processor, outer, PointerEventType.Move, new Point(10, 30), pressed: true, previousPressed: true, timestamp: 16_000_000, previousPosition: new Point(10, 50));
        Send(processor, outer, PointerEventType.Move, new Point(10, 10), pressed: true, previousPressed: true, timestamp: 32_000_000, previousPosition: new Point(10, 30));
        Send(processor, outer, PointerEventType.Release, new Point(10, 10), pressed: false, previousPressed: true, timestamp: 48_000_000, previousPosition: new Point(10, 30));

        for (var i = 0; i < 100 && (innerState.IsScrollInProgress || outerState.IsScrollInProgress); i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(5);
        }

        Assert.Equal(innerState.MaxValue, innerState.Offset);
        Assert.Equal(outerState.MaxValue, outerState.Offset);
    }

    [Fact]
    public void Nested_Press_Cancels_Ancestor_Fling()
    {
        var clock = new ManualFrameClock();
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        var outer = BuildNested(outerState, innerState, clock);
        var processor = new PointerInputEventProcessor();

        outer.Behavior.BeginFling(2000);
        Assert.True(outerState.IsScrollInProgress);

        // 在内层按下：祖先飞行立即停（手指接管后祖先不许在其下方滑动）。
        Send(processor, outer, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 0);

        Assert.False(outerState.IsScrollInProgress);
    }

    [Fact]
    public async Task Nested_Drag_At_Inner_Top_Bounces_Outer_Not_Inner()
    {
        var clock = new ManualFrameClock();
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        var outer = BuildNested(outerState, innerState, clock);
        var inner = InnerOf(outer);
        var processor = new PointerInputEventProcessor();

        // 两层都在顶界继续下拉 30px：回弹归链顶（外层），内层不拉伸。
        Send(processor, outer, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 0);
        Send(processor, outer, PointerEventType.Move, new Point(10, 80), pressed: true, previousPressed: true, timestamp: 16_000_000, previousPosition: new Point(10, 50));

        Assert.True(Display(outer) < 0, $"外层应回弹（负展示偏移），实际 {Display(outer)}");
        Assert.Equal(0, Display(inner));
        Assert.Equal(0, outerState.Offset);

        // 继续下拉 20px：只有外层回弹继续累积（全链只有一个回弹），内层不动。
        var afterFirst = Display(outer);
        Send(processor, outer, PointerEventType.Move, new Point(10, 100), pressed: true, previousPressed: true, timestamp: 32_000_000, previousPosition: new Point(10, 80));
        Assert.True(Display(outer) < afterFirst, $"续拉外层应更深：{afterFirst} -> {Display(outer)}");
        Assert.Equal(0, Display(inner));
        Assert.Equal(0, outerState.Offset);

        // 松手回弹后滚轮向下应立即响应（原始量只记逻辑位，不留幻影死区）。
        Send(processor, outer, PointerEventType.Release, new Point(10, 100), pressed: false, previousPressed: true, timestamp: 48_000_000, previousPosition: new Point(10, 80));

        for (var i = 0; i < 100 && (innerState.IsScrollInProgress || Display(outer) != 0f); i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(0, Display(outer));
        Assert.Equal(0, Display(inner));

        var wheel = SendWheel(processor, outer, new Point(10, 50), new Point(0, -0.5));
        Assert.True(wheel.IsConsumed);
        Assert.Equal(32, innerState.Offset);
    }

    /// <summary>用户场景级联结算：内层先到头、外层还能滚时外层继续滚且内层不回弹；
    /// 外层也到头后只有外层回弹且续拉只加深外层；反向拖先释放外层回弹再入内滚动。</summary>
    [Fact]
    public void Nested_Drag_Cascade_InnerLimitOuterScrollsThenOuterBounces()
    {
        var clock = new ManualFrameClock();
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        var outer = BuildNested(outerState, innerState, clock);
        var inner = InnerOf(outer);
        innerState.ScrollTo(innerState.MaxValue);
        var processor = new PointerInputEventProcessor();

        Send(processor, outer, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 0);

        // 内层已到头、外层尚有 50px 余量：上拉 30 → 外层滚 30，内层展示纹丝不动（零回弹）。
        Send(processor, outer, PointerEventType.Move, new Point(10, 20), pressed: true, previousPressed: true, timestamp: 16_000_000, previousPosition: new Point(10, 50));
        Assert.Equal(30, outerState.Offset);
        Assert.Equal(innerState.MaxValue, Display(inner));

        // 再上拉 30：外层滚满剩余 20 到头（本步不回弹，下一增量才回弹）。
        Send(processor, outer, PointerEventType.Move, new Point(10, -10), pressed: true, previousPressed: true, timestamp: 32_000_000, previousPosition: new Point(10, 20));
        Assert.Equal(outerState.MaxValue, outerState.Offset);
        Assert.Equal(innerState.MaxValue, Display(inner));

        // 再上拉 30：两层都到头 → 只有外层回弹。
        Send(processor, outer, PointerEventType.Move, new Point(10, -40), pressed: true, previousPressed: true, timestamp: 48_000_000, previousPosition: new Point(10, -10));
        Assert.True(Display(outer) > outerState.MaxValue, $"外层应回弹，实际 {Display(outer)}");
        Assert.Equal(innerState.MaxValue, Display(inner));

        // 继续上拉 20：回弹只在外层加深，内层仍不回弹（无双层拉伸）。
        var afterFirst = Display(outer);
        Send(processor, outer, PointerEventType.Move, new Point(10, -60), pressed: true, previousPressed: true, timestamp: 64_000_000, previousPosition: new Point(10, -40));
        Assert.True(Display(outer) > afterFirst, $"续拉外层应更深：{afterFirst} -> {Display(outer)}");
        Assert.Equal(innerState.MaxValue, Display(inner));

        // 反向（下拉）30：先释放外层回弹存量，余量再逻辑滚动入内（内层离开底界）。
        Send(processor, outer, PointerEventType.Move, new Point(10, -30), pressed: true, previousPressed: true, timestamp: 80_000_000, previousPosition: new Point(10, -60));
        Assert.Equal(outerState.MaxValue, Display(outer));
        Assert.True(
            Display(inner) < innerState.MaxValue && Display(inner) > innerState.MaxValue - 30,
            $"反向应释放回弹并略入内，实际内层展示 {Display(inner)} vs Max {innerState.MaxValue}");

        Send(processor, outer, PointerEventType.Cancel, new Point(10, -30), pressed: false, previousPressed: true, timestamp: 96_000_000);
    }

    /// <summary>内层持有回弹存量（历史/迁移态）时同向拖动不再喂养内层回弹：
    /// 剩余量外传给可滚的外层，本级存量交还弹簧收回。</summary>
    [Fact]
    public async Task Nested_Drag_InnerHeldBounce_NotFed_OuterScrolls()
    {
        var clock = new ManualFrameClock();
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        var outer = BuildNested(outerState, innerState, clock);
        var inner = InnerOf(outer);
        innerState.ScrollTo(innerState.MaxValue);
        inner.Behavior.OverscrollEffect.SetOverscroll(20f);
        var processor = new PointerInputEventProcessor();

        Send(processor, outer, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 0);
        Send(processor, outer, PointerEventType.Move, new Point(10, 40), pressed: true, previousPressed: true, timestamp: 16_000_000, previousPosition: new Point(10, 50));

        // 同向 10px：外层逻辑滚动接住（不是继续加深内层回弹），内层逻辑位仍在底界。
        Assert.Equal(10, outerState.Offset);
        Assert.Equal(innerState.MaxValue, innerState.Offset);

        Send(processor, outer, PointerEventType.Cancel, new Point(10, 40), pressed: false, previousPressed: true, timestamp: 32_000_000);

        // 内层存量回弹被交还弹簧收回（推进时钟后展示回到逻辑底界，无残留）。
        for (var i = 0; i < 100 && Display(inner) != innerState.MaxValue; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(innerState.MaxValue, Display(inner));
        Assert.Equal(10, outerState.Offset);
    }

    [Fact]
    public void Nested_TouchpadWheel_At_Inner_Top_Bounces_Outer_Not_Inner()
    {
        var clock = new ManualFrameClock();
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        var outer = BuildNested(outerState, innerState, clock);
        var processor = new PointerInputEventProcessor();

        var change = SendWheel(processor, outer, new Point(10, 50), new Point(0, 0.5));

        Assert.True(change.IsConsumed);
        Assert.True(Display(outer) < 0, $"外层应回弹（负展示偏移），实际 {Display(outer)}");
        Assert.Equal(0, Display(InnerOf(outer)));
        Assert.Equal(0, outerState.Offset);
    }

    /// <summary>PopupNode 夹在外层与内层之间的嵌套夹具（居中摆放使内层落在 wrapper 原点，与 BuildNested 同几何）。</summary>
    static ScrollNode BuildPopupNested(ScrollState outerState, ScrollState innerState)
    {
        var inner = new ScrollNode(innerState);
        inner.Add(new FixedNode(new Size(100, 300)));
        var popup = new PopupNode { PlacementMode = FlyoutPlacementMode.Center };
        popup.Add(inner);
        var wrapper = new ContainerNode(new FixedSize(100, 150, new ColumnLayout()));
        wrapper.Add(popup);
        var outer = new ScrollNode(outerState);
        outer.Add(wrapper);
        outer.Measure(Constraints.Tight(100, 100), new MeasureContext());
        outer.Place(Point.Zero, new PlacementContext());
        return inner;
    }

    [Fact]
    public void Popup_Drag_At_Inner_Limit_Bounces_Inside_Not_Outer_Page()
    {
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        var inner = BuildPopupNested(outerState, innerState);
        var outer = (ScrollNode)inner.Parent!.Parent!.Parent!;
        outerState.ScrollTo(25f);
        outer.Place(Point.Zero, new PlacementContext());
        var processor = new PointerInputEventProcessor();

        // 内层在顶界向下拉（拖动增量向下）：剩余量在本窗结回弹，不穿透宿主页面（外层偏移不变）。
        Send(processor, outer, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 0);
        Send(processor, outer, PointerEventType.Move, new Point(10, 80), pressed: true, previousPressed: true, timestamp: 16_000_000, previousPosition: new Point(10, 50));

        Assert.Equal(25, outerState.Offset);
        Assert.True(Display(inner) < 0, $"弹窗内层应回弹（负展示偏移），实际 {Display(inner)}");
    }

    [Fact]
    public void Popup_Wheel_At_Inner_Limit_Does_Not_Fall_Through_To_Page()
    {
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        var inner = BuildPopupNested(outerState, innerState);
        var outer = (ScrollNode)inner.Parent!.Parent!.Parent!;
        outerState.ScrollTo(25f);
        outer.Place(Point.Zero, new PlacementContext());
        innerState.ScrollTo(innerState.MaxValue);
        var processor = new PointerInputEventProcessor();

        // 内层已在底界再滚一格向下：弹窗内到界即止，外层偏移保持 25（对比外部嵌套的落穿行为）。
        var change = SendWheel(processor, outer, new Point(10, 50), new Point(0, -1));

        Assert.Equal(25, outerState.Offset);
        Assert.True(change.IsConsumed);
    }

    [Fact]
    public void NestedConnection_PreScroll_Consumes_All_Blocks_Drag()
    {
        var connection = new RecordingConnection
        {
            PreScroll = (available, _) => available,
        };
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 1000, nestedScrollConnection: connection);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 0);
        Send(processor, node, PointerEventType.Move, new Point(10, 20), pressed: true, previousPressed: true, timestamp: 16_000_000, previousPosition: new Point(10, 50));

        Assert.Equal(0, state.Offset);
        Assert.Equal(new[] { (30f, NestedScrollSource.UserInput) }, connection.PreScrollCalls);
        Assert.Empty(connection.PostScrollCalls);
    }

    [Fact]
    public async Task NestedConnection_PreScroll_Blocks_Integer_Wheel()
    {
        // 整数格滚轮的速度脉冲路径此前直调 PerformLogical、完全绕过连接（拦截无效）——现统一经 DispatchRawDelta。
        var connection = new RecordingConnection
        {
            PreScroll = (available, _) => available,
        };
        var clock = new ManualFrameClock();
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 1000, clock, nestedScrollConnection: connection);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        var change = SendWheel(processor, node, new Point(10, 50), new Point(0, -1));

        // 即时一截被连接全吃：偏移不动、事件已消费（外层不接管）。
        Assert.Equal(0, state.Offset);
        Assert.True(change.IsConsumed);
        Assert.NotEmpty(connection.PreScrollCalls);
        Assert.All(connection.PreScrollCalls, call => Assert.Equal(NestedScrollSource.Wheel, call.Source));

        // 速度续行同样逐帧经连接：推进时钟后偏移仍为 0。
        for (var i = 0; i < 10; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(1);
        }

        Assert.Equal(0, state.Offset);
    }

    [Fact]
    public void NestedConnection_PostScroll_Consumes_Leftover_Prevents_Bounce()
    {
        var connection = new RecordingConnection
        {
            PostScroll = (_, available, _) => available,
        };
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 1000, nestedScrollConnection: connection);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        // 顶端继续下拉：逻辑滚动 0、后置吃下全部剩余 → 事件已消费，Final 不再回弹。
        Send(processor, node, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 0);
        Send(processor, node, PointerEventType.Move, new Point(10, 80), pressed: true, previousPressed: true, timestamp: 16_000_000, previousPosition: new Point(10, 50));

        Assert.Equal(0, Display(node));
        Assert.Equal(new[] { (0f, -30f, NestedScrollSource.UserInput) }, connection.PostScrollCalls);
    }

    [Fact]
    public void NestedConnection_PreScroll_Partial_And_Clamped()
    {
        var connection = new RecordingConnection
        {
            PreScroll = (available, _) => 10f,
        };
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 1000, nestedScrollConnection: connection);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(10, 50), pressed: true, previousPressed: false, timestamp: 0);
        Send(processor, node, PointerEventType.Move, new Point(10, 20), pressed: true, previousPressed: true, timestamp: 16_000_000, previousPosition: new Point(10, 50));

        // 增量 30：前置先行 10，逻辑滚动剩余 20。
        Assert.Equal(20, state.Offset);

        // 超幅声称被钳制：返回 9999 只按 available 计，不反向/不溢出。
        connection.PreScroll = (_, _) => 9999f;
        Send(processor, node, PointerEventType.Move, new Point(10, 0), pressed: true, previousPressed: true, timestamp: 32_000_000, previousPosition: new Point(10, 20));
        Assert.Equal(20, state.Offset);
    }

    [Fact]
    public void NestedConnection_PreFling_Consumes_All_No_Fling()
    {
        var connection = new RecordingConnection
        {
            PreFling = available => available,
        };
        var clock = new ManualFrameClock();
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 1000, clock, nestedScrollConnection: connection);
        Layout(node);

        node.Behavior.BeginFling(2000);

        Assert.False(state.IsScrollInProgress);
        Assert.Equal(new[] { 2000f }, connection.PreFlingCalls);
        Assert.Equal(0, state.Offset);
    }

    [Fact]
    public async Task NestedConnection_PostFling_Consumes_Leftover_No_Parent_Chain()
    {
        var connection = new RecordingConnection
        {
            PostFling = (_, available) => available,
        };
        var clock = new ManualFrameClock();
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        var outer = BuildNested(outerState, innerState, clock, connection);
        var inner = InnerOf(outer);
        Layout(outer);

        innerState.ScrollTo(140);
        inner.Behavior.BeginFling(2000);

        // 后置在派发时即收到投影消费量：内层飞 10px 到顶，剩余速度 1960 全被连接吃下。
        Assert.Single(connection.PostFlingCalls);
        var (consumed, available) = connection.PostFlingCalls[0];
        Assert.True(Math.Abs(consumed - 40f) < 1f, $"consumed 应约 40，实际 {consumed}");
        Assert.True(Math.Abs(available - 1960f) < 1f, $"available 应约 1960，实际 {available}");

        for (var i = 0; i < 100 && (innerState.IsScrollInProgress || outerState.IsScrollInProgress); i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(150, innerState.Offset);
        Assert.Equal(0, outerState.Offset);
    }

    /// <summary>记录型嵌套连接：各回调可注入行为（默认不消费），调用参数留档供断言。</summary>
    private sealed class RecordingConnection : INestedScrollConnection
    {
        public Func<float, NestedScrollSource, float>? PreScroll { get; set; }

        public Func<float, float, NestedScrollSource, float>? PostScroll { get; set; }

        public Func<float, float>? PreFling { get; set; }

        public Func<float, float, float>? PostFling { get; set; }

        public List<(float Available, NestedScrollSource Source)> PreScrollCalls { get; } = [];

        public List<(float Consumed, float Available, NestedScrollSource Source)> PostScrollCalls { get; } = [];

        public List<float> PreFlingCalls { get; } = [];

        public List<(float Consumed, float Available)> PostFlingCalls { get; } = [];

        public float OnPreScroll(float availableDelta, NestedScrollSource source)
        {
            PreScrollCalls.Add((availableDelta, source));
            return PreScroll?.Invoke(availableDelta, source) ?? 0f;
        }

        public float OnPostScroll(float consumedDelta, float availableDelta, NestedScrollSource source)
        {
            PostScrollCalls.Add((consumedDelta, availableDelta, source));
            return PostScroll?.Invoke(consumedDelta, availableDelta, source) ?? 0f;
        }

        public float OnPreFling(float availableVelocity)
        {
            PreFlingCalls.Add(availableVelocity);
            return PreFling?.Invoke(availableVelocity) ?? 0f;
        }

        public float OnPostFling(float consumedVelocity, float availableVelocity)
        {
            PostFlingCalls.Add((consumedVelocity, availableVelocity));
            return PostFling?.Invoke(consumedVelocity, availableVelocity) ?? 0f;
        }
    }

    [Fact]
    public void Shift_Wheel_Swaps_Axis_Vertical_Ignores_Horizontal_Receives()
    {
        // 竖直容器 + Shift：读横向增量（0）→ 不消费、事件留给外层。
        var vState = new ScrollState();
        var vNode = BuildScrollNode(vState, contentHeight: 1000);
        Layout(vNode);
        var vChange = SendWheelWithModifiers(vNode, new Point(0, -0.5), KeyboardModifiers.Shift);
        Assert.False(vChange.IsConsumed);
        Assert.Equal(0, vState.Offset);

        // 横向容器 + Shift：读竖直增量直落。
        var hState = new ScrollState();
        var hNode = new ScrollNode(hState, ScrollOrientation.Horizontal);
        hNode.Add(new FixedNode(new Size(1000, 100)));
        Layout(hNode);
        var hChange = SendWheelWithModifiers(hNode, new Point(0, -0.5), KeyboardModifiers.Shift);
        Assert.True(hChange.IsConsumed);
        Assert.Equal(32, hState.Offset);
    }

    [Fact]
    public void Keyboard_Page_And_Home_End_Scroll_By_Viewport()
    {
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 1000);
        Layout(node);

        var focusable = node.Modifiers.Find<Focusable>();
        Assert.NotNull(focusable);
        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(focusable!));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.PageDown, KeyEventType.KeyDown)));
        Assert.Equal(100, state.Offset);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.PageDown, KeyEventType.KeyDown)));
        Assert.Equal(200, state.Offset);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.PageUp, KeyEventType.KeyDown)));
        Assert.Equal(100, state.Offset);

        // Ctrl+PageDown 不处理（Compose 同口径）。
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(
            Key.PageDown, KeyEventType.KeyDown, KeyboardModifiers.Ctrl)));
        Assert.Equal(100, state.Offset);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.End, KeyEventType.KeyDown)));
        Assert.Equal(900, state.Offset);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Home, KeyEventType.KeyDown)));
        Assert.Equal(0, state.Offset);

        // 已在顶端：PageUp 不消费（留给外层容器在焦点路径上继续处理）。
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.PageUp, KeyEventType.KeyDown)));
    }

    [Fact]
    public void Touch_Drag_Below_Slop_Does_Not_Scroll()
    {
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 1000);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        void SendTouch(PointerEventType type, double y, long ts) =>
            processor.Process(node, new PointerEvent(type, new[]
            {
                new PointerInputChange(
                    1, new Point(10, y), new Point(10, y),
                    pressed: type == PointerEventType.Press,
                    previousPressed: type != PointerEventType.Press,
                    kind: PointerKind.Touch, timestampNanos: ts),
            }));

        SendTouch(PointerEventType.Press, 50, 0);
        SendTouch(PointerEventType.Move, 40, 16_000_000);
        Assert.Equal(0, state.Offset);

        // 累计 25px 越过 18px 阈值：只滚超额 7px。
        SendTouch(PointerEventType.Move, 25, 32_000_000);
        Assert.Equal(7, state.Offset);
    }

    [Fact]
    public void Overscroll_Glow_Draws_Gradient_At_Edges()
    {
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 1000);
        Layout(node);

        FillRoundedRectOp? FindGlow()
        {
            var list = new DrawList();
            node.Draw(list, new DrawContext());
            foreach (var op in list.Ops)
            {
                if (op is FillRoundedRectOp fill && fill.Fill is LinearGradientBrush)
                    return fill;
            }

            return null;
        }

        Assert.Null(FindGlow());

        // 顶端拉出负越界：顶边发光带（下行渐变到透明），alpha 随量缩放（24/48 × 35%）。
        node.Behavior.OverscrollEffect.SetOverscroll(-24f);
        var top = FindGlow();
        var topBrush = Assert.IsType<LinearGradientBrush>(top!.Fill);
        Assert.Equal(0, top!.Rect.Y);
        Assert.Equal(24, top.Rect.Height);
        Assert.InRange(topBrush.Colors[0].A, (byte)40, (byte)50);
        Assert.Equal(0, topBrush.Colors[1].A);
        Assert.Equal(top.Rect.Width / 2, topBrush.Start.X);
        Assert.Equal(0, topBrush.Start.Y);

        // 底端正越界：底边发光带（自底边最强向内淡出到透明——色标顺序曾写反，
        // 边缘为透明、带顶为最强，视觉上渐变画反）。
        node.Behavior.OverscrollEffect.SetOverscroll(24f);
        var bottom = FindGlow();
        var bottomBrush = Assert.IsType<LinearGradientBrush>(bottom!.Fill);
        Assert.Equal(76, bottom.Rect.Y);
        Assert.InRange(bottomBrush.Colors[0].A, (byte)40, (byte)50);
        Assert.Equal(0, bottomBrush.Colors[1].A);
        Assert.Equal(bottom.Rect.Height, bottomBrush.Start.Y);

        node.Behavior.OverscrollEffect.SetOverscroll(0f);
        Assert.Null(FindGlow());
    }

    static PointerInputChange SendWheelWithModifiers(Node root, Point delta, KeyboardModifiers modifiers)
    {
        var change = new PointerInputChange(
            7, new Point(50, 50), new Point(50, 50), pressed: false, previousPressed: false,
            scrollDelta: delta);
        new PointerInputEventProcessor().Process(
            root,
            new PointerEvent(PointerEventType.Scroll, new[] { change }, keyboardModifiers: modifiers));
        return change;
    }

    static ScrollNode BuildNested(ScrollState outerState, ScrollState innerState, MonotonicFrameClock? clock = null, INestedScrollConnection? innerConnection = null, INestedScrollConnection? outerConnection = null, double outerContentHeight = 150)
    {
        var inner = new ScrollNode(innerState, ScrollOrientation.Vertical, clock, null, innerConnection);
        inner.Add(new FixedNode(new Size(100, 300)));
        var wrapper = new ContainerNode(new FixedSize(100, (int)outerContentHeight, new ColumnLayout()));
        wrapper.Add(inner);
        var outer = new ScrollNode(outerState, ScrollOrientation.Vertical, clock, null, outerConnection);
        outer.Add(wrapper);
        outer.Measure(Constraints.Tight(100, 100), new MeasureContext());
        outer.Place(Point.Zero, new PlacementContext());
        return outer;
    }

    /// <summary>BuildNested 里内层 ScrollNode 的取法（wrapper 的第一个子节点）。</summary>
    static ScrollNode InnerOf(ScrollNode outer) => (ScrollNode)outer.Children[0].Children[0];

    /// <summary>跨轴嵌套夹具：纵向外层（视口 100×100、内容 wrapper 100×150）套横向内层（内容 300×100、视口宽 100），
    /// 形态同「纵向页面里横滑 Pager」。</summary>
    static ScrollNode BuildCrossAxisNested(ScrollState outerState, ScrollState innerState, MonotonicFrameClock? clock = null)
    {
        var inner = new ScrollNode(innerState, ScrollOrientation.Horizontal, clock);
        inner.Add(new FixedNode(new Size(300, 100)));
        var wrapper = new ContainerNode(new FixedSize(100, 150, new ColumnLayout()));
        wrapper.Add(inner);
        var outer = new ScrollNode(outerState, ScrollOrientation.Vertical, clock);
        outer.Add(wrapper);
        outer.Measure(Constraints.Tight(100, 100), new MeasureContext());
        outer.Place(Point.Zero, new PlacementContext());
        return outer;
    }

    /// <summary>跨轴隔离（Pager 横滑串扰）：纵向外层回弹存续中横滑内层，不得释放/改变纵向回弹，
    /// 纵向偏移也不受横向增量影响；横向页缘回弹归横向自身。</summary>
    [Fact]
    public void CrossAxis_HorizontalDrag_DoesNotTouchVerticalBounce()
    {
        var clock = new ManualFrameClock();
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        var outer = BuildCrossAxisNested(outerState, innerState, clock);
        var inner = InnerOf(outer);
        var processor = new PointerInputEventProcessor();

        // 纵向外层顶部回弹存量（纵向拉到头松手、回弹未消的中间态）。
        outer.Behavior.OverscrollEffect.SetOverscroll(-20f);
        Assert.Equal(-20, Display(outer));

        // 横滑内层 30px：只滚横向，纵向回弹量与纵向偏移纹丝不动。
        Send(processor, outer, PointerEventType.Press, new Point(50, 50), pressed: true, previousPressed: false, timestamp: 0);
        Send(processor, outer, PointerEventType.Move, new Point(20, 50), pressed: true, previousPressed: true, timestamp: 16_000_000, previousPosition: new Point(50, 50));

        Assert.Equal(30, innerState.Offset);
        Assert.Equal(0, outerState.Offset);
        Assert.Equal(-20, Display(outer));

        Send(processor, outer, PointerEventType.Cancel, new Point(20, 50), pressed: false, previousPressed: true, timestamp: 32_000_000);
    }

    /// <summary>跨轴隔离（页缘剩余）：横向内层到头继续横滑，剩余量不落到纵向外层偏移上
    /// （只在横向自身回弹），纵向偏移保持不变。</summary>
    [Fact]
    public void CrossAxis_DragAtInnerLimit_DoesNotScrollVerticalOuter()
    {
        var clock = new ManualFrameClock();
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        var outer = BuildCrossAxisNested(outerState, innerState, clock);
        var inner = InnerOf(outer);
        innerState.ScrollTo(innerState.MaxValue);
        outerState.ScrollTo(25f);
        var processor = new PointerInputEventProcessor();

        Send(processor, outer, PointerEventType.Press, new Point(50, 50), pressed: true, previousPressed: false, timestamp: 0);
        Send(processor, outer, PointerEventType.Move, new Point(20, 50), pressed: true, previousPressed: true, timestamp: 16_000_000, previousPosition: new Point(50, 50));

        Assert.Equal(innerState.MaxValue, innerState.Offset);
        Assert.True(Display(inner) > innerState.MaxValue, $"横向页缘应自身回弹，实际展示 {Display(inner)} vs Max {innerState.MaxValue}");
        Assert.Equal(25, outerState.Offset);
        Assert.Equal(25, Display(outer));

        Send(processor, outer, PointerEventType.Cancel, new Point(20, 50), pressed: false, previousPressed: true, timestamp: 32_000_000);
    }

    /// <summary>跨轴隔离（飞行余量）：横向内层飞到页缘的剩余速度不传给纵向外层（纵向保持不动），
    /// 只在横向自身吸收为回弹并收尾。</summary>
    [Fact]
    public async Task CrossAxis_FlingLeftover_DoesNotFlingVerticalOuter()
    {
        var clock = new ManualFrameClock();
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        var outer = BuildCrossAxisNested(outerState, innerState, clock);
        var inner = InnerOf(outer);

        inner.Behavior.BeginFling(2000f);

        for (var i = 0; i < 120; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
            if (!innerState.IsScrollInProgress && !outerState.IsScrollInProgress &&
                Display(inner) == innerState.Offset && Display(outer) == outerState.Offset)
            {
                break;
            }
        }

        Assert.Equal(innerState.MaxValue, innerState.Offset);
        Assert.Equal(innerState.MaxValue, Display(inner));
        Assert.Equal(0, outerState.Offset);
        Assert.Equal(0, Display(outer));
    }

    /// <summary>展示偏移 = 逻辑位 + 当前越界量（节点摆放实际用的值）。</summary>
    static float Display(ScrollNode node) => node.State.Offset + node.Behavior.OverscrollDisplay;

    static ScrollNode BuildScrollNode(ScrollState state, double contentHeight, MonotonicFrameClock? clock = null, IOverscrollEffect? overscrollEffect = null, INestedScrollConnection? nestedScrollConnection = null)
    {
        var scroll = new ScrollNode(state, ScrollOrientation.Vertical, clock, overscrollEffect, nestedScrollConnection);
        scroll.Add(new FixedNode(new Size(100, contentHeight)));
        return scroll;
    }

    static void Layout(ScrollNode node)
    {
        node.Measure(Constraints.Tight(100, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
    }

    static void Send(
        PointerInputEventProcessor processor,
        Node root,
        PointerEventType type,
        Point position,
        bool pressed,
        bool previousPressed,
        long timestamp,
        Point? previousPosition = null) =>
        processor.Process(
            root,
            new PointerEvent(
                type,
                new[]
                {
                    new PointerInputChange(
                        1,
                        position,
                        previousPosition ?? position,
                        pressed,
                        previousPressed,
                        timestampNanos: timestamp),
                }));
}
