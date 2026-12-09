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
    public async Task Mouse_Wheel_Notch_Animates_To_One_Notch_Pixels()
    {
        var clock = new ManualFrameClock();
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 300, clock);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        // 滚轮下滚一格（Delta.Y = -1）：位移 64px，但走动画、不是立刻跳到位。
        var change = SendWheel(processor, node, new Point(10, 50), new Point(0, -1));

        Assert.True(change.IsConsumed);
        Assert.Equal(0, state.Offset);

        await AdvanceUntilSettled(clock, state);

        Assert.Equal(64, state.Offset);
    }

    [Fact]
    public async Task Mouse_Wheel_Rapid_Notches_Accumulate_Target()
    {
        var clock = new ManualFrameClock();
        var state = new ScrollState();
        var node = BuildScrollNode(state, contentHeight: 300, clock);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        SendWheel(processor, node, new Point(10, 50), new Point(0, -1));
        SendWheel(processor, node, new Point(10, 50), new Point(0, -1));

        await AdvanceUntilSettled(clock, state);

        Assert.Equal(128, state.Offset);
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
    public void Mouse_Wheel_Up_At_Top_Is_Not_Consumed()
    {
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
    public async Task Nested_Wheel_At_Inner_Limit_Falls_Through_To_Outer()
    {
        var clock = new ManualFrameClock();
        var innerState = new ScrollState();
        var inner = new ScrollNode(innerState, ScrollOrientation.Vertical, clock);
        inner.Add(new FixedNode(new Size(100, 300)));
        var wrapper = new ContainerNode(new FixedSize(100, 150));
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
        Assert.Equal(outerState.MaxValue, outerState.Offset);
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
        Assert.Equal(64, state.Offset);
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
    public void Nested_Wheel_Falls_To_Outer_Partially_Then_Stops()
    {
        var outerState = new ScrollState();
        var innerState = new ScrollState();
        var outer = BuildNested(outerState, innerState);
        innerState.ScrollTo(innerState.MaxValue);
        var processor = new PointerInputEventProcessor();

        // 分数增量直通：内层到顶不消费，外层吃 32；再滚一格外层只够 18，到顶后整格不消费。
        var first = SendWheel(processor, outer, new Point(10, 50), new Point(0, -0.5));
        Assert.True(first.IsConsumed);
        Assert.Equal(32, outerState.Offset);

        var second = SendWheel(processor, outer, new Point(10, 50), new Point(0, -0.5));
        Assert.True(second.IsConsumed);
        Assert.Equal(outerState.MaxValue, outerState.Offset);

        var third = SendWheel(processor, outer, new Point(10, 50), new Point(0, -0.5));
        Assert.False(third.IsConsumed);
        Assert.Equal(innerState.MaxValue, innerState.Offset);
    }

    static ScrollNode BuildNested(ScrollState outerState, ScrollState innerState)
    {
        var inner = new ScrollNode(innerState, ScrollOrientation.Vertical);
        inner.Add(new FixedNode(new Size(100, 300)));
        var wrapper = new ContainerNode(new FixedSize(100, 150, new ColumnLayout()));
        wrapper.Add(inner);
        var outer = new ScrollNode(outerState, ScrollOrientation.Vertical);
        outer.Add(wrapper);
        outer.Measure(Constraints.Tight(100, 100), new MeasureContext());
        outer.Place(Point.Zero, new PlacementContext());
        return outer;
    }

    static ScrollNode BuildScrollNode(ScrollState state, double contentHeight, MonotonicFrameClock? clock = null)
    {
        var scroll = new ScrollNode(state, ScrollOrientation.Vertical, clock);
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
        long timestamp) =>
        processor.Process(
            root,
            new PointerEvent(
                type,
                new[]
                {
                    new PointerInputChange(
                        1,
                        position,
                        position,
                        pressed,
                        previousPressed,
                        timestampNanos: timestamp),
                }));
}
