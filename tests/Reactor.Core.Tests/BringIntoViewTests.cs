using System;
using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>BringIntoView 契约：最小滚动三态、嵌套逐层、列表项、分页整页对齐、滚动语义接线。</summary>
public sealed class BringIntoViewTests
{
    [Fact]
    public void Below_Viewport_Scrolls_Minimally_Upward()
    {
        var state = new ScrollState();
        var (node, marker) = BuildPlain(state, markerY: 250);
        Layout(node);
        var requester = AttachRequester(marker);

        requester.BringIntoView();

        // 标记 250..270、视口 100：对齐底边 → 偏移 170；再次调用已可见、不动。
        Assert.Equal(170, state.Offset);
        requester.BringIntoView();
        Assert.Equal(170, state.Offset);
    }

    [Fact]
    public void Above_Viewport_Scrolls_Back_To_Top()
    {
        var state = new ScrollState();
        var (node, marker) = BuildPlain(state, markerY: 250);
        Layout(node);
        state.ScrollTo(500);

        AttachRequester(marker).BringIntoView();

        Assert.Equal(250, state.Offset);
    }

    [Fact]
    public void Already_Visible_Does_Not_Scroll()
    {
        var state = new ScrollState();
        var (node, marker) = BuildPlain(state, markerY: 150);
        Layout(node);
        state.ScrollTo(100);

        AttachRequester(marker).BringIntoView();

        Assert.Equal(100, state.Offset);
    }

    [Fact]
    public void Nested_Scrolls_Inner_Then_Outer()
    {
        var innerState = new ScrollState();
        var innerContent = new ContainerNode(new ColumnLayout());
        innerContent.Add(new FixedNode(new Size(100, 250)));
        var marker = new FixedNode(new Size(100, 20));
        innerContent.Add(marker);
        innerContent.Add(new FixedNode(new Size(100, 730)));
        var inner = new ScrollNode(innerState);
        inner.Add(innerContent);
        var wrapper = new ContainerNode(new FixedSize(100, 100, new ColumnLayout()));
        wrapper.Add(inner);

        var outerState = new ScrollState();
        var outerContent = new ContainerNode(new ColumnLayout());
        outerContent.Add(new FixedNode(new Size(100, 200)));
        outerContent.Add(wrapper);
        outerContent.Add(new FixedNode(new Size(100, 800)));
        var outer = new ScrollNode(outerState);
        outer.Add(outerContent);
        Layout(outer);

        AttachRequester(marker).BringIntoView();

        Assert.Equal(170, innerState.Offset);
        Assert.Equal(200, outerState.Offset);
    }

