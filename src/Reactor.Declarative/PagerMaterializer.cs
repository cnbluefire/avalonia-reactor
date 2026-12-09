using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 声明层分页物化器（Core 接缝 <see cref="IPagerPageMaterializer"/> 的实现）：
/// 把窗口页索引翻成元素（必要时写入页 Key），再交给协调器的列表入口同步进内容节点。
/// 与 <see cref="LazyListMaterializer"/> 同构，页复用走身份路径（Key 或绝对索引段）。
/// </summary>
internal sealed class PagerMaterializer : IPagerPageMaterializer
{
    private readonly PagerElement _element;
    private readonly Reconciler _reconciler;
    private readonly NodeMutator _mutator = new();
    private NodeIdentity? _fallbackIdentity;

    public PagerMaterializer(NodeFactory factory, PagerElement element)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _element = element ?? throw new ArgumentNullException(nameof(element));
        _reconciler = new Reconciler(factory);
    }

    public int PageCount => Math.Max(0, _element.PageCount());

    public void SyncWindow(PagerNode owner, int firstPage, int lastPage)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var pages = new List<Element>(Math.Max(0, lastPage - firstPage + 1));
        for (var i = firstPage; i <= lastPage; i++)
        {
            var page = _element.PageContent(i);
            if (_element.KeySelector?.Invoke(i) is { } key)
                page = page with { Key = ElementKey.From(key.ToString()) };

            pages.Add(page);
        }

        var parentIdentity = owner.Identity ?? (_fallbackIdentity ??= new NodeIdentity(null, "__pager__"));
        _reconciler.ReconcileList(owner.Content, pages, firstPage, parentIdentity, _mutator);
    }
}
