using System;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>声明层分页：只物化可见页 + ahead 一页，ScrollToPage 后当前页随之变化。</summary>
public sealed class PagerTests
{
    [Fact]
    public void Pager_Materializes_Visible_Plus_Ahead_And_ScrollToPage_Slides()
    {
        var state = new PagerState();
        var engine = new ComponentEngine(new PagerComponent(state), new FixedTextShaper());
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var pager = Find<PagerNode>(root);
        var content = pager.Children[0];

        // 当前页 + ahead 一页，其余 998 页不建节点。
        Assert.Equal(2, content.Children.Count);
        Assert.Equal("page 0", ((TextNode)content.Children[0]).Text);

        state.ScrollToPage(3);
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());

        Assert.Equal(3, state.CurrentPage);
        Assert.Equal("page 3", ((TextNode)content.Children[0]).Text);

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

    private sealed record PagerComponent(PagerState state) : Element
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
                    new PagerElement
                    {
                        State = state,
                        PageCount = () => 1000,
                        PageContent = i => new TextElement { Text = $"page {i}" },
                        KeySelector = i => i,
                    },
                },
            };
    }
}
