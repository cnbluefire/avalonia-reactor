using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 声明层瀑布流窗口物化器（Core 接缝 <see cref="ILazyStaggeredGridMaterializer"/> 的实现）：
/// 与 <see cref="LazyGridMaterializer"/> 同构，项复用走身份路径（Key 或绝对索引段）。
/// </summary>
internal sealed class LazyStaggeredGridMaterializer : ILazyStaggeredGridMaterializer
{
    private readonly LazyStaggeredGridElement _element;
    private readonly Reconciler _reconciler;
    private readonly NodeMutator _mutator = new();
    private NodeIdentity? _fallbackIdentity;

    public LazyStaggeredGridMaterializer(NodeFactory factory, LazyStaggeredGridElement element)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _element = element ?? throw new ArgumentNullException(nameof(element));
        _reconciler = new Reconciler(factory);
    }

    public int Count => Math.Max(0, _element.ItemCount());

    public void SyncWindow(LazyStaggeredGridNode owner, int firstIndex, int lastIndex)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var items = new List<Element>(Math.Max(0, lastIndex - firstIndex + 1));
        for (var i = firstIndex; i <= lastIndex; i++)
        {
            var item = _element.ItemFactory(i);
            if (_element.KeySelector?.Invoke(i) is { } key)
                item = item with { Key = ElementKey.From(key.ToString()) };

            items.Add(item);
        }

        var parentIdentity = owner.Identity ?? (_fallbackIdentity ??= new NodeIdentity(null, "__lazy_staggered_grid__"));
        _reconciler.ReconcileList(owner.Content, items, firstIndex, parentIdentity, _mutator);
    }
}
