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
internal sealed class CompositionNodeTree
{
    private readonly Compositor _compositor;
    private readonly DrawContext _drawContext;
    private readonly IPopupPresenter? _popupPresenter;
    private readonly Dictionary<Node, CompositionNodeVisual> _visuals = new();
    private readonly HashSet<Node> _visited = new();

    // 节点 → 已绑定的合成引用：引用换绑/节点摘除时解绑（停播并清目标），不留悬挂引用。
    private readonly Dictionary<Node, CompositionRef> _boundRefs = new();

    private Node? _root;
    private CompositionNodeVisual? _rootVisual;

    public CompositionNodeTree(Compositor compositor, DrawContext? drawContext = null, IPopupPresenter? popupPresenter = null)
    {
        _compositor = compositor ?? throw new ArgumentNullException(nameof(compositor));
        _drawContext = drawContext ?? new DrawContext();
        _popupPresenter = popupPresenter;
    }

    public CompositionNodeVisual? RootVisual => _rootVisual;

    public void SetRoot(Node? root)
    {
        _root = root;
        _rootVisual = root is null ? null : GetOrCreate(root);
    }

    /// <summary>是否统计处理节点数（帧浮层据此跳过空趟；诊断模式恒统计）。</summary>
    internal bool CountProcessed { get; set; }

    /// <summary>最近一趟实际处理（非剪枝）的节点数；未开启统计时无意义。</summary>
    internal int LastProcessedCount { get; private set; }

    /// <summary>
    /// 同步布局后的 Node 树。可在每次测量/摆放后调用；未失效的 Node 不会重录内容。
    /// </summary>
    public void Update()
    {
        if (_root is null || _rootVisual is null)
            return;

        _visited.Clear();
        if (ScrollDiagnostics.Enabled || CountProcessed)
        {
            _redrawnByType.Clear();
            _visitedCount = 0;
            _processedCount = 0;
            _prunedCount = 0;
        }

        UpdateNode(_root);
        Prune();
        LastProcessedCount = _processedCount;

        if (ScrollDiagnostics.Enabled && _redrawnByType.Count > 0)
        {
            var total = 0;
            var parts = new List<string>();
            foreach (var (type, count) in _redrawnByType)
            {
                total += count;
                parts.Add($"{type}={count}");
            }

            ScrollDiagnostics.LogThrottled(
                "nodetree",
                $"[nodetree] redrawn={total} visited={_visitedCount} processed={_processedCount} pruned={_prunedCount} {string.Join(" ", parts)}");
        }
    }

    private readonly Dictionary<string, int> _redrawnByType = new();

    private int _visitedCount;
    private int _processedCount;
    private int _prunedCount;

