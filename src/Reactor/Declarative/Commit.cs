using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 一次协调产生的结构变更集合。它把每次修改立即转发给底层 mutator，
/// 保证协调器在记录变更的同时还能读到最新的树；同时统计“这次动了哪些节点”，
/// 让宿主在整轮协调结束后统一触发一次布局/重绘。它不跨帧保留。
/// </summary>
internal sealed class Commit : INodeMutator
{
    private readonly INodeMutator _target;
    private readonly HashSet<Node> _touched = new();
    private int _count;

    public Commit(INodeMutator? target = null)
    {
        _target = target ?? new NodeMutator();
    }

    /// <summary>本轮实际发生的变更条数。属性没变化时不会计入。</summary>
    public int Count => _count;

    public bool IsDirty => _count > 0;

    /// <summary>本轮被修改过的父节点和子节点，供布局/重绘阶段按需遍历。</summary>
    public IReadOnlyCollection<Node> TouchedNodes => _touched;

    public void AddChild(Node parent, Node child, int index = -1)
    {
        _target.AddChild(parent, child, index);
        _count++;
        Record(parent);
        Record(child);
    }

    public void RemoveChild(Node parent, Node child)
    {
        _target.RemoveChild(parent, child);
        _count++;
        Record(parent);
        Record(child);
    }

    public void MoveChild(Node parent, Node child, int index)
    {
        _target.MoveChild(parent, child, index);
        _count++;
        Record(parent);
        Record(child);
    }

    public void ReplaceChild(Node parent, Node oldChild, Node newChild)
    {
        _target.ReplaceChild(parent, oldChild, newChild);
        _count++;
        Record(parent);
        Record(oldChild);
        Record(newChild);
    }

    public void ClearChildren(Node parent)
    {
        _target.ClearChildren(parent);
        _count++;
        Record(parent);
    }

    public void SetVisible(Node node, bool value)
    {
        if (node.IsVisible == value)
            return;

        _target.SetVisible(node, value);
        _count++;
        Record(node);
    }

    public void SetOpacity(Node node, double value)
    {
        value = Math.Clamp(value, 0, 1);
        if (node.Opacity.Equals(value))
            return;

        _target.SetOpacity(node, value);
        _count++;
        Record(node);
    }

    public void SetZIndex(Node node, int value)
    {
        if (node.ZIndex == value)
            return;

        _target.SetZIndex(node, value);
        _count++;
        Record(node);
    }

    public void SetHitTestVisible(Node node, bool value)
    {
        if (node.IsHitTestVisible == value)
            return;

        _target.SetHitTestVisible(node, value);
        _count++;
        Record(node);
    }

    private void Record(Node node) => _touched.Add(node);
}
