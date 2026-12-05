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

    public Reconciler(NodeFactory factory, INodeMutator? mutator = null)
    {
        _factory = factory;
        _children = new ChildReconciler(factory, mutator ?? new NodeMutator());
    }

    public Node Reconcile(Node? root, Element element)
    {
        if (root is null || !_factory.CanReuse(root, element))
            return Create(element);

        _factory.Update(root, element);

        if (element is ContainerElement container)
            _children.Reconcile(root, container.Children);

        return root;
    }

    private Node Create(Element element)
    {
        var node = _factory.Create(element);

        if (element is ContainerElement container)
        {
            _factory.Update(node, element);
            _children.Reconcile(node, container.Children);
        }

        return node;
    }
}