    private void UpdateNode(Node node)
    {
        if (!_visited.Add(node))
            return;

        if (ScrollDiagnostics.Enabled)
            _visitedCount++;

        var existed = _visuals.ContainsKey(node);
        var visual = GetOrCreate(node);

        // 干净子树剪枝：本节点与后代的视觉输入都未变（SubtreeVisualDirty 为假）时整棵跳过，
        // 只补记到访供 Prune 判定存活。Popup 节点例外——SyncPopup 依赖锚点实时位置，必须每趟同步。
        // 视觉对象刚创建（existed 为假）的节点永远完整处理一轮。
        if (existed && !node.SubtreeVisualDirty && node is not PopupNode)
        {
            if (ScrollDiagnostics.Enabled)
                _prunedCount++;

            MarkVisitedSubtree(node);
            return;
        }

        // 入口消费脏标记：处理期间再被失效会重新置位，留待下一趟（与 flush 重入循环配合）。
        node.ClearSubtreeVisualDirty();
        if (ScrollDiagnostics.Enabled || CountProcessed)
            _processedCount++;

        visual.UpdateVisual();

        if (!node.IsSelfDrawValid)
        {
            if (ScrollDiagnostics.Enabled)
            {
                var typeName = node.GetType().Name;
                _redrawnByType[typeName] = _redrawnByType.GetValueOrDefault(typeName) + 1;
            }

            var content = new DrawList();
            var overlay = new DrawList();
            node.DrawSelfSections(content, overlay, _drawContext);
            visual.SetContent(content, overlay, node.Position, node.Size);
        }

        if (node is PopupNode popup && _popupPresenter is not null && !ReferenceEquals(node, _root))
        {
            // 浮层拦截：内容改由独立弹窗树承载，宿主树只保留空视觉占位并同步呈现状态。
            // 本树的根就是浮层节点本身时（弹窗树内渲染根）不再拦截、正常建视觉；
            // 其余情况（含浮层打开期间）都进呈现器同步：开关沿与锚点位置都靠这里更新，
            // 用 IsPopupRoot 判会把打开期间的宿主同步全跳过、关窗后标记不清又让重开无人同步。
            var firstAssign = popup.Presenter is null;
            popup.Presenter ??= _popupPresenter;
            if (firstAssign)
            {
                // 呈现器赋值前宿主量测走的是内联分支（按内容占位），赋值后须触发重量测走零占位，
                // 否则已量测的面板高度会留在宿主布局里把后方内容顶下去，直到下次无关量测才恢复。
                popup.InvalidateMeasure();
            }

            _popupPresenter.SyncPopup(popup);
            visual.SyncChildren(new List<CompositionNodeVisual>());
            return;
        }

        SyncCompositionRef(node, visual);

        var desired = new List<CompositionNodeVisual>(node.Children.Count);
        foreach (var child in node.ZSortedChildren)
        {
            UpdateNode(child);
            desired.Add(_visuals[child]);
        }

        visual.SyncChildren(desired);

        // 滚动动画恒走快照时钟执行器（UI 线程滚动，2026-12-10 起不再绑组合执行器）：
        // 组合执行器“终值先行写视觉偏移”的服务端插值与快照偏移天然错位一拍，
        // 嵌套飞行与虚拟窗口同步都会因此露白/错行，故滚动整条切回时钟驱动、偏移即画面。
    }

    /// <summary>把剪枝子树的全部后代补记为已到访（只做存活判定，不做任何视觉同步）。</summary>
    private void MarkVisitedSubtree(Node node)
    {
        var stack = new List<Node> { node };
        while (stack.Count > 0)
        {
            var current = stack[^1];
            stack.RemoveAt(stack.Count - 1);
            foreach (var child in current.Children)
            {
                if (_visited.Add(child) && ScrollDiagnostics.Enabled)
                    _visitedCount++;

                stack.Add(child);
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
        {
            _visuals.Remove(node);
            UnbindCompositionRef(node);
            if (node is PopupNode popup && _popupPresenter is not null)
                _popupPresenter.ClosePopup(popup);
        }
    }

    /// <summary>同步节点的合成引用绑定：引用变化时先解绑旧引用（停播），再把当前节点的视觉绑给新引用。</summary>
    private void SyncCompositionRef(Node node, CompositionNodeVisual visual)
    {
        var desired = node.Modifiers.Find<CompositionRefModifierNode>()?.Ref;
        _boundRefs.TryGetValue(node, out var bound);
        if (ReferenceEquals(desired, bound))
        {
            // 先通知尺寸变化（回调可据此重配置尺寸相关的动画），后兑现枢轴比例
            // （引用声明了枢轴比例时归同步所有，每趟按当前尺寸落回；挂载可能早于量测）。
            desired?.NotifyResized(visual.Visual);
            desired?.ApplyPivotFraction(visual.Visual);
            return;
        }

        UnbindCompositionRef(node);
        if (desired is not null)
        {
            desired.BindVisual(visual.Visual);
            desired.ApplyPivotFraction(visual.Visual);
            _boundRefs[node] = desired;
        }
    }

    private void UnbindCompositionRef(Node node)
    {
        if (_boundRefs.TryGetValue(node, out var bound))
        {
            bound.UnbindVisual();
            _boundRefs.Remove(node);
        }
    }
}
