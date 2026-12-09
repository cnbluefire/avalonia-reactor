using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 对比新旧 Element 树，算出最小结构变更，通过 INodeMutator 应用到 Node 树。
/// 它不测量、不绘制、不引用 Avalonia。
/// </summary>
public sealed class Reconciler
{
    private readonly NodeFactory _factory;
    private readonly ChildReconciler _children;
    private readonly INodeMutator _defaultMutator;

    public Reconciler(NodeFactory factory, INodeMutator? mutator = null)
    {
        _factory = factory;
        _children = new ChildReconciler(factory);
        _defaultMutator = mutator ?? new NodeMutator();
    }

    /// <summary>用默认 mutator 协调。测试和不关心变更批次的调用方使用这个重载。</summary>
    public Node Reconcile(Node? root, Element element) =>
        Reconcile(root, element, _defaultMutator);

    /// <summary>把本轮结构变更记录到指定的变更集里。</summary>
    public Node Reconcile(Node? root, Element element, INodeMutator mutator)
    {
        if (root is null || !_factory.CanReuse(root, element))
            return Create(element, mutator);

        _factory.Update(root, element);
        ReconcileChildren(root, element, mutator);

        return root;
    }

    private Node Create(Element element, INodeMutator mutator)
    {
        var node = _factory.Create(element);

        if (HasChildren(element))
        {
            _factory.Update(node, element);
            _children.Reconcile(node, ChildrenOf(element), mutator);
        }

        return node;
    }

    static bool HasChildren(Element element) =>
        element is ContainerElement or ScrollElement;

    static IReadOnlyList<Element> ChildrenOf(Element element) => element switch
    {
        ContainerElement container => container.Children,
        ScrollElement scroll => scroll.Children,
        _ => Array.Empty<Element>(),
    };

    void ReconcileChildren(Node node, Element element, INodeMutator mutator)
    {
        if (HasChildren(element))
            _children.Reconcile(node, ChildrenOf(element), mutator);
    }
}
