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

        // 视口 64px、项高 16px、缓冲 256px：窗口约 (64+512)/16=36 项，远小于总数 1000。
        Assert.True(content.Children.Count > 10, $"窗口项数异常少：{content.Children.Count}");
        Assert.True(content.Children.Count < 100, $"窗口未收窄：{content.Children.Count}");
        Assert.Equal("item 0", ((TextNode)content.Children[0]).Text);

        state.ScrollTo(1600);
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());

        // 偏移 1600 / 项高 16：首个可见项 100；窗口首项含缓冲提前到 84。
        Assert.Equal(100, state.FirstVisibleIndex);
        Assert.Equal("item 84", ((TextNode)content.Children[0]).Text);

        engine.Dispose();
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

    private sealed class LazyComponent(LazyListState state) : Component
    {
        public override Element Render() =>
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