    [Fact]
    public void LazyList_Item_Brings_Into_View()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 0);
        node.Measure(Constraints.Tight(100, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        // ahead 预取的第 4 项已物化（120..150），滚到其底边对齐视口底 → 偏移 50。
        var item4 = node.Content.Children[4];
        AttachRequester(item4).BringIntoView();

        Assert.Equal(50, state.Offset);
    }

    [Fact]
    public void LazyList_BringItemIntoView_Alignments()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 0);
        Layout(node);

        // 项高 30、视口 100：第 10 项起点 300。
        state.BringItemIntoView(10, ScrollAlignment.Center);
        Assert.Equal(265, state.Offset);
        Layout(node);
        Assert.Equal(265, state.Offset);

        state.BringItemIntoView(10, ScrollAlignment.End);
        Assert.Equal(230, state.Offset);

        state.BringItemIntoView(10, ScrollAlignment.Start);
        Assert.Equal(300, state.Offset);

        // 钳制到合法范围两端。
        state.BringItemIntoView(0, ScrollAlignment.Center);
        Assert.Equal(0, state.Offset);
        state.BringItemIntoView(99, ScrollAlignment.End);
        Assert.Equal(2900, state.Offset);
    }

    [Fact]
    public void LazyList_BringItemIntoView_Minimal_And_Oversize()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 0);
        Layout(node);

        // 越界侧贴边（同节点级 Minimal 语义）：第 4 项 120..150 → 底边对齐偏移 50。
        state.BringItemIntoView(4, ScrollAlignment.Minimal);
        Assert.Equal(50, state.Offset);

        // 已完全可见则不动。
        state.ScrollTo(100);
        state.BringItemIntoView(5, ScrollAlignment.Minimal);
        Assert.Equal(100, state.Offset);

        // 大于视口的项对齐起点（不用贴终点）。
        var bigMaterializer = new FakeMaterializer(() => 100, i => new Size(100, i == 2 ? 200 : 30));
        var bigState = new LazyListState();
        var bigNode = new LazyListNode(bigState, bigMaterializer, beyondBoundsItemCount: 0);
        Layout(bigNode);
        bigState.BringItemIntoView(2, ScrollAlignment.Minimal);
        Assert.Equal(60, bigState.Offset);
    }

    [Fact]
    public void LazyList_BringItemIntoView_Before_First_Measure_Resolves_At_Measure()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(100, 30));
        var state = new LazyListState();
        var node = new LazyListNode(state, materializer, beyondBoundsItemCount: 0);

        state.BringItemIntoView(10, ScrollAlignment.Center);
        Layout(node);

        Assert.Equal(265, state.Offset);
    }

    [Fact]
    public void LazyList_BringItemIntoView_Horizontal_Center()
    {
        var materializer = new FakeMaterializer(() => 100, i => new Size(30, 100));
        var state = new LazyListState();
        var node = new LazyListNode(
            state, materializer, orientation: ScrollOrientation.Horizontal, beyondBoundsItemCount: 0);
        Layout(node);

        state.BringItemIntoView(10, ScrollAlignment.Center);

        Assert.Equal(265, state.Offset);
    }

    [Fact]
    public void Requester_Alignment_Center_And_Start()
    {
        var state = new ScrollState();
        var (node, marker) = BuildPlain(state, markerY: 250);
        Layout(node);
        var requester = AttachRequester(marker);

        // 标记 250..270、视口 100：Center → 250+10−50=210；Start → 250。
        requester.BringIntoView(ScrollAlignment.Center);
        Assert.Equal(210, state.Offset);

        state.ScrollTo(0);
        requester.BringIntoView(ScrollAlignment.Start);
        Assert.Equal(250, state.Offset);
    }

    [Fact]
    public void Pager_Brings_Page_Into_View_Aligned()
    {
        var materializer = new FakePagerMaterializer(() => 10);
        var state = new PagerState();
        var node = new PagerNode(state, materializer);
        node.Measure(Constraints.Tight(100, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        // 第 1 页已物化（100..200）：BringIntoView 整页对齐到该页。
        AttachRequester(node.Content.Children[1]).BringIntoView();

        Assert.Equal(100, state.Offset);
        Assert.Equal(1, state.CurrentPage);
    }

    [Fact]
    public void Scroll_Semantics_Are_Wired_On_Containers()
    {
        var state = new ScrollState();
        var (node, _) = BuildPlain(state, markerY: 10);
        Layout(node);

        var semantics = node.Modifiers.Find<Semantics>();
        Assert.NotNull(semantics);
        Assert.NotNull(semantics!.VerticalScrollAxisRange);
        Assert.Null(semantics.HorizontalScrollAxisRange);
        Assert.Equal(0, semantics.VerticalScrollAxisRange!.Value);
        Assert.Equal(900, semantics.VerticalScrollAxisRange.MaxValue);

        Assert.True(semantics.ScrollBy!(0, 50));
        Assert.Equal(50, state.Offset);

        // 列表的 ScrollToIndex 接到 ScrollToItem。
        var listState = new LazyListState();
        var list = new LazyListNode(listState, new FakeMaterializer(() => 100, i => new Size(100, 30)), beyondBoundsItemCount: 0);
        list.Measure(Constraints.Tight(100, 100), new MeasureContext());
        list.Place(Point.Zero, new PlacementContext());
        var listSemantics = list.Modifiers.Find<Semantics>();
        Assert.NotNull(listSemantics!.ScrollToIndex);
        Assert.True(listSemantics.ScrollToIndex!(20));
        Assert.Equal(600, listState.Offset);
        Assert.False(listSemantics.ScrollToIndex!(999));
    }

    [Fact]
    public void Unattached_Requester_Throws()
    {
        var requester = new BringIntoViewRequester();
        Assert.Throws<InvalidOperationException>(() => requester.BringIntoView());
    }

    static BringIntoViewRequester AttachRequester(Node node)
    {
        var requester = new BringIntoViewRequester();
        node.Modifiers.Add(requester);
        return requester;
    }

    /// <summary>竖直滚动列：spacer + 标记行(20) + 其余内容，总高 1000、视口 100。</summary>
    static (ScrollNode Node, FixedNode Marker) BuildPlain(ScrollState state, double markerY)
    {
        var content = new ContainerNode(new ColumnLayout());
        content.Add(new FixedNode(new Size(100, markerY)));
        var marker = new FixedNode(new Size(100, 20));
        content.Add(marker);
        content.Add(new FixedNode(new Size(100, 1000 - markerY - 20)));
        var node = new ScrollNode(state);
        node.Add(content);
        return (node, marker);
    }

    static void Layout(Node node)
    {
        node.Measure(Constraints.Tight(100, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
    }

    /// <summary>假物化器（同 LazyListTests 的套路简化版）。</summary>
    private sealed class FakeMaterializer(
        Func<int> count,
        Func<int, Size> itemSize) : ILazyListMaterializer
    {
        public int Count => count();

        public void SyncWindow(LazyListNode owner, int firstIndex, int lastIndex)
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
