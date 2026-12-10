using Reactor.Core;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>声明层滚动条：工厂创建与状态重绑。</summary>
public sealed class ScrollbarTests
{
    [Fact]
    public void Factory_Creates_And_Rebinds_Scrollbar()
    {
        var factory = new NodeFactory(new FixedTextShaper());
        var first = new ScrollState();
        var second = new ScrollState();
        var element = new ScrollbarElement { State = first };

        var node = Assert.IsType<ContainerNode>(factory.Create(element));
        var draw = node.Modifiers.Find<ScrollbarDrawModifierNode>()!;
        Assert.Same(first, draw.State);

        factory.Update(node, element with { State = second });

        Assert.Same(second, draw.State);
    }
}
