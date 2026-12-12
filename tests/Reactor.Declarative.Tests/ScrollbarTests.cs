using System;
using Reactor.Core;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>声明层滚动条：组件组装创建与状态重绑（经引擎走自组装面）。</summary>
public sealed class ScrollbarTests
{
    [Fact]
    public void Component_Creates_And_Rebinds_Scrollbar()
    {
        var first = new ScrollState();
        var second = new ScrollState();
        var hostComponent = new ScrollbarHost(first);
        var scheduler = new ManualRecomposerScheduler();
        using var host = new ComponentEngine(hostComponent, new FixedTextShaper(), scheduler: scheduler);

        host.Mount();
        var root = host.Root!;
        Assert.Single(root.Children);
        var assembly = Assert.IsType<ContainerNode>(root.Children[0].Children[0]);
        var draw = ((ScrollbarState)assembly.Modifiers.Find<CustomDrawModifierNode>()!.Holder!);
        Assert.Same(first, draw.State);

        hostComponent.Swap!(second);
        scheduler.RunFrame();

        Assert.Same(assembly, root.Children[0].Children[0]);
        Assert.Same(second, draw.State);
    }

    private sealed record ScrollbarHost(ScrollState initial) : Element
    {
        public Action<ScrollState>? Swap;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (state, setState) = ctx.UseState(initial);
            Swap = setState;
            return new Controls.Scrollbar(state);
        }
    }
}
