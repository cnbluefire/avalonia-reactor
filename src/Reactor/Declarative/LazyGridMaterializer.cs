using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 声明层网格窗口物化器（Core 接缝 <see cref="ILazyGridMaterializer"/> 的实现）：
/// 把窗口索引翻成元素（必要时写入项 Key），再交给协调器的列表入口同步进内容节点。
/// 与 <see cref="LazyListMaterializer"/> 同构，项复用走身份路径（Key 或绝对索引段）。
/// </summary>
internal sealed class LazyGridMaterializer : ILazyGridMaterializer
{
    private readonly LazyGridElement _element;
    private readonly Reconciler _reconciler;
    private readonly NodeMutator _mutator = new();
    private NodeIdentity? _fallbackIdentity;

    public LazyGridMaterializer(NodeFactory factory, LazyGridElement element)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _element = element ?? throw new ArgumentNullException(nameof(element));
        _reconciler = new Reconciler(factory);
    }

    public int Count => Math.Max(0, _element.ItemCount());

    public void SyncWindow(LazyGridNode owner, int firstIndex, int lastIndex)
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

        var parentIdentity = owner.Identity ?? (_fallbackIdentity ??= new NodeIdentity(null, "__lazy_grid__"));
        _reconciler.ReconcileList(owner.Content, items, firstIndex, parentIdentity, _mutator);
    }
}
