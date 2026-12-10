using System;
using System.Collections.Generic;

namespace Reactor.Core;

/// <summary>
/// 命中测试的上下文。对应 Compose 的 PointerType / isInLayer 等输入。
/// 它只描述“这次命中的外部条件”，不参与遍历逻辑。
/// </summary>
public sealed class HitTestContext
{
    /// <summary>触摸事件会启用最小触摸目标扩展；鼠标不会。</summary>
    public bool IsTouchEvent { get; init; }

    /// <summary>最小触摸目标尺寸（DIP）。0 表示不扩展。</summary>
    public double MinimumTouchTargetSize { get; init; }

    /// <summary>当前命中点是否位于层内。层尚未实现时保持 false 即可。</summary>
    public bool IsInLayer { get; init; }

    public LayoutDirection LayoutDirection { get; init; } = LayoutDirection.Ltr;

    public Density Density { get; init; } = Density.Default;
}

/// <summary>
/// 命中路径上的一项。对应 Compose 的 HitTestResult 元素：
/// 命中的不是普通 Node，而是挂在 Node 上的一个 PointerInputModifierNode。
///
/// <see cref="LocalOffset"/> / <see cref="LocalSize"/> 是这个 pointer input 在
/// 节点本地坐标里的坐标空间。layout modifier 顺序不同，同一个 pointer input
/// 会得到不同的空间；输入派发必须用它把事件翻译到正确的本地坐标。
/// </summary>
internal readonly record struct HitTestEntry(
    Node Node,
    PointerInputModifierNode PointerInputNode,
    int Distance,
    bool IsInLayer)
{
    /// <summary>pointer input 坐标空间原点在节点本地坐标里的偏移。</summary>
    public Point LocalOffset { get; init; }

    /// <summary>pointer input 坐标空间的尺寸；null 表示沿用节点尺寸。</summary>
    public Size? LocalSize { get; init; }
}

/// <summary>
/// 一条命中路径：从外层节点到内层 pointer input 节点的有序列表。
/// 兄弟共享（sharePointerInputWithSiblings）会产生多条路径，而不是一条更长的路径。
/// </summary>
internal sealed class HitTestPath : IReadOnlyList<HitTestEntry>
{
    private readonly HitTestEntry[] _entries;

    public HitTestPath(IEnumerable<HitTestEntry> entries)
    {
        _entries = entries is HitTestEntry[] array ? array : new List<HitTestEntry>(entries).ToArray();
    }

    public int Count => _entries.Length;

    public HitTestEntry this[int index] => _entries[index];

    public IEnumerator<HitTestEntry> GetEnumerator() =>
        ((IEnumerable<HitTestEntry>)_entries).GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// 命中结果。Compose 的 HitTestResult 保存一条路径；为了表达兄弟共享，
/// 这里保存多条路径。没有 pointer input 的普通布局节点不会出现在结果里。
/// </summary>
internal sealed class HitTestResult
{
    private readonly List<HitTestPath> _paths = new();

    public IReadOnlyList<HitTestPath> Paths => _paths;

    public bool HasHit => _paths.Count > 0;

    public int PathCount => _paths.Count;

    /// <summary>把多条路径按外层到内层展开，便于测试和 hover 比较。重复节点会出现多次。</summary>
    public IEnumerable<HitTestEntry> Entries
    {
        get
        {
            foreach (var path in _paths)
            {
                foreach (var entry in path)
                    yield return entry;
            }
        }
    }

    public bool Contains(PointerInputModifierNode pointerInputNode)
    {
        foreach (var path in _paths)
        {
            foreach (var entry in path)
            {
                if (ReferenceEquals(entry.PointerInputNode, pointerInputNode))
                    return true;
            }
        }

        return false;
    }

    public void AddPath(HitTestPath path)
    {
        if (path.Count > 0)
            _paths.Add(path);
    }

    public void Clear() => _paths.Clear();
}

/// <summary>
/// 命中的唯一入口。测试可以 mock 它来直接提供一条命中路径，
/// 从而把“路由/派发”与“几何遍历”分开测试。
/// </summary>
internal interface IHitTester
{
    HitTestResult HitTest(Node root, Point point, HitTestContext? context = null);
}

/// <summary>默认命中实现：委托给 Node 的 Compose 形状遍历。</summary>
internal sealed class HitTester : IHitTester
{
    public HitTestResult HitTest(Node root, Point point, HitTestContext? context = null) =>
        root.HitTest(point, context ?? new HitTestContext());
}
