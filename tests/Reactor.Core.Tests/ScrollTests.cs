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
