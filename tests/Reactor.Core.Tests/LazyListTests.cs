using System;
using System.Collections.Generic;
using System.Linq;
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
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 0);

        Layout(node);

        // 视口 100px、高 30px 的项：可见 [0,3]（起点 <100），缓存窗口方向向前再预取 1 项（ahead=30）→ [0,4]。
        Assert.Equal(5, node.Content.Children.Count);
        Assert.Equal(5, materializer.Created);
        Assert.Equal(5, materializer.EverRequested.Count);
        Assert.Equal(2900, state.MaxValue);
        Assert.Equal(0, state.FirstVisibleIndex);
    }

    [Fact]
    public void Offset_Shifts_Window_And_FirstVisible()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 0);
        Layout(node);

        state.ScrollTo(300);
        Layout(node);

        var indices = Indices(node);
        // 可见 [10,13] + 向后 ahead 预取的 14。
        Assert.Equal(new[] { 10, 11, 12, 13, 14 }, indices);
        Assert.Equal(10, state.FirstVisibleIndex);

        // 摆放对齐：窗口首项 (10) 的绝对起点 300 == 偏移 → 内容平移 0，首项恰在框顶。
        Assert.Equal(0, node.Content.Children[0].Position.Y);
    }

    [Fact]
    public void Placement_Accounts_For_Window_Start_With_BeyondBounds()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 3);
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
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 3);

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
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 0);

        Layout(node);

        // 可见区只有首项（200px 填满视口）；缓存窗口 ahead 钳制为 50px，预取其后 20px 的三项（累计 60>50 止）。
        // 首轮按均值估算多物化的屏外项已在重算趟被释放，不会残留在窗口里。
        Assert.Equal(new[] { 0, 1, 2, 3 }, Indices(node));
    }

    [Fact]
    public void Count_Change_Updates_Max_And_Clears_Window()
    {
        var count = 100;
        var materializer = new FakeMaterializer(() => count, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 0);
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
            state, materializer, ScrollOrientation.Horizontal, beyondBoundsItemCount: 0);
        Layout(node);
        Assert.Equal(5, node.Content.Children.Count);

        state.ScrollTo(300);
        Layout(node);

        Assert.Equal(new[] { 10, 11, 12, 13, 14 }, Indices(node));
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
            var inner = new LazyListNode(innerState, innerMaterializer, beyondBoundsItemCount: 0);
            innersMade.Add(inner);
            wrapper.Add(inner);
            return wrapper;
        }

        var outerMaterializer = new FakeMaterializer(
            () => 20, i => new Size(100, 150), OuterItem);
        var outerState = new LazyListState();
        var outer = new LazyListNode(outerState, outerMaterializer, beyondBoundsItemCount: 0);

        Layout(outer);

        // 外层视口 100、单项 150：可见只 1 个外层项，缓存窗口向前预取下一项（ahead 钳制 50px、首项即纳入）共 2 个；
        // 内层列表限高 150、100 项：可见 5 个 + ahead 预取 1 个共 6 个。
        Assert.Equal(2, outer.Content.Children.Count);
        var survivingInner = innersMade[^1];
        Assert.Equal(6, survivingInner.Content.Children.Count);
        Assert.All(innerMaterializer.EverRequested, i => Assert.True(i < 10));
    }

    /// <summary>组装「外层 Scroll &gt; Column(头 + 无界内嵌 LazyList)」树（M77 内嵌模式场景）。</summary>
    static (ScrollNode Scroll, ScrollState ScrollState, LazyListNode Lazy, LazyListState LazyState, FakeMaterializer Materializer) EmbeddedTree()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var lazyState = new LazyListState();
        var lazy = new LazyListNode(lazyState, materializer, beyondBoundsItemCount: 0);
        var column = new ContainerNode(new ColumnLayout());
        column.Add(new RecordingNode(-1, new Size(100, 30)));
        column.Add(lazy);
        var scrollState = new ScrollState();
        var scroll = new ScrollNode(scrollState);
        scroll.Add(column);
        scroll.SetTreeViewportSize(new Size(100, 100));
        return (scroll, scrollState, lazy, lazyState, materializer);
    }

    [Fact]
    public void Embedded_In_OuterScroll_Materializes_Only_Visible_Slice()
    {
        var (scroll, scrollState, lazy, lazyState, materializer) = EmbeddedTree();

        LayoutUntilSettled(scroll, lazy);

        // 可见切片 [0,70]（头占 30）：可见项 0,1,2 + 缓存窗口方向向前预取 3；从不请求远端项。
        Assert.Equal(new[] { 0, 1, 2, 3 }, Indices(lazy));
        Assert.Equal(0, lazyState.MaxValue);
        Assert.Equal(0, lazyState.Offset);
        Assert.Equal(3000, lazy.Size.Height);
        Assert.Equal(2930, scrollState.MaxValue);
        Assert.Equal(0, lazyState.FirstVisibleIndex);
        Assert.All(materializer.EverRequested, i => Assert.True(i < 10));
    }

    [Fact]
    public void Embedded_Slice_Follows_Ancestor_Scroll()
    {
        var (scroll, scrollState, lazy, lazyState, _) = EmbeddedTree();
        LayoutUntilSettled(scroll, lazy);

        scrollState.ScrollTo(300);
        LayoutUntilSettled(scroll, lazy);

        // 切片 [270,100]：可见项 9..12 + 向后预取 13；首项恰在窗口顶。
        Assert.Equal(new[] { 9, 10, 11, 12, 13 }, Indices(lazy));
        Assert.Equal(9, lazyState.FirstVisibleIndex);
        Assert.Equal(0, lazyState.Offset);
        Assert.Equal(0, lazy.Content.Children[0].Position.Y);
    }

    [Fact]
    public void Embedded_BringItemIntoView_Delegates_To_Ancestor()
    {
        var (scroll, scrollState, lazy, lazyState, _) = EmbeddedTree();
        LayoutUntilSettled(scroll, lazy);

        lazyState.BringItemIntoView(50, ScrollAlignment.Center);
        LayoutUntilSettled(scroll, lazy);

        // 项 50 内容起点 1530（含头 30）、中心 1545：祖先偏移落 1545-50=1495，项已物化在窗内。
        Assert.Equal(1495, scrollState.Offset);
        Assert.Contains(50, Indices(lazy));
        Assert.Equal(0, lazyState.Offset);
    }

    [Fact]
    public void Embedded_Drag_Scrolls_Ancestor_Not_Self()
    {
        var (scroll, scrollState, lazy, lazyState, _) = EmbeddedTree();
        LayoutUntilSettled(scroll, lazy);
        var processor = new PointerInputEventProcessor();

        processor.Process(scroll, new PointerEvent(
            PointerEventType.Press,
            new[] { new PointerInputChange(1, new Point(10, 50), new Point(10, 50), pressed: true, previousPressed: false) }));
        processor.Process(scroll, new PointerEvent(
            PointerEventType.Move,
            new[] { new PointerInputChange(1, new Point(10, 20), new Point(10, 50), pressed: true, previousPressed: true) }));

        Assert.Equal(30, scrollState.Offset);
        Assert.Equal(0, lazyState.Offset);
    }

    [Fact]
    public void Drag_Scrolls_LazyList()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 0);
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
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 0, clock: clock);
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

    [Fact]
    public void Cache_Window_Follows_Scroll_Direction_And_Persists_At_Rest()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 0);

        // 初次测量方向向前：可见 [0,3] + ahead 预取 4。
        Layout(node);
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, Indices(node));

        // 向后滚：ahead 跟到尾侧（可见 [10,13] + 14），前侧不保留（behind 默认 0）。
        state.ScrollTo(300);
        Layout(node);
        Assert.Equal(new[] { 10, 11, 12, 13, 14 }, Indices(node));

        // 向前滚：方向翻转，ahead 改到首侧（可见 [10,13] + 9），尾侧多余项释放。
        state.ScrollTo(300);
        Layout(node);
        state.ScrollTo(150);
        Layout(node);
        Assert.Equal(new[] { 4, 5, 6, 7, 8 }, Indices(node));

        // 静止再量一次：方向持久，窗口不变（不因速度归零而收缩）。
        Layout(node);
        Assert.Equal(new[] { 4, 5, 6, 7, 8 }, Indices(node));
    }

    [Fact]
    public void Cache_Window_Bottom_Clamp_Prefetches_At_Least_Ten_Percent()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 5));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 0);

        Layout(node);

        // 可见 20 项（5px×20=100）；平均尺寸 5 小于下限 10（视口 10%），ahead 取 10 → 再预取 2 项。
        Assert.Equal(22, node.Content.Children.Count);
        Assert.Equal(21, Indices(node)[^1]);
    }

    [Fact]
    public void ScrollToItem_Brings_Item_To_Top()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 0);
        Layout(node);

        state.ScrollToItem(10);
        Assert.Equal(300, state.Offset);

        Layout(node);
        Assert.Equal(10, state.FirstVisibleIndex);
        Assert.Equal(10, Indices(node)[0]);

        // 正附加偏移：项再向上滚出 15px（仍属第 10 项）。
        state.ScrollToItem(10, 15);
        Assert.Equal(315, state.Offset);
        Layout(node);
        Assert.Equal(10, state.FirstVisibleIndex);
        Assert.Equal(10, Indices(node)[0]);
    }

    [Fact]
    public void ScrollToItem_Before_First_Measure_Resolves_At_Measure()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 0);

        // 未测过：只记项锚；首测时按尺寸知识解析（均匀项下与直接落位一致）。
        state.ScrollToItem(20);
        Layout(node);

        Assert.Equal(600, state.Offset);
        Assert.Equal(20, state.FirstVisibleIndex);
    }

    [Fact]
    public void ScrollToItem_Clamps_Index_And_Throws_On_Negative()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 0);
        Layout(node);

        Assert.Throws<ArgumentOutOfRangeException>(() => state.ScrollToItem(-1));

        state.ScrollToItem(999);
        Layout(node);

        // 钳到末尾：偏移钳 MaxValue=2900，视口由末尾 4 项填满（首可见 96）。
        Assert.Equal(2900, state.Offset);
        Assert.Equal(96, state.FirstVisibleIndex);
    }

    [Fact]
    public async Task AnimateScrollToItem_Animates_To_Target()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var clock = new ManualFrameClock();
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 0, clock: clock);
        Layout(node);

        var task = state.AnimateScrollToItem(10);
        for (var i = 0; i < 200 && !task.IsCompleted; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(5);
        }

        await task;

        Assert.Equal(300, state.Offset);
        Layout(node);
        Assert.Equal(10, state.FirstVisibleIndex);
    }

    [Fact]
    public void Pending_ScrollToItem_Cancelled_By_Drag()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 0);

        // 首测前记项锚，随即用户拖动：按下应取消未决请求，测量不再吸回目标。
        state.ScrollToItem(50);
        var processor = new PointerInputEventProcessor();
        Layout(node);
        Assert.Equal(1500, state.Offset);

        // 已知项数时立即落位 2400 并记项锚；随后拖动 30px：按下取消项锚，测量不再吸回 2400。
        state.ScrollToItem(80);
        Assert.Equal(2400, state.Offset);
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

        // 拖动从落位继续（2400+30），未决请求已取消：测量保持该偏移（首可见 81 而非 80）。
        Assert.Equal(2430, state.Offset);
        Layout(node);
        Assert.Equal(81, state.FirstVisibleIndex);
    }

    [Fact]
    public void NestedConnection_PreScroll_Blocks_LazyList_Drag()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(
            state, materializer, beyondBoundsItemCount: 0,
            nestedScrollConnection: new BlockAllConnection());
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

        Assert.Equal(0, state.Offset);
    }

    /// <summary>前置全消费的连接（拦截拖动）。</summary>
    private sealed class BlockAllConnection : INestedScrollConnection
    {
        public float OnPreScroll(float availableDelta, NestedScrollSource source) => availableDelta;
    }

    [Fact]
    public void Collection_Semantics_Are_Assigned_To_Container_And_Items()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 0);
        Layout(node);

        Assert.Equal(new CollectionInfo(100, 1), node.Modifiers.Find<Semantics>()!.CollectionInfo);
        Assert.Equal(
            new CollectionItemInfo(0, 1, 0, 1),
            node.Content.Children[0].Modifiers.Find<Semantics>()!.CollectionItemInfo);

        // 换窗后项索引随绝对位置更新。
        state.ScrollTo(300);
        Layout(node);
        Assert.Equal(
            new CollectionItemInfo(10, 1, 0, 1),
            node.Content.Children[0].Modifiers.Find<Semantics>()!.CollectionItemInfo);
    }

    [Fact]
    public void User_Set_CollectionItemInfo_Is_Not_Overwritten()
    {
        var materializer = new FakeMaterializer(
            () => 100, i => new Size(100, 30),
            customItem: i =>
            {
                var item = new RecordingNode(i, new Size(100, 30));
                var semantics = new Semantics();
                semantics.CollectionItemInfo = new CollectionItemInfo(99, 1, 0, 1);
                item.Modifiers.Add(semantics);
                return item;
            });
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 0);
        Layout(node);

        Assert.Equal(
            new CollectionItemInfo(99, 1, 0, 1),
            node.Content.Children[0].Modifiers.Find<Semantics>()!.CollectionItemInfo);
    }

    [Fact]
    public void Keyboard_PageDown_Scrolls_By_Viewport()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 0);
        Layout(node);

        var focusable = node.Modifiers.Find<Focusable>();
        Assert.NotNull(focusable);
        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(focusable!));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.PageDown, KeyEventType.KeyDown)));
        Assert.Equal(100, state.Offset);
    }

    [Fact]
    public async Task Insert_At_Top_Animates_Surviving_Items_And_Fades_New_Item()
    {
        var clock = new ManualFrameClock();
        var ids = new List<int>();
        for (var i = 0; i < 100; i++)
            ids.Add(i);
        var materializer = new KeyedMaterializer(() => ids);
        var state = new LazyListState();
        var node = new LazyListNode(
            state, materializer, beyondBoundsItemCount: 0, clock: clock, animateItems: true);
        Layout(node);

        RecordingNode NodeOf(int id) =>
            node.Content.Children.Cast<RecordingNode>().Single(n => n.Index == id);

        // 顶部插入新项：存活项文档坐标后移 30 → 位移 -30 起步（视觉停在原地）；新项从透明淡入。
        ids.Insert(0, -1);
        node.InvalidateMeasure();
        Layout(node);

        var layer0 = NodeOf(0).Modifiers.Find<VisualProperties>();
        Assert.NotNull(layer0);
        Assert.Equal(-30, layer0!.TranslationY, 3);

        var layerNew = NodeOf(-1).Modifiers.Find<VisualProperties>();
        Assert.NotNull(layerNew);
        Assert.Equal(0, layerNew!.Opacity);

        for (var i = 0; i < 300; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
            if (i % 10 == 9)
                Layout(node);
            if (layer0.TranslationY == 0 && layerNew.Opacity == 1)
                break;
        }

        Layout(node);
        Assert.Equal(0, layer0.TranslationY, 3);
        Assert.Equal(1, layerNew.Opacity);
    }

    [Fact]
    public void Scrolling_Does_Not_Trigger_Item_Animations()
    {
        var ids = new List<int>();
        for (var i = 0; i < 100; i++)
            ids.Add(i);
        var materializer = new KeyedMaterializer(() => ids);
        var state = new LazyListState();
        var node = new LazyListNode(
            state, materializer, beyondBoundsItemCount: 0, clock: new ManualFrameClock(), animateItems: true);
        Layout(node);

        state.ScrollTo(300);
        Layout(node);

        // 纯滚动入窗的项没有图层、不淡入（文档坐标本就没变）。
        foreach (var child in node.Content.Children)
            Assert.Null(child.Modifiers.Find<VisualProperties>());
    }

    [Fact]
    public void AnimateItems_Off_Creates_No_Layers()
    {
        var ids = new List<int>();
        for (var i = 0; i < 100; i++)
            ids.Add(i);
        var materializer = new KeyedMaterializer(() => ids);
        var state = new LazyListState();
        var node = new LazyListNode(
            state, materializer, beyondBoundsItemCount: 0, clock: new ManualFrameClock());
        Layout(node);

        ids.Insert(0, -1);
        node.InvalidateMeasure();
        Layout(node);

        foreach (var child in node.Content.Children)
            Assert.Null(child.Modifiers.Find<VisualProperties>());
    }

    static void Layout(LazyListNode node)
    {
        node.Measure(Constraints.Tight(100, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
    }

    /// <summary>整树量测+摆放，重复到观察节点量测与摆放均合法为止（内嵌切片守卫的跨趟收敛）。</summary>
    static void LayoutUntilSettled(Node root, Node watch)
    {
        for (var pass = 0; pass < 10; pass++)
        {
            root.Measure(Constraints.Tight(100, 100), new MeasureContext());
            root.Place(Point.Zero, new PlacementContext());
            if (watch.IsMeasureValid && watch.IsArrangeValid)
                break;
        }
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

    /// <summary>按项 id 复用节点的物化器（插入/重排场景用）：窗口外节点保留在字典里待回窗复用。</summary>
    private sealed class KeyedMaterializer(Func<List<int>> ids) : ILazyListMaterializer
    {
        private readonly Dictionary<int, RecordingNode> _byId = new();

        public int Count => ids().Count;

        public void SyncWindow(LazyListNode owner, int firstIndex, int lastIndex)
        {
            var content = owner.Content;
            var list = ids();
            var desired = Math.Max(0, lastIndex - firstIndex + 1);
            while (content.Children.Count > desired)
                content.Children.RemoveAt(content.Children.Count - 1);

            for (var k = 0; k < desired; k++)
            {
                var id = list[firstIndex + k];
                if (!_byId.TryGetValue(id, out var node))
                {
                    node = new RecordingNode(id, new Size(100, 30));
                    _byId[id] = node;
                }

                if (k < content.Children.Count)
                {
                    if (!ReferenceEquals(content.Children[k], node))
                    {
                        content.Children.RemoveAt(k);
                        content.Children.Insert(k, node);
                    }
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
