using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 专门对比子元素列表。有 Key 时按 Key 复用；没有 Key 时按位置和类型复用。
/// 它只处理子节点顺序和结构，不处理单个元素的属性。
/// </summary>
public sealed class ChildReconciler
{
    private readonly NodeFactory _factory;
    private readonly INodeMutator _mutator;

    public ChildReconciler(NodeFactory factory, INodeMutator mutator)
    {
        _factory = factory;
        _mutator = mutator;
    }

    public void Reconcile(Node parent, IReadOnlyList<Element> elements)
    {
        var oldChildren = parent.Children.ToList();
        var usedOld = new HashSet<Node>();
        var desired = new List<Node>(elements.Count);

        for (var index = 0; index < elements.Count; index++)
        {
            var element = elements[index];
            var oldNode = FindReusable(oldChildren, usedOld, element, index);

            Node node;
            if (oldNode != null)
            {
                usedOld.Add(oldNode);
                node = _factory.CanReuse(oldNode, element)
                    ? oldNode
                    : _factory.Create(element);

                if (!ReferenceEquals(node, oldNode))
                    _mutator.ReplaceChild(parent, oldNode, node);
            }
            else
            {
                node = _factory.Create(element);
                _mutator.AddChild(parent, node);
            }

            _factory.Update(node, element);

            if (element is ContainerElement container)
                Reconcile(node, container.Children);

            desired.Add(node);
        }

        foreach (var oldNode in oldChildren)
        {
            if (!usedOld.Contains(oldNode) && ReferenceEquals(oldNode.Parent, parent))
                _mutator.RemoveChild(parent, oldNode);
        }

        for (var index = 0; index < desired.Count; index++)
        {
            if (!ReferenceEquals(parent.Children[index], desired[index]))
                _mutator.MoveChild(parent, desired[index], index);
        }
    }

    private Node? FindReusable(
        IReadOnlyList<Node> oldChildren,
        HashSet<Node> usedOld,
        Element element,
        int index)
    {
        if (element.Key is { } key)
        {
            return oldChildren.FirstOrDefault(node =>
                !usedOld.Contains(node) &&
                string.Equals(node.Tag as string, key.Value, StringComparison.Ordinal) &&
                _factory.CanReuse(node, element));
        }

        if (index < oldChildren.Count)
        {
            var candidate = oldChildren[index];
            if (!usedOld.Contains(candidate) && _factory.CanReuse(candidate, element))
                return candidate;
        }

        return null;
    }
}
