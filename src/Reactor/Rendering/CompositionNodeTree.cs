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

    /// <summary>当前正在处理（已消费脏旗、未处理完）的节点：异常趟据此恢复脏位（见 Update catch）。</summary>
    private Node? _processingNode;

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

    /// <summary>取节点当前视觉的组合视觉对象（弹窗入场元素滑动等呈现层驱动用；未建/已摘返回 null）。</summary>
    internal global::Avalonia.Rendering.Composition.CompositionVisual? GetVisual(Node node) =>
        _visuals.TryGetValue(node, out var visual) ? visual.Visual : null;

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
        if (Diag.Visual.Enabled || CountProcessed)
        {
            _redrawnByType.Clear();
            _visitedCount = 0;
            _processedCount = 0;
            _prunedCount = 0;
            _unplacedSkips = 0;
        }

        _collectedAnchors.Clear();
        _collectedAnchorSet.Clear();
        var completedPass = false;
        try
        {
            UpdateNode(_root);
            SyncCollectedAnchors();
            completedPass = true;
        }
        catch (Exception ex)
        {
            // 单节点处理抛错不丢更新：把脏标记恢复到抛错节点（其入口消费已清旗、内容录了一半），
            // 并顺祖先链标到根待下趟重试（只标根不够——抛错节点自身旗位已清，重试趟会被剪枝跳过、内容永不补录）。
            (_processingNode ?? _root).MarkSubtreeVisualDirty();
            Diag.Visual.LogThrottled(DiagLevel.Warn, "nodetree-ex", 5000,
                "nodetree sync exception redirtied for retry type={Type}: {Message}", ex.GetType().Name, ex.Message);
        }
        finally
        {
            // 异常中途趟的 _visited 不完整：跳过 Prune（否则未访到的存活节点视觉被误删、
            // 下趟重建的新视觉又因节点自绘仍有效而永不录内容 → 节点变空白）。
            if (completedPass)
                Prune();
        }

        LastProcessedCount = _processedCount;

        if (Diag.Visual.Enabled && _root is PopupNode)
        {
            Diag.Popup.LogInfo(
                "diag-popup-tree root#{Root} processed={Processed} pruned={Pruned} unplacedSkips={Unplaced} visited={Visited}",
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_root),
                _processedCount, _prunedCount, _unplacedSkips, _visitedCount);
        }

        if (Diag.Visual.Enabled && _redrawnByType.Count > 0)
        {
            var total = 0;
            var parts = new List<string>();
            foreach (var (type, count) in _redrawnByType)
            {
                total += count;
                parts.Add($"{type}={count}");
            }

            Diag.Visual.LogThrottled(
                DiagLevel.Info, "nodetree", 500,
                "nodetree root#{Root} redrawn={Redrawn} visited={Visited} processed={Processed} pruned={Pruned} unplacedSkips={Unplaced} {Parts}",
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_root),
                total, _visitedCount, _processedCount, _prunedCount, _unplacedSkips,
                string.Join(" ", parts));
        }
    }

    private readonly Dictionary<string, int> _redrawnByType = new();

    private int _visitedCount;
    private int _processedCount;
    private int _prunedCount;
    private int _unplacedSkips;

    // 本趟更新收集到的浮层锚（遍历全程收集，趟后统一同步阶段消费）：
    // 同步不随渲染遍历的中途状态（剪枝/未排列门/根排除）决定是否发生——发生与否只看锚是否在树上、宿主是否已排列。
    private readonly List<PopupAnchorModifierNode> _collectedAnchors = new();
    private readonly HashSet<PopupAnchorModifierNode> _collectedAnchorSet = new();

    private void CollectAnchor(Node node)
    {
        if (_popupPresenter is null)
            return;

        if (node.Modifiers.Find<PopupAnchorModifierNode>() is { } anchor && _collectedAnchorSet.Add(anchor))
            _collectedAnchors.Add(anchor);
    }

    /// <summary>趟后浮层同步阶段：收集到的锚逐个向呈现器同步（宿主已排列才同步，锚矩形取排列后值；未排列等下一趟排列后更新）。</summary>
    private void SyncCollectedAnchors()
    {
        if (_popupPresenter is null)
            return;

        foreach (var anchor in _collectedAnchors)
        {
            if (anchor.Host is { IsPlaced: true })
                _popupPresenter.SyncPopup(anchor);
        }
    }

    private void UpdateNode(Node node)
    {
        if (!_visited.Add(node))
            return;

        CollectAnchor(node);

        if (Diag.Visual.Enabled)
            _visitedCount++;

        // 撑位节点不生成 CompositionVisual：只占布局空间，视觉同步整棵跳过（无子节点语义上成立，
        // MarkVisitedSubtree 仅为 Prune 存活判定与锚收集——Spacer 亦可挂浮层锚修饰器时锚在父链上收集）。
        if (node.Kind == NodeKind.Spacer)
        {
            MarkVisitedSubtree(node);
            return;
        }

        var existed = _visuals.ContainsKey(node);
        var visual = GetOrCreate(node);

        // 干净子树剪枝：本节点与后代的视觉输入都未变（SubtreeVisualDirty 为假）时整棵跳过，
        // 只补记到访（供 Prune 判定存活）并收集浮层锚（趟后同步阶段用）。视觉同步与浮层同步就此解耦：
        // 剪枝只跳过视觉输入未变的部分，浮层开闭/位置每趟都同步，不依赖脏标记传播到锚点链。
        // 视觉对象刚创建（existed 为假）的节点永远完整处理一轮。
        if (existed && !node.SubtreeVisualDirty)
        {
            if (Diag.Visual.Enabled)
                _prunedCount++;

            MarkVisitedSubtree(node);
            return;
        }

        // 首次排列前不绘制：量测期/树创建期提前到来的同步直接返回（脏标记保留、保活标记补上），
        // 等排列完成后的正式同步一趟绘制到位——多趟量测/失效在此合并成一趟绘制（批次）。
        // 例外：双轴固定尺寸的叶子（FixedSize 策略）尺寸与排列无关，创建即可视为已排列。
        if (!node.IsPlaced && node.MeasurePolicy is not FixedSize { Width: not null, Height: not null })
        {
            _unplacedSkips++;
            MarkVisitedSubtree(node);
            return;
        }

        // 入口消费脏标记：处理期间再被失效会重新置位，留待下一趟（与 flush 重入循环配合）。
        var subtreeDirty = node.SubtreeVisualDirty;
        node.ClearSubtreeVisualDirty();
        _processingNode = node;
        if (Diag.Visual.Enabled || CountProcessed)
            _processedCount++;

        visual.UpdateVisual();

        // 新建视觉无内容（节点刚建/跨树迁移/被 Prune 后重建）：即使节点自绘有效也须录一次，
        // 否则新视觉终生空白（IsSelfDrawValid 是节点侧标记、与视觉对象生死无关）。
        if (!existed || !node.IsSelfDrawValid)
        {
            if (Diag.Visual.Enabled)
            {
                var typeName = node.GetType().Name;
                _redrawnByType[typeName] = _redrawnByType.GetValueOrDefault(typeName) + 1;
            }

            var content = new DrawList();
            var overlay = new DrawList();
            node.DrawSelfSections(content, overlay, _drawContext);
            visual.SetContent(content, overlay, node.Position, node.Size);
        }

        SyncCompositionRef(node, visual);

        var desired = new List<CompositionNodeVisual>(node.Children.Count);
        foreach (var child in node.ZSortedChildren)
        {
            UpdateNode(child);
            if (_visuals.TryGetValue(child, out var childVisual))
                desired.Add(childVisual);
        }

        visual.SyncChildren(desired);

        // 掩膜阴影在后代处理完成后重建（当趟后代快照已最新）；子树有视觉变化时才重算。
        // 重建可能新建阴影子视觉，须补一次 SyncChildren 把它挂上（首趟尤其）。
        if (visual.HasMaskShadowCandidate && subtreeDirty)
        {
            var sources = new List<NodeDrawSnapshot>();
            CollectSubtreeSnapshots(node, sources);
            visual.RebuildMask(sources);
            visual.SyncChildren(desired);
        }

        // 滚动动画恒走快照时钟执行器（UI 线程滚动，2026-12-10 起不再绑组合执行器）：
        // 组合执行器“终值先行写视觉偏移”的服务端插值与快照偏移天然错位一拍，
        // 嵌套飞行与虚拟窗口同步都会因此露白/错行，故滚动整条切回时钟驱动、偏移即画面。
        if (ReferenceEquals(_processingNode, node))
            _processingNode = null;
    }

    /// <summary>把剪枝子树的全部后代补记为已到访（只做存活判定与浮层锚收集，不做任何视觉同步）。</summary>
    private void MarkVisitedSubtree(Node node)
    {
        var stack = new List<Node> { node };
        while (stack.Count > 0)
        {
            var current = stack[^1];
            stack.RemoveAt(stack.Count - 1);
            CollectAnchor(current);
            foreach (var child in current.Children)
            {
                if (_visited.Add(child) && Diag.Visual.Enabled)
                    _visitedCount++;

                stack.Add(child);
            }
        }
    }

    /// <summary>收集子树各节点现有快照（掩膜阴影源；含自身，不含阴影层快照防反馈）。</summary>
    private void CollectSubtreeSnapshots(Node node, List<NodeDrawSnapshot> acc)
    {
        var stack = new List<Node> { node };
        while (stack.Count > 0)
        {
            var current = stack[^1];
            stack.RemoveAt(stack.Count - 1);
            if (_visuals.TryGetValue(current, out var visual))
                visual.CollectSnapshots(acc);
            foreach (var child in current.Children)
                stack.Add(child);
        }
    }

    /// <summary>调试快照用：取节点当前视觉包装（未建为 null）。</summary>
    internal CompositionNodeVisual? GetNodeVisual(Node node) =>
        _visuals.TryGetValue(node, out var visual) ? visual : null;

    /// <summary>调试快照用：全部节点-视觉映射的只读视图。</summary>
    internal IReadOnlyDictionary<Node, CompositionNodeVisual> VisualsForDebug => _visuals;

    private CompositionNodeVisual GetOrCreate(Node node)
    {
        if (!_visuals.TryGetValue(node, out var visual))
        {
            visual = new CompositionNodeVisual(_compositor, node);
            _visuals[node] = visual;
        }

        return visual;
    }

    /// <summary>收集子树内的全部浮层锚点修饰节点（文档序；供关窗级联与树消亡全清共用遍历）。</summary>
    internal static void CollectAnchors(Node subtree, List<PopupAnchorModifierNode> acc)
    {
        if (subtree.Modifiers.Find<PopupAnchorModifierNode>() is { } anchor)
            acc.Add(anchor);

        foreach (var child in subtree.Children)
            CollectAnchors(child, acc);
    }

    /// <summary>
    /// 树消亡全清（宿主脱离视觉树时调用）：本树内全部锚点会话硬终止。
    /// 窗口关闭后本树不会再被 Update，Prune 的逐节点关闭永远等不到——消亡本身才是确定事件。
    /// </summary>
    internal void CloseAllAnchors()
    {
        if (_root is null || _popupPresenter is null)
            return;

        var anchors = new List<PopupAnchorModifierNode>();
        CollectAnchors(_root, anchors);
        foreach (var anchor in anchors)
            _popupPresenter.ClosePopup(anchor);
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
            if (node.Modifiers.Find<PopupAnchorModifierNode>() is { } popupAnchor && _popupPresenter is not null)
                _popupPresenter.ClosePopup(popupAnchor);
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
