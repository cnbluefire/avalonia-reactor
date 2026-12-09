using System;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>滚动条契约：滑块几何（WinUI 尺寸）、绘制两层、滑块拖动比例、轨道翻页动画。</summary>
public sealed class ScrollbarTests
{
    [Fact]
    public void Thumb_Geometry_Follows_Offset_And_Min_Length()
    {
        var state = new ScrollState { MaxValue = 900 };
        var node = new ScrollbarNode(state);

        // 轴长 100、总量 1000：长度 max(30, 100*100/1000=10)=30；偏移 450 → 起点 45；到底 900 → 起点钳 70。
        Assert.Equal((0d, 30d), node.GetThumbGeometry(100));

        state.ScrollTo(450);
        Assert.Equal((45d, 30d), node.GetThumbGeometry(100));

        state.ScrollTo(900);
        Assert.Equal((70d, 30d), node.GetThumbGeometry(100));
    }

    [Fact]
    public void No_Scrollable_Range_Thumb_Fills_Track()
    {
        var state = new ScrollState();
        var node = new ScrollbarNode(state);

        Assert.Equal((0d, 100d), node.GetThumbGeometry(100));
    }

    [Fact]
    public void Draw_Emits_Track_And_Thumb()
    {
        var state = new ScrollState { MaxValue = 900 };
        state.ScrollTo(450);
        var node = new ScrollbarNode(state);
        node.Measure(Constraints.Tight(12, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var list = new DrawList();
        node.Draw(list, new DrawContext());

        Assert.Equal(2, list.Ops.Count);
        var track = Assert.IsType<FillRoundedRectOp>(list.Ops[0]);
        var thumb = Assert.IsType<FillRoundedRectOp>(list.Ops[1]);
        Assert.Equal(new Rect(0, 0, 12, 100), track.Rect);
        Assert.Equal(new Rect(2, 45, 8, 30), thumb.Rect);
    }

    [Fact]
    public void Dragging_Thumb_Moves_Offset_Proportionally()
    {
        var state = new ScrollState { MaxValue = 900 };
        state.ScrollTo(450);
        var node = new ScrollbarNode(state);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        // 滑块在 45..75，按住中心 60 下拖 10px：比例 总量/轴长=10 → 偏移 +100。
        Send(processor, node, PointerEventType.Press, new Point(6, 60), pressed: true, previousPressed: false);
        Send(processor, node, PointerEventType.Move, new Point(6, 70), pressed: true, previousPressed: true);

        Assert.Equal(550, state.Offset);
    }

    [Fact]
    public async Task Track_Click_Pages_With_Animation()
    {
        var clock = new ManualFrameClock();
        var state = new ScrollState { MaxValue = 900 };
        state.ScrollTo(450);
        var node = new ScrollbarNode(state, clock: clock);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        // 点滑块下方轨道（90 > 75）：朝下翻一页（+100 → 550，200ms 补间）。
        Send(processor, node, PointerEventType.Press, new Point(6, 90), pressed: true, previousPressed: false);

        for (var i = 0; i < 40 && state.IsScrollInProgress; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(550, state.Offset);

        // 再点滑块上方轨道（10 < 起点）：朝上翻一页回 450。
        Send(processor, node, PointerEventType.Press, new Point(6, 10), pressed: true, previousPressed: false);

        for (var i = 0; i < 40 && state.IsScrollInProgress; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(450, state.Offset);
    }

    [Fact]
    public void Horizontal_Thumb_Lies_Along_X()
    {
        var state = new ScrollState { MaxValue = 900 };
        state.ScrollTo(450);
        var node = new ScrollbarNode(state, ScrollOrientation.Horizontal);
        node.Measure(Constraints.Tight(100, 12), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var list = new DrawList();
        node.Draw(list, new DrawContext());

        Assert.Equal(2, list.Ops.Count);
        var thumb = Assert.IsType<FillRoundedRectOp>(list.Ops[1]);
        Assert.Equal(new Rect(45, 2, 30, 8), thumb.Rect);
    }

    static void Layout(ScrollbarNode node)
    {
        node.Measure(Constraints.Tight(12, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
    }

    static void Send(
        PointerInputEventProcessor processor,
        Node root,
        PointerEventType type,
        Point position,
        bool pressed,
        bool previousPressed) =>
        processor.Process(
            root,
            new PointerEvent(
                type,
                new[]
                {
                    new PointerInputChange(1, position, position, pressed, previousPressed),
                }));
}
