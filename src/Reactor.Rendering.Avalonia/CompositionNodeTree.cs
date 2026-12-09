using System;
using System.Collections.Generic;
using Avalonia.Rendering.Composition;
using Reactor.Core;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 把一棵 <see cref="Node"/> 树同步成一棵 <see cref="CompositionNodeVisual"/> 树。
///
/// 职责：
/// <list type="bullet">
/// <item>按 Node 身份复用视觉对象，不每帧重建 CompositionVisual；</item>
/// <item>按 <see cref="Node.ZSortedChildren"/> 同步子视觉顺序；</item>
/// <item>只对 <see cref="Node.IsSelfDrawValid"/> 为 false 的 Node 重录自身内容。</item>
/// </list>
///
/// Core 的布局/命中不在这里；这里只负责把已完成的 Node 状态翻译成 Composition。
/// </summary>
public sealed class CompositionNodeTree
{
    private readonly Compositor _compositor;
    private readonly DrawContext _drawContext;
    private readonly Dictionary<Node, CompositionNodeVisual> _visuals = new();
    private readonly HashSet<Node> _visited = new();

    private Node? _root;
    private CompositionNodeVisual? _rootVisual;

    public CompositionNodeTree(Compositor compositor, DrawContext? drawContext = null)
    {
        _compositor = compositor ?? throw new ArgumentNullException(nameof(compositor));
        _drawContext = drawContext ?? new DrawContext();
    }

    public CompositionNodeVisual? RootVisual => _rootVisual;

    public void SetRoot(Node? root)
    {
        _root = root;
        _rootVisual = root is null ? null : GetOrCreate(root);
    }

    /// <summary>
    /// 同步布局后的 Node 树。可在每次测量/摆放后调用；未失效的 Node 不会重录内容。
    /// </summary>
    public void Update()
    {
        if (_root is null || _rootVisual is null)
            return;

        _visited.Clear();
        UpdateNode(_root);
        Prune();
    }

    private void UpdateNode(Node node)
    {
        if (!_visited.Add(node))
            return;

        var visual = GetOrCreate(node);
        visual.UpdateVisual();

        if (!node.IsSelfDrawValid)
        {
            var content = new DrawList();
            var overlay = new DrawList();
            node.DrawSelfSections(content, overlay, _drawContext);
            visual.SetContent(content, overlay, node.Position, node.Size);
        }

        var desired = new List<CompositionNodeVisual>(node.Children.Count);
        foreach (var child in node.ZSortedChildren)
        {
            UpdateNode(child);
            desired.Add(_visuals[child]);
        }

        visual.SyncChildren(desired);

        // 滚动容器（含虚拟列表）：把内容视觉的偏移动画执行器绑到滚动状态的动画值上（惯性飞行走组合层）。
        // 虚拟列表 opt-out（UseCompositionExecutor=false）：终值先行写视觉偏移会与窗口快照同步错位（快速飞行露白/错行）。
        if (node is IScrollViewport viewport && viewport.UseCompositionExecutor && desired.Count == 1)
        {
            var animatable = viewport.State.Animatable;
            if (animatable.Executor is not CompositionAnimatableExecutor current ||
                !ReferenceEquals(current.Visual, desired[0].Visual))
            {
                animatable.Executor = new CompositionAnimatableExecutor(desired[0].Visual, viewport.Orientation);
            }
        }
    }

    private CompositionNodeVisual GetOrCreate(Node node)
    {
        if (!_visuals.TryGetValue(node, out var visual))
        {
            visual = new CompositionNodeVisual(_compositor, node);
            _visuals[node] = visual;
        }

        return visual;
    }

    private void Prune()
    {
        if (_visuals.Count == _visited.Count)
            return;

        List<Node>? dead = null;
        foreach (var node in _visuals.Keys)
        {
            if (_visited.Contains(node))
                continue;

            dead ??= new List<Node>();
            dead.Add(node);
        }

        if (dead is null)
            return;

        foreach (var node in dead)
            _visuals.Remove(node);
    }
}
