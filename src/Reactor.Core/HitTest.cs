using System;

namespace Reactor.Core;

/// <summary>命中的唯一入口。测试可以 mock 它来控制 PointerRouter 的行为。</summary>
public interface IHitTester
{
    Node? HitTest(Node root, Point point);
}

/// <summary>默认命中实现：逆绘制序、最深节点优先。</summary>
public sealed class HitTester : IHitTester
{
    public HitTester(HitTestContext? context = null)
    {
        Context = context ?? new HitTestContext();
    }

    public HitTestContext Context { get; }

    public Node? HitTest(Node root, Point point) => root.HitTest(point, Context);
}
