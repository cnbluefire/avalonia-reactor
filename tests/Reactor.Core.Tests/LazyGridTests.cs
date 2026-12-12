using System;
using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>虚拟网格契约：泳道划分、span 打包、行锚窗口、横向、定位。</summary>
public sealed class LazyGridTests
{
    [Fact]
    public void Fixed_Two_Lanes_Materializes_Visible_Rows_Plus_Ahead_Row()
    {
        var materializer = new FakeGridMaterializer(() => 100, i => new Size(50, 30));
        var state = new LazyGridState();
        var node = new LazyGridNode(state, materializer, GridCells.Fixed(2));
        Layout(node);

        // 可见行 0~3（行高 30、行起点 <100）：项 0..7；缓存窗口 ahead=30 再预取整行 8,9。
        Assert.Equal(10, node.Content.Children.Count);
        Assert.Equal(1400, state.MaxValue);
        Assert.Equal(0, state.FirstVisibleIndex);

        // 行优先摆放：项 1 在右道 (50,0)，项 2 在下一行行首 (0,30)。
        var children = node.Content.Children;
        Assert.Equal(50, children[1].Position.X);
        Assert.Equal(0, children[1].Position.Y);
        Assert.Equal(0, children[2].Position.X);
        Assert.Equal(30, children[2].Position.Y);
    }

    [Fact]
    public void Adaptive_Picks_As_Many_Lanes_As_Min_Size_Allows()
    {
        var materializer = new FakeGridMaterializer(() => 100, i => new Size(30, 30));
        var state = new LazyGridState();
        var node = new LazyGridNode(state, materializer, GridCells.Adaptive(30));
        Layout(node);

        // 视口宽 100、最小 30：3 道（33.33 宽）；可见 4 行 12 项 + ahead 一行 3 项。
        Assert.Equal(15, node.Content.Children.Count);
        Assert.True(Math.Abs(node.Content.Children[1].Position.X - 33.333) < 1,
            $"第二道起点应约 33.33，实际 {node.Content.Children[1].Position.X}");
        Assert.Equal(30, node.Content.Children[3].Position.Y);
    }

