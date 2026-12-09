using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>分页契约：页面窗口、吸附落点（慢/快释放）、滚轮步进、页距、定位。</summary>
public sealed class PagerTests
{
    [Fact]
    public void Measure_Materializes_Visible_Plus_Ahead_Page()
    {
        var materializer = new FakePagerMaterializer(() => 10);
        var state = new PagerState();
        var node = new PagerNode(state, materializer);
        Layout(node);

        // 可见页 0（整页 100）+ 缓存 ahead 一页 → [0,1]。
        Assert.Equal(new[] { 0, 1 }, Indices(node));
        Assert.Equal(900, state.MaxValue);
        Assert.Equal(0, state.CurrentPage);
        Assert.Equal(0, state.CurrentPageOffsetFraction);
    }

    [Fact]
    public async Task Slow_Release_Snaps_Back_To_Closest_Page()
    {
        var clock = new ManualFrameClock();
        var materializer = new FakePagerMaterializer(() => 10);
        var state = new PagerState();
        var node = new PagerNode(state, materializer, clock: clock);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        // 拖出 30px（慢速：两段各 15px、花约 1 秒，松手速度约 30px/s < 400）。
        Send(processor, node, PointerEventType.Press, new Point(50, 50), 0);
        Send(processor, node, PointerEventType.Move, new Point(35, 50), 500_000_000);
        Send(processor, node, PointerEventType.Move, new Point(20, 50), 1_000_000_000);
        Assert.Equal(30, state.Offset);

        Send(processor, node, PointerEventType.Release, new Point(20, 50), 1_016_000_000);
        await AdvanceUntilSettled(clock, state);

        // 偏离 0.3 页未过阈值（0.5）：吸附回第 0 页。
        Assert.Equal(0, state.Offset);
        Assert.Equal(0, state.CurrentPage);
        Assert.Equal(0, state.SettledPage);
    }

    [Fact]
    public async Task Fast_Release_Advances_One_Page()
    {
        var clock = new ManualFrameClock();
        var materializer = new FakePagerMaterializer(() => 10);
        var state = new PagerState();
        var node = new PagerNode(state, materializer, clock: clock);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        // 同样拖出 30px，但 16ms 一段的速度远超 400 → 前进一页。
        Send(processor, node, PointerEventType.Press, new Point(50, 50), 0);
        Send(processor, node, PointerEventType.Move, new Point(35, 50), 16_000_000);
        Send(processor, node, PointerEventType.Move, new Point(20, 50), 32_000_000);
        Send(processor, node, PointerEventType.Release, new Point(20, 50), 48_000_000);
        await AdvanceUntilSettled(clock, state);

        Assert.Equal(100, state.Offset);
        Assert.Equal(1, state.CurrentPage);
        Assert.Equal(1, state.SettledPage);
    }

    [Fact]
    public async Task Fling_Advances_At_Most_One_Page_By_Default()
    {
        var clock = new ManualFrameClock();
        var materializer = new FakePagerMaterializer(() => 10);
        var state = new PagerState();
        var node = new PagerNode(state, materializer, clock: clock);
        Layout(node);
        state.ScrollTo(200);

        // 已在页 2 边界，2000px/s 衰减投影 500px（建议页 4），atMost(1) 钳到页 3。
        node.Behavior.BeginFling(2000);
        await AdvanceUntilSettled(clock, state);

        Assert.Equal(300, state.Offset);
        Assert.Equal(3, state.CurrentPage);
    }

    [Fact]
    public async Task Wheel_Notch_Steps_One_Page_And_Stops_At_Last()
    {
        var clock = new ManualFrameClock();
        var materializer = new FakePagerMaterializer(() => 10);
        var state = new PagerState();
        var node = new PagerNode(state, materializer, clock: clock);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        SendWheel(processor, node, new Point(-1, 0));
        await AdvanceUntilSettled(clock, state);
        Assert.Equal(100, state.Offset);

        state.ScrollToPage(9);
        Layout(node);
        SendWheel(processor, node, new Point(-1, 0));
        await AdvanceUntilSettled(clock, state);
        Assert.Equal(900, state.Offset);
    }

    [Fact]
    public void ScrollToPage_With_Fraction()
    {
        var materializer = new FakePagerMaterializer(() => 10);
        var state = new PagerState();
        var node = new PagerNode(state, materializer);
        Layout(node);

        state.ScrollToPage(3);
        Assert.Equal(300, state.Offset);
        Assert.Equal(3, state.CurrentPage);

        state.ScrollToPage(3, 0.25f);
        Assert.Equal(325, state.Offset);
        Assert.Equal(3, state.CurrentPage);
        Assert.Equal(0.25f, state.CurrentPageOffsetFraction);

        Assert.Throws<ArgumentOutOfRangeException>(() => state.ScrollToPage(0, 0.6f));
        Assert.Throws<ArgumentOutOfRangeException>(() => state.ScrollToPage(-1));
    }

