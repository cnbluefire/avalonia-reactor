using System;

namespace Reactor.Core;

/// <summary>
/// 协调器唯一能调用的结构修改接口。它只认 Node，不认识 Element。
/// </summary>
internal interface INodeMutator
{
    void AddChild(Node parent, Node child, int index = -1);

    void RemoveChild(Node parent, Node child);

    void MoveChild(Node parent, Node child, int index);

    void ReplaceChild(Node parent, Node oldChild, Node newChild);

    void ClearChildren(Node parent);

    void SetVisible(Node node, bool value);

    void SetOpacity(Node node, double value);

    void SetZIndex(Node node, int value);

    void SetHitTestVisible(Node node, bool value);
}

/// <summary>INodeMutator 的默认实现。所有结构修改都会触发脏标记。</summary>
internal sealed class NodeMutator : INodeMutator
{
    public void AddChild(Node parent, Node child, int index = -1)
    {
        if (parent is null)
            throw new ArgumentNullException(nameof(parent));

        if (index < 0 || index > parent.Children.Count)
            index = parent.Children.Count;

        parent.Children.Insert(index, child);
    }

    public void RemoveChild(Node parent, Node child)
    {
        if (parent is null)
            throw new ArgumentNullException(nameof(parent));

        parent.Children.Remove(child);
    }

    public void MoveChild(Node parent, Node child, int index)
    {
        if (parent is null)
            throw new ArgumentNullException(nameof(parent));

        parent.Children.Move(child, index);
    }

    public void ReplaceChild(Node parent, Node oldChild, Node newChild)
    {
        if (parent is null)
            throw new ArgumentNullException(nameof(parent));

        var index = parent.Children.IndexOf(oldChild);
        if (index < 0)
            throw new InvalidOperationException("Old child is not a child of this parent.");

        parent.Children.RemoveAt(index);
        parent.Children.Insert(index, newChild);
    }

    public void ClearChildren(Node parent)
    {
        if (parent is null)
            throw new ArgumentNullException(nameof(parent));

        parent.Children.Clear();
    }

    public void SetVisible(Node node, bool value)
    {
        if (node.IsVisible == value)
            return;

        node.IsVisible = value;
        node.InvalidateDraw();
    }

    public void SetOpacity(Node node, double value)
    {
        value = Math.Clamp(value, 0, 1);
        if (node.Opacity.Equals(value))
            return;

        node.Opacity = value;
        node.InvalidateDraw();
    }

    public void SetZIndex(Node node, int value)
    {
        if (node.ZIndex == value)
            return;

        node.ZIndex = value;
        node.InvalidateDraw();
    }

    public void SetHitTestVisible(Node node, bool value)
    {
        if (node.IsHitTestVisible == value)
            return;

        node.IsHitTestVisible = value;
        node.InvalidateDraw();
    }
}
