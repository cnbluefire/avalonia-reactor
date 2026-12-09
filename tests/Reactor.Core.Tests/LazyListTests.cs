using System;
using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>虚拟列表契约：窗口物化范围、偏移窗口、尺寸修正、嵌套有界内部列表。</summary>
public sealed class LazyListTests
{
    [Fact]
    public void Measure_Materializes_Only_Window_Items()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsPixels: 0);

        Layout(node);

        // 视口 100px、高 30px 的项：首轮估算窗口 [0,2]，真实尺寸修正后 [0,3]，共建 4 个节点。
        Assert.Equal(4, node.Content.Children.Count);
        Assert.Equal(4, materializer.Created);
        Assert.Equal(4, materializer.EverRequested.Count);
        Assert.Equal(2900, state.MaxValue);
        Assert.Equal(0, state.FirstVisibleIndex);
    }

    [Fact]
    public void Offset_Shifts_Window_And_FirstVisible()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsPixels: 0);
        Layout(node);

        state.ScrollTo(300);
        Layout(node);

        var indices = Indices(node);
        Assert.Equal(new[] { 10, 11, 12, 13 }, indices);
        Assert.Equal(10, state.FirstVisibleIndex);

        // 摆放对齐：窗口首项 (10) 的绝对起点 300 == 偏移 → 内容平移 0，首项恰在框顶。
        Assert.Equal(0, node.Content.Children[0].Position.Y);
    }

    [Fact]
    public void Placement_Accounts_For_Window_Start_With_BeyondBounds()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsPixels: 90);
        Layout(node);

        state.ScrollTo(300);
        Layout(node);

        // 窗口自 7 起（起点 210）：内容平移 -(300-210) = -90，首项在框顶上方 90px（缓冲）。
        Assert.Equal(7, Indices(node)[0]);
        Assert.Equal(-90, node.Content.Children[0].Position.Y);
    }

    [Fact]
    public void BeyondBounds_Expands_Window()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsPixels: 90);

        Layout(node);

        // 窗口右沿 100+90=190：项起点 <190 的是 0..6。
        Assert.Equal(7, node.Content.Children.Count);
    }

    [Fact]
    public void Window_Corrects_When_First_Item_Is_Much_Taller()
    {
        var materializer = new FakeMaterializer(
            () => 100,
            i => new Size(100, i == 0 ? 200 : 20));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsPixels: 0);

        Layout(node);

        // 首轮按均值估算窗口 [0,2]，量出首项 200px 后修正为只剩 [0]。
        var only = Assert.Single(node.Content.Children);
        Assert.Equal(0, Assert.IsType<RecordingNode>(only).Index);
    }

    [Fact]
    public void Count_Change_Updates_Max_And_Clears_Window()
    {
        var count = 100;
        var materializer = new FakeMaterializer(() => count, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsPixels: 0);
        Layout(node);
        Assert.Equal(2900, state.MaxValue);

        count = 10;
        node.InvalidateMeasure(); // 项数变化由上层失效（如同声明层经元素更新所做）
        Layout(node);

        Assert.Equal(200, state.MaxValue);
        Assert.All(Indices(node), i => Assert.True(i < 10));
    }

    [Fact]
    public void Empty_List_Measures_To_Viewport_With_No_Items()
    {
        var materializer = new FakeMaterializer(() => 0, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer);

        Layout(node);

        Assert.Empty(node.Content.Children);
        Assert.Equal(0, state.MaxValue);
        Assert.Equal(new Size(100, 100), node.Size);
    }

    [Fact]
    public void Horizontal_Window_Slides_On_X()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(30, 100));
        var state = new LazyListState();
        var node = new LazyListNode(
            state, materializer, ScrollOrientation.Horizontal, beyondBoundsPixels: 0);
        Layout(node);
        Assert.Equal(4, node.Content.Children.Count);

        state.ScrollTo(300);
        Layout(node);

        Assert.Equal(new[] { 10, 11, 12, 13 }, Indices(node));
    }

    [Fact]
    public void Nested_Bounded_Inner_List_Virtualizes()
    {
        var innerMaterializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var innerState = new LazyListState();
        var innersMade = new List<LazyListNode>();

        Node OuterItem(int index)
        {
            var wrapper = new ContainerNode(new FixedSize(100, 150, new ColumnLayout()));
            var inner = new LazyListNode(innerState, innerMaterializer, beyondBoundsPixels: 0);
            innersMade.Add(inner);
            wrapper.Add(inner);
            return wrapper;
        }

        var outerMaterializer = new FakeMaterializer(
            () => 20, i => new Size(100, 150), OuterItem);
        var outerState = new LazyListState();
        var outer = new LazyListNode(outerState, outerMaterializer, beyondBoundsPixels: 0);

        Layout(outer);

        // 外层视口 100、单项 150：只物化 1 个外层项；其内层列表限高 150、100 项也只物化约 5 个。
        Assert.Single(outer.Content.Children);
        var survivingInner = innersMade[^1];
        Assert.Equal(5, survivingInner.Content.Children.Count);
        Assert.All(innerMaterializer.EverRequested, i => Assert.True(i < 10));
    }

    [Fact]
    public void Drag_Scrolls_LazyList()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsPixels: 0);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        processor.Process(node, new PointerEvent(
            PointerEventType.Press,
            new[]
            {
                new PointerInputChange(1, new Point(10, 50), new Point(10, 50), pressed: true, previousPressed: false),
            }));
        processor.Process(node, new PointerEvent(
            PointerEventType.Move,
            new[]
            {
                new PointerInputChange(1, new Point(10, 20), new Point(10, 50), pressed: true, previousPressed: true),
            }));

        Assert.Equal(30, state.Offset);
    }

    [Fact]
    public async Task Fast_Fling_Settles_At_Predicted_Window()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var clock = new ManualFrameClock();
        var node = new LazyListNode(state, materializer, beyondBoundsPixels: 0, clock: clock);
        Layout(node);
        var processor = new PointerInputEventProcessor();

        void SendAt(PointerEventType type, double y, long ts) =>
            processor.Process(node, new PointerEvent(type, new[]
            {
                new PointerInputChange(1, new Point(10, y), new Point(10, y), type == PointerEventType.Press, type != PointerEventType.Press, timestampNanos: ts),
            }));

        SendAt(PointerEventType.Press, 50, 0);
        SendAt(PointerEventType.Move, 30, 16_000_000);
        SendAt(PointerEventType.Move, 10, 32_000_000);
        SendAt(PointerEventType.Release, 10, 48_000_000);

        for (var i = 0; i < 60 && state.IsScrollInProgress; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(5);
        }

        Layout(node);

        // 拖动 40（两段各 20）+ 速度 1250px/s 投影 312.5 → 落点 352.5；窗口首项 = 首个越过落点的项 (11)。
        Assert.False(state.IsScrollInProgress);
        Assert.True(Math.Abs(state.Offset - 352.5f) < 1f, $"落点应为 352.5，实际 {state.Offset}");
        Assert.Equal(11, state.FirstVisibleIndex);
        Assert.Equal(11, Indices(node)[0]);
    }

    static void Layout(LazyListNode node)
    {
        node.Measure(Constraints.Tight(100, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
    }

    static List<int> Indices(LazyListNode node)
    {
        var result = new List<int>();
        foreach (var child in node.Content.Children)
            result.Add(Assert.IsType<RecordingNode>(child).Index);
        return result;
    }

    /// <summary>假物化器：按位置复用 <see cref="RecordingNode"/>，记录创建数与请求过的索引集合。</summary>
    private sealed class FakeMaterializer(
        Func<int> count,
        Func<int, Size> itemSize,
        Func<int, Node>? customItem = null) : ILazyListMaterializer
    {
        public int Count => count();

        public int Created { get; private set; }

        public HashSet<int> EverRequested { get; } = new();

        public void SyncWindow(LazyListNode owner, int firstIndex, int lastIndex)
        {
            var content = owner.Content;
            var desired = Math.Max(0, lastIndex - firstIndex + 1);
            while (content.Children.Count > desired)
                content.Children.RemoveAt(content.Children.Count - 1);

            for (var k = 0; k < desired; k++)
            {
                var index = firstIndex + k;
                EverRequested.Add(index);

                if (k < content.Children.Count &&
                    content.Children[k] is RecordingNode existing &&
                    existing.Index == index)
                {
                    continue;
                }

                var node = customItem?.Invoke(index) ?? new RecordingNode(index, itemSize(index));
                Created++;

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

    /// <summary>带索引的定尺寸节点（窗口断言用）。</summary>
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