    [Fact]
    public void Span_Item_Occupies_Full_Row()
    {
        var materializer = new FakeGridMaterializer(() => 100, i => new Size(50, 30));
        var state = new LazyGridState();
        var node = new LazyGridNode(
            state, materializer, GridCells.Fixed(2), spanSelector: i => i == 0 ? 2 : 1);
        Layout(node);

        // 行：[0][1,2][3,4][5,6] 可见 + ahead 行 [7,8] → 项 0..8。
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 }, Indices(node));
        Assert.Equal(100, node.Content.Children[0].MeasuredSize.Width);
        Assert.Equal(30, node.Content.Children[1].Position.Y);
    }

    [Fact]
    public void Offset_Slides_By_Rows()
    {
        var materializer = new FakeGridMaterializer(() => 100, i => new Size(50, 30));
        var state = new LazyGridState();
        var node = new LazyGridNode(state, materializer, GridCells.Fixed(2));
        Layout(node);

        state.ScrollTo(300);
        Layout(node);

        // 行 10 起点 300：首可见项 20，内容首项恰在框顶。
        Assert.Equal(20, state.FirstVisibleIndex);
        Assert.Equal(20, Indices(node)[0]);
        Assert.Equal(0, node.Content.Children[0].Position.Y);
    }

    [Fact]
    public void Horizontal_Grid_Slides_On_X()
    {
        var materializer = new FakeGridMaterializer(() => 100, i => new Size(30, 50));
        var state = new LazyGridState();
        var node = new LazyGridNode(
            state, materializer, GridCells.Fixed(2), ScrollOrientation.Horizontal);
        Layout(node);

        // 列按行序（含 2 项/列）：可见列 0~3 共 8 项 + ahead 一列 2 项。
        Assert.Equal(10, node.Content.Children.Count);

        state.ScrollTo(300);
        Layout(node);

        Assert.Equal(20, state.FirstVisibleIndex);
        Assert.Equal(20, Indices(node)[0]);
        Assert.Equal(0, node.Content.Children[0].Position.X);
    }

    [Fact]
    public void Empty_Grid_Has_No_Items()
    {
        var materializer = new FakeGridMaterializer(() => 0, i => new Size(50, 30));
        var state = new LazyGridState();
        var node = new LazyGridNode(state, materializer, GridCells.Fixed(2));

        Layout(node);

        Assert.Empty(node.Content.Children);
        Assert.Equal(0, state.MaxValue);
        Assert.Equal(new Size(100, 100), node.Size);
    }

    [Fact]
    public void Drag_Scrolls_Grid()
    {
        var materializer = new FakeGridMaterializer(() => 100, i => new Size(50, 30));
        var state = new LazyGridState();
        var node = new LazyGridNode(state, materializer, GridCells.Fixed(2));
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
    public void ScrollToItem_Lands_On_Item_Row()
    {
        var materializer = new FakeGridMaterializer(() => 100, i => new Size(50, 30));
        var state = new LazyGridState();
        var node = new LazyGridNode(state, materializer, GridCells.Fixed(2));
        Layout(node);

        // 项 10 在行 5（起点 150）：行锚估算落位，测量后首可见项即 10。
        state.ScrollToItem(10);
        Assert.Equal(150, state.Offset);

        Layout(node);
        Assert.Equal(10, state.FirstVisibleIndex);
    }

    [Fact]
    public void Collection_Semantics_Assign_Row_Column_And_Span()
    {
        var materializer = new FakeGridMaterializer(() => 100, i => new Size(50, 30));
        var state = new LazyGridState();
        var node = new LazyGridNode(state, materializer, GridCells.Fixed(2));
        Layout(node);

        // 100 项 2 道 = 50 行。
        Assert.Equal(new CollectionInfo(50, 2), node.Modifiers.Find<Semantics>()!.CollectionInfo);
        // 项 3 在第 1 行第 1 列。
        Assert.Equal(
            new CollectionItemInfo(1, 1, 1, 1),
            node.Content.Children[3].Modifiers.Find<Semantics>()!.CollectionItemInfo);

        // span 项：首项整行（跨 2 列），容器行数 51。
        var spanState = new LazyGridState();
        var spanNode = new LazyGridNode(
            spanState, materializer, GridCells.Fixed(2), spanSelector: i => i == 0 ? 2 : 1);
        Layout(spanNode);
        Assert.Equal(new CollectionInfo(51, 2), spanNode.Modifiers.Find<Semantics>()!.CollectionInfo);
        Assert.Equal(
            new CollectionItemInfo(0, 1, 0, 2),
            spanNode.Content.Children[0].Modifiers.Find<Semantics>()!.CollectionItemInfo);
        Assert.Equal(
            new CollectionItemInfo(1, 1, 0, 1),
            spanNode.Content.Children[1].Modifiers.Find<Semantics>()!.CollectionItemInfo);
    }

    [Fact]
    public void Embedded_In_OuterScroll_Materializes_Slice_Rows()
    {
        var materializer = new FakeGridMaterializer(() => 100, i => new Size(50, 30));
        var state = new LazyGridState();
        var grid = new LazyGridNode(state, materializer, GridCells.Fixed(2));
        var column = new ContainerNode(new ColumnLayout());
        column.Add(new RecordingNode(-1, new Size(100, 30)));
        column.Add(grid);
        var scrollState = new ScrollState();
        var scroll = new ScrollNode(scrollState);
        scroll.Add(column);
        scroll.SetTreeViewportSize(new Size(100, 100));

        LayoutUntilSettled(scroll, grid);

        // 切片 [0,70]：可见行 0~2（项 0..5）+ ahead 整行 6,7；自身无可滚范围、报全量行高。
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7 }, Indices(grid));
        Assert.Equal(0, state.MaxValue);
        Assert.Equal(1500, grid.Size.Height);
        Assert.Equal(0, state.FirstVisibleIndex);

        scrollState.ScrollTo(330);
        LayoutUntilSettled(scroll, grid);

        // 切片 [300,100]：可见行 10~13（项 20..27）+ ahead 行 28,29。
        Assert.Equal(
            new[] { 20, 21, 22, 23, 24, 25, 26, 27, 28, 29 }, Indices(grid));
        Assert.Equal(20, state.FirstVisibleIndex);
    }

    static void Layout(LazyGridNode node)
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

    static List<int> Indices(LazyGridNode node)
    {
        var result = new List<int>();
        foreach (var child in node.Content.Children)
            result.Add(Assert.IsType<RecordingNode>(child).Index);
        return result;
    }

    /// <summary>假物化器：按位置复用 RecordingNode（同 LazyListTests 的套路）。</summary>
    private sealed class FakeGridMaterializer(
        Func<int> count,
        Func<int, Size> itemSize) : ILazyGridMaterializer
    {
        public int Count => count();

        public void SyncWindow(LazyGridNode owner, int firstIndex, int lastIndex)
        {
            var content = owner.Content;
            var desired = Math.Max(0, lastIndex - firstIndex + 1);
            while (content.Children.Count > desired)
                content.Children.RemoveAt(content.Children.Count - 1);

            for (var k = 0; k < desired; k++)
            {
                var index = firstIndex + k;
                if (k < content.Children.Count &&
                    content.Children[k] is RecordingNode existing &&
                    existing.Index == index)
                {
                    continue;
                }

                var node = new RecordingNode(index, itemSize(index));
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
