using System;
using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>瀑布流网格契约：最短泳道装箱、整行跨度、偏移换窗、横向、定位、集合语义。</summary>
public sealed class LazyStaggeredGridTests
{
    [Fact]
    public void Items_Go_To_Shortest_Lane()
    {
        var materializer = new FakeStaggeredMaterializer(() => 100, i => new Size(30, i == 0 ? 50 : 20));
        var state = new LazyStaggeredGridState();
        var node = new LazyStaggeredGridNode(state, materializer, GridCells.Fixed(3));
        Layout(node, 90, 50);

        // 可见 0..6（项 6 在最短道起点 40 <50）+ ahead 两项（7,8）共 9 项。
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 }, Indices(node));

        // 项 3 落最短的 1 道（20 起）、项 4 落 2 道、项 5 回 1 道（40 起）。
        Assert.Equal(new Point(30, 20), node.Content.Children[3].Position);
        Assert.Equal(new Point(60, 20), node.Content.Children[4].Position);
        Assert.Equal(new Point(30, 40), node.Content.Children[5].Position);
    }

    [Fact]
    public void Full_Line_Span_Resets_All_Lanes()
    {
        var materializer = new FakeStaggeredMaterializer(() => 100, i => new Size(45, 30));
        var state = new LazyStaggeredGridState();
        var node = new LazyStaggeredGridNode(
            state, materializer, GridCells.Fixed(2), spanSelector: i => i == 2 ? 2 : 1);
        Layout(node, 90, 100);

        Assert.Equal(new Point(0, 30), node.Content.Children[2].Position);
        Assert.Equal(90, node.Content.Children[2].MeasuredSize.Width);
        Assert.Equal(new Point(0, 60), node.Content.Children[3].Position);
    }

    [Fact]
    public void Offset_Slides_Window()
    {
        var materializer = new FakeStaggeredMaterializer(() => 100, i => new Size(30, 30));
        var state = new LazyStaggeredGridState();
        var node = new LazyStaggeredGridNode(state, materializer, GridCells.Fixed(3));
        Layout(node, 90, 100);

        state.ScrollTo(300);
        Layout(node, 90, 100);

        Assert.Equal(30, node.State.FirstVisibleIndex);
        Assert.Equal(30, Indices(node)[0]);
    }

    [Fact]
    public void Horizontal_Lanes_Run_Downwards()
    {
        var materializer = new FakeStaggeredMaterializer(() => 100, i => new Size(30, 30));
        var state = new LazyStaggeredGridState();
        var node = new LazyStaggeredGridNode(
            state, materializer, GridCells.Fixed(3), ScrollOrientation.Horizontal);
        Layout(node, 100, 90);

        Assert.Equal(new Point(0, 30), node.Content.Children[1].Position);
        Assert.Equal(new Point(30, 0), node.Content.Children[3].Position);
    }

    [Fact]
    public void ScrollToItem_Lands_On_Item_Start()
    {
        var materializer = new FakeStaggeredMaterializer(() => 100, i => new Size(30, 30));
        var state = new LazyStaggeredGridState();
        var node = new LazyStaggeredGridNode(state, materializer, GridCells.Fixed(3));
        Layout(node, 90, 100);

        // 项 10 在第 3 层（每层 3 项 × 30 高）：起点 90。
        state.ScrollToItem(10);
        Assert.Equal(90, state.Offset);
    }

    [Fact]
    public void Empty_Grid_Has_No_Items()
    {
        var materializer = new FakeStaggeredMaterializer(() => 0, i => new Size(30, 30));
        var state = new LazyStaggeredGridState();
        var node = new LazyStaggeredGridNode(state, materializer, GridCells.Fixed(3));
        Layout(node, 90, 100);

        Assert.Empty(node.Content.Children);
        Assert.Equal(0, state.MaxValue);
    }

    [Fact]
    public void Collection_Semantics_Row_Unknown_Lanes_Known()
    {
        var materializer = new FakeStaggeredMaterializer(() => 100, i => new Size(45, 30));
        var state = new LazyStaggeredGridState();
        var node = new LazyStaggeredGridNode(
            state, materializer, GridCells.Fixed(2), spanSelector: i => i == 2 ? 2 : 1);
        Layout(node, 90, 100);

        Assert.Equal(new CollectionInfo(-1, 2), node.Modifiers.Find<Semantics>()!.CollectionInfo);
        Assert.Equal(
            new CollectionItemInfo(-1, 1, 0, 2),
            node.Content.Children[2].Modifiers.Find<Semantics>()!.CollectionItemInfo);
    }

    [Fact]
    public void Embedded_In_OuterScroll_Materializes_Slice_Items()
    {
        var materializer = new FakeStaggeredMaterializer(() => 100, i => new Size(30, 30));
        var state = new LazyStaggeredGridState();
        var grid = new LazyStaggeredGridNode(state, materializer, GridCells.Fixed(3));
        var column = new ContainerNode(new ColumnLayout());
        column.Add(new RecordingNode(-1, new Size(100, 30)));
        column.Add(grid);
        var scrollState = new ScrollState();
        var scroll = new ScrollNode(scrollState);
        scroll.Add(column);
        scroll.SetTreeViewportSize(new Size(100, 100));

        LayoutUntilSettled(scroll, grid);

        // 切片 [0,70]：起点 <70 的项 0..8 可见 + ahead 预取 9；自身无可滚范围、报全量装箱高。
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, Indices(grid));
        Assert.Equal(0, state.MaxValue);
        Assert.Equal(1020, grid.Size.Height);
        Assert.Equal(0, state.FirstVisibleIndex);

        scrollState.ScrollTo(330);
        LayoutUntilSettled(scroll, grid);

        // 切片 [300,100]：终点 >300 的首项 30 起、起点 <400 到同起点行尾 41 为止 + ahead 预取 42。
        Assert.Equal(30, state.FirstVisibleIndex);
        Assert.Equal(30, Indices(grid)[0]);
        Assert.Equal(42, Indices(grid)[^1]);
    }

    static void Layout(LazyStaggeredGridNode node, double width, double height)
    {
        node.Measure(Constraints.Tight(width, height), new MeasureContext());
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

    static List<int> Indices(LazyStaggeredGridNode node)
    {
        var result = new List<int>();
        foreach (var child in node.Content.Children)
            result.Add(Assert.IsType<RecordingNode>(child).Index);
        return result;
    }

    /// <summary>假物化器：按位置复用 RecordingNode（同网格测试套路）。</summary>
    private sealed class FakeStaggeredMaterializer(
        Func<int> count,
        Func<int, Size> itemSize) : ILazyStaggeredGridMaterializer
    {
        public int Count => count();

        public void SyncWindow(LazyStaggeredGridNode owner, int firstIndex, int lastIndex)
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
