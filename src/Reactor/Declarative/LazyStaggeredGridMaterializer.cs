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
    private readonly LazyStaggeredGrid _element;
    private readonly Reconciler _reconciler;
    private readonly NodeMutator _mutator = new();
    private NodeIdentity? _fallbackIdentity;

    // 按绝对索引缓存元素实例：量测期内窗口同步反复调用时返回同一实例，
    // 协调器据此跳过 Update（否则每次同步全量失效量测、布局趟无法收敛）。
    // 物化器随配置更新重建，缓存寿命与配置一致；窗口外项即时淘汰界内存。
    private readonly Dictionary<int, Element> _cache = new();

    public LazyStaggeredGridMaterializer(NodeFactory factory, LazyStaggeredGrid element)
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
            if (!_cache.TryGetValue(i, out var item))
            {
                item = _element.ItemFactory(i);
                if (_element.KeySelector?.Invoke(i) is { } key)
                    item = item with { Key = ElementKey.From(key.ToString()) };

                _cache[i] = item;
            }

            items.Add(item);
        }

        if (_cache.Count > items.Count)
        {
            var stale = new List<int>();
            foreach (var key in _cache.Keys)
            {
                if (key < firstIndex || key > lastIndex)
                    stale.Add(key);
            }

            foreach (var key in stale)
                _cache.Remove(key);
        }

        var parentIdentity = owner.Identity ?? (_fallbackIdentity ??= new NodeIdentity(null, "__lazy_staggered_grid__"));
        _reconciler.ReconcileList(owner.Content, items, firstIndex, parentIdentity, _mutator);
    }
}
