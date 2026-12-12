using System;
using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>声明层虚拟列表：经引擎挂载后只物化窗口项，偏移换窗后首项随之变化。</summary>
public sealed class LazyListTests
{
    [Fact]
    public void LazyList_Materializes_Window_Only_And_Slides_With_Offset()
    {
        var state = new LazyListState();
        var component = new LazyComponent(state);
        var engine = new ComponentEngine(component, new FixedTextShaper());
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var lazy = Find<LazyListNode>(root);
        var content = lazy.Children[0];

        // 视口 64px、项高 16px：可见 4 项 + 缓存窗口 ahead 预取 1 项（平均尺寸 16 钳制在 6.4~32 内取 16），远小于总数 1000。
        Assert.Equal(5, content.Children.Count);
        Assert.True(content.Children.Count < 100, $"窗口未收窄：{content.Children.Count}");
        Assert.Equal("item 0", ((TextNode)content.Children[0]).Text);

        state.ScrollTo(1600);
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());

        // 偏移 1600 / 项高 16：首个可见项 100；方向向前，behind 不保留、ahead 预取 104，窗口首项即 100。
        Assert.Equal(100, state.FirstVisibleIndex);
        Assert.Equal("item 100", ((TextNode)content.Children[0]).Text);

        engine.Dispose();
    }

    [Fact]
    public void LazyGrid_Materializes_Window_Only_And_ScrollToItem_Slides()
    {
        var state = new LazyGridState();
        var component = new GridComponent(state);
        var engine = new ComponentEngine(component, new FixedTextShaper());
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var grid = Find<LazyGridNode>(root);
        var content = grid.Children[0];

        // 视口 200x64、3 道、项高 16：可见 4 行 12 项 + ahead 一行 3 项 = 15，远小于总数 1000。
        Assert.Equal(15, content.Children.Count);
        Assert.Equal("item 0", ((TextNode)content.Children[0]).Text);

        state.ScrollToItem(30);
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());

        Assert.Equal(30, state.FirstVisibleIndex);
        Assert.Equal("item 30", ((TextNode)content.Children[0]).Text);

        engine.Dispose();
    }

    [Fact]
    public void LazyList_NestedScrollConnection_Blocks_Drag()
    {
        var state = new LazyListState();
        var component = new BlockingLazyComponent(state);
        var engine = new ComponentEngine(component, new FixedTextShaper());
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var processor = new PointerInputEventProcessor();
        processor.Process(root, new PointerEvent(
            PointerEventType.Press,
            new[]
            {
                new PointerInputChange(1, new Point(10, 50), new Point(10, 50), pressed: true, previousPressed: false),
            }));
        processor.Process(root, new PointerEvent(
            PointerEventType.Move,
            new[]
            {
                new PointerInputChange(1, new Point(10, 20), new Point(10, 50), pressed: true, previousPressed: true),
            }));

        Assert.Equal(0, state.Offset);

        engine.Dispose();
    }

    /// <summary>前置全消费的连接（经元素属性挂载）。</summary>
    private sealed class BlockAllConnection : INestedScrollConnection
    {
        public float OnPreScroll(float availableDelta, NestedScrollSource source) => availableDelta;
    }

    private static T Find<T>(Node node) where T : Node
    {
        if (node is T match)
            return match;

        foreach (var child in node.Children)
        {
            try
            {
                return Find<T>(child);
            }
            catch (InvalidOperationException)
            {
            }
        }

        throw new InvalidOperationException($"未找到 {typeof(T).Name}。");
    }

    private sealed record GridComponent(LazyGridState state) : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx) =>
            new ContainerElement
            {
                Layout = LayoutKind.Box,
                Modifier = new SizeElement(200, 64),
                Children = new Element[]
                {
                    new LazyGridElement
                    {
                        State = state,
                        Cells = GridCells.Fixed(3),
                        ItemCount = () => 1000,
                        ItemFactory = i => new TextElement { Text = $"item {i}" },
                        KeySelector = i => i,
                    },
                },
            };
    }

    private sealed record BlockingLazyComponent(LazyListState state) : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx) =>
            new ContainerElement
            {
                Layout = LayoutKind.Box,
                Modifier = new SizeElement(200, 64),
                Children = new Element[]
                {
                    new LazyListElement
                    {
                        State = state,
                        ItemCount = () => 1000,
                        ItemFactory = i => new TextElement { Text = $"item {i}" },
                        KeySelector = i => i,
                        NestedScrollConnection = new BlockAllConnection(),
                    },
                },
            };
    }

    /// <summary>列表级挂载定位修饰器：挂载即按对齐定位到指定项，同配置不重触发，配置变化重新登记。</summary>
    [Fact]
    public void BringItemIntoViewModifier_Centers_On_Mount_Once_And_Refires_On_Change()
    {
        var state = new LazyListState();
        var component = new CenteredLazyComponent(state);
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(component, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        // 视口高 64、项高 16：项 50 起点 800，居中 → 800+8−32=776。
        Assert.Equal(776, state.Offset);

        // 同配置不重触发：滚回起点再量测，仍停在起点（不被吸回）。
        state.ScrollTo(0);
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        Assert.Equal(0, state.Offset);

        // 配置变化（索引 50→60）重新登记：60*16+8−32=936。
        component.SetIndex!(60);
        scheduler.RunFrame();
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        Assert.Equal(936, state.Offset);
    }

    private sealed record CenteredLazyComponent(LazyListState state) : Element
    {
        internal Action<int>? SetIndex;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (index, setIndex) = ctx.UseState(50);
            SetIndex = setIndex;
            return new ContainerElement
            {
                Layout = LayoutKind.Box,
                Modifier = new SizeElement(200, 64),
                Children = new Element[]
                {
                    new LazyListElement
                    {
                        State = state,
                        ItemCount = () => 1000,
                        ItemFactory = i => new TextElement { Text = $"item {i}" },
                        KeySelector = i => i,
                    }.BringItemIntoView(index, ScrollAlignment.Center),
                },
            };
        }
    }

    private sealed record LazyComponent(LazyListState state) : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx) =>
            new ContainerElement
            {
                Layout = LayoutKind.Box,
                Modifier = new SizeElement(200, 64),
                Children = new Element[]
                {
                    new LazyListElement
                    {
                        State = state,
                        ItemCount = () => 1000,
                        ItemFactory = i => new TextElement { Text = $"item {i}" },
                        KeySelector = i => i,
                    },
                },
            };
    }
}