    [Fact]
    public async Task AnimateScrollToPage_Teleports_Then_Animates()
    {
        var clock = new ManualFrameClock();
        var materializer = new FakePagerMaterializer(() => 10);
        var state = new PagerState();
        var node = new PagerNode(state, materializer, clock: clock);
        Layout(node);

        var task = state.AnimateScrollToPage(9);
        await AdvanceUntilSettled(clock, state);
        await task;

        Assert.Equal(900, state.Offset);
        Assert.Equal(9, state.CurrentPage);
        Assert.Equal(9, state.SettledPage);
    }

    [Fact]
    public void PageSpacing_Increases_Step()
    {
        var materializer = new FakePagerMaterializer(() => 5);
        var state = new PagerState();
        var node = new PagerNode(state, materializer, pageSpacing: 20);
        Layout(node);

        // 总长 5*100+4*20=580，MaxValue=480；页 2 吸附位 = 2*(100+20)=240。
        Assert.Equal(480, state.MaxValue);
        state.ScrollToPage(2);
        Assert.Equal(240, state.Offset);
    }

    [Fact]
    public async Task Fling_At_Last_Page_Stays()
    {
        var clock = new ManualFrameClock();
        var materializer = new FakePagerMaterializer(() => 10);
        var state = new PagerState();
        var node = new PagerNode(state, materializer, clock: clock);
        Layout(node);
        state.ScrollToPage(9);
        Layout(node);

        node.Behavior.BeginFling(2000);
        await AdvanceUntilSettled(clock, state);

        Assert.Equal(900, state.Offset);
        Assert.Equal(9, state.CurrentPage);
    }

    [Fact]
    public void Keyboard_PageKey_Steps_Whole_Pages()
    {
        var materializer = new FakePagerMaterializer(() => 10);
        var state = new PagerState();
        var node = new PagerNode(state, materializer);
        Layout(node);

        var focusable = node.Modifiers.Find<Focusable>();
        Assert.NotNull(focusable);
        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(focusable!));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.PageDown, KeyEventType.KeyDown)));
        Assert.Equal(100, state.Offset);
        Assert.Equal(1, state.CurrentPage);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.End, KeyEventType.KeyDown)));
        Assert.Equal(900, state.Offset);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Home, KeyEventType.KeyDown)));
        Assert.Equal(0, state.Offset);
    }

    static async Task AdvanceUntilSettled(ManualFrameClock clock, PagerState state)
    {
        for (var i = 0; i < 600 && state.IsScrollInProgress; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }
    }

    [Fact]
    public void Collection_Semantics_Assign_Page_Count_And_Index()
    {
        var materializer = new FakePagerMaterializer(() => 10);
        var state = new PagerState();
        var node = new PagerNode(state, materializer);
        Layout(node);

        Assert.Equal(new CollectionInfo(1, 10), node.Modifiers.Find<Semantics>()!.CollectionInfo);
        Assert.Equal(
            new CollectionItemInfo(0, 1, 1, 1),
            node.Content.Children[1].Modifiers.Find<Semantics>()!.CollectionItemInfo);
    }

    static void Layout(PagerNode node)
    {
        node.Measure(Constraints.Tight(100, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
    }

    static List<int> Indices(PagerNode node)
    {
        var result = new List<int>();
        foreach (var child in node.Content.Children)
            result.Add(Assert.IsType<RecordingNode>(child).Index);
        return result;
    }

    static void Send(
        PointerInputEventProcessor processor, Node root, PointerEventType type, Point position, long timestamp) =>
        processor.Process(root, new PointerEvent(
            type,
            new[]
            {
                new PointerInputChange(
                    1, position, position,
                    pressed: type == PointerEventType.Press,
                    previousPressed: type != PointerEventType.Press,
                    timestampNanos: timestamp),
            }));

    static void SendWheel(PointerInputEventProcessor processor, Node root, Point delta) =>
        processor.Process(root, new PointerEvent(
            PointerEventType.Scroll,
            new[]
            {
                new PointerInputChange(
                    1, new Point(50, 50), new Point(50, 50), pressed: false, previousPressed: false,
                    scrollDelta: delta),
            }));

    /// <summary>假分页物化器：每页固定按索引建定尺寸节点（测试里页尺寸由节点紧约束决定）。</summary>
    private sealed class FakePagerMaterializer(Func<int> count) : IPagerPageMaterializer
    {
        public int PageCount => count();

        public void SyncWindow(PagerNode owner, int firstPage, int lastPage)
        {
            var content = owner.Content;
            var desired = Math.Max(0, lastPage - firstPage + 1);
            while (content.Children.Count > desired)
                content.Children.RemoveAt(content.Children.Count - 1);

            for (var k = 0; k < desired; k++)
            {
                var index = firstPage + k;
                if (k < content.Children.Count &&
                    content.Children[k] is RecordingNode existing &&
                    existing.Index == index)
                {
                    continue;
                }

                var node = new RecordingNode(index, new Size(100, 100));
                if (k < content.Children.Count)
                {
                    content.Children.RemoveAt(k);
                    content.Children.Insert(k, node);
                }
                else
                {
                    content.Children.Add(node);
                }
            }
        }
    }

    private sealed class RecordingNode(int index, Size desired) : Node(NodeKind.Custom)
    {
        public int Index { get; } = index;

        protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
        {
            var size = constraints.Constrain(desired);
            return scope.Layout(size.Width, size.Height, _ => { });
        }
    }
}
