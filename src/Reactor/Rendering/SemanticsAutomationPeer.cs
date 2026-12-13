using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Reactor.Core;
using AvaloniaPoint = Avalonia.Point;
using AvaloniaRect = Avalonia.Rect;
using AvaloniaToggleState = Avalonia.Automation.Provider.ToggleState;
using AvaloniaExpandCollapseState = Avalonia.Automation.ExpandCollapseState;
using AvaloniaScrollAmount = Avalonia.Automation.Provider.ScrollAmount;
using CoreToggleableState = Reactor.Core.ToggleableState;
using CoreSelectionMode = Reactor.Core.SelectionMode;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// Avalonia/UIA 语义桥。
///
/// Core 的 <see cref="SemanticsOwner"/> 只描述合并后的语义树；本类把树推给
/// <see cref="SemanticsAutomationPeer"/>，由后者按 <see cref="SemanticsNode"/> 生成
/// UIA 片段。它是 <see cref="ISemanticsBridge"/> 的 Avalonia 实现，测试可以换成 mock。
///
/// 注意：子 peer 继承 <see cref="ControlAutomationPeer"/>，并把 Owner 指向
/// <see cref="CompositionRoot"/>。这样 <c>GetBoundingRectangle</c> 能复用 Avalonia
/// 的“根视觉坐标 → 屏幕坐标”换算；代价是 peer 会订阅宿主属性事件，因此这里按
/// 语义节点 ID 缓存 peer，避免每次排列都新建。节点从语义树消失时，缓存会释放对应
/// peer 并断开它的父链，防止平台侧继续导航到已经失效的元素。
/// </summary>
internal sealed class AvaloniaSemanticsBridge : ISemanticsBridge
{
    private readonly Dictionary<int, SemanticsNodePeer> _peers = new();
    private SemanticsAutomationPeer? _rootPeer;

    public AvaloniaSemanticsBridge(CompositionRoot host)
    {
        Host = host;
    }

    public CompositionRoot Host { get; }

    /// <summary>当前合并树快照；peer 每次取子节点/属性时读取它。</summary>
    public SemanticsNode? Root { get; private set; }

    /// <summary>当前缓存的子 peer 数量；供测试确认删除节点后缓存被回收。</summary>
    internal int PeerCount => _peers.Count;

    public void OnSemanticsChanged(SemanticsOwner owner)
    {
        Root = owner.Root;

        // 已删除的语义节点不再保留 peer 引用。
        var alive = new HashSet<int>();
        foreach (var node in owner.AllNodes)
            alive.Add(node.Id);

        var removed = new List<int>();
        foreach (var pair in _peers)
        {
            if (!alive.Contains(pair.Key))
                removed.Add(pair.Key);
        }

        foreach (var id in removed)
        {
            if (_peers.Remove(id, out var peer))
                peer.Detach();
        }

        foreach (var node in owner.AllNodes)
        {
            if (_peers.TryGetValue(node.Id, out var peer))
                peer.UpdateNode(node);
        }

        _rootPeer?.RefreshFromSemantics();
    }

    internal void AttachRootPeer(SemanticsAutomationPeer peer) => _rootPeer = peer;

    internal SemanticsNodePeer GetOrCreatePeer(SemanticsNode node)
    {
        if (_peers.TryGetValue(node.Id, out var peer))
        {
            peer.UpdateNode(node);
            return peer;
        }

        peer = new SemanticsNodePeer(Host, node, this);
        _peers[node.Id] = peer;
        return peer;
    }
}

/// <summary>
/// 宿主 <see cref="CompositionRoot"/> 的自动化 peer。它代表整棵语义树的根，
/// 子节点来自合并树的顶层节点。
/// </summary>
internal sealed class SemanticsAutomationPeer : ControlAutomationPeer
{
    private readonly AvaloniaSemanticsBridge _bridge;
    private SemanticsPeerSnapshot _snapshot;
    private int[] _childIds = Array.Empty<int>();

    public SemanticsAutomationPeer(CompositionRoot owner, AvaloniaSemanticsBridge bridge)
        : base(owner)
    {
        _bridge = bridge;
        bridge.AttachRootPeer(this);

        _snapshot = SemanticsPeerSnapshot.Capture(bridge.Root);
        _childIds = SemanticsPeerSnapshot.ChildIds(bridge.Root);
    }

    /// <summary>语义树重建后刷新根 peer：属性变化发事件，子节点集合变化才重发结构事件。</summary>
    public void RefreshFromSemantics()
    {
        var previous = _snapshot;
        _snapshot = SemanticsPeerSnapshot.Capture(_bridge.Root);
        SemanticsPeerSnapshot.RaiseChanges(this, previous, _snapshot);

        var childIds = SemanticsPeerSnapshot.ChildIds(_bridge.Root);
        if (!childIds.SequenceEqual(_childIds))
        {
            _childIds = childIds;
            InvalidateChildren();
        }
    }

    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore()
    {
        var root = _bridge.Root;
        if (root is null || root.Children.Count == 0)
            return null;

        var children = new List<AutomationPeer>(root.Children.Count);
        foreach (var child in root.Children)
            children.Add(_bridge.GetOrCreatePeer(child));

        return children;
    }

    protected override string? GetNameCore() =>
        SemanticsFormatting.Name(_bridge.Root) ?? base.GetNameCore();

    protected override AutomationControlType GetAutomationControlTypeCore() =>
        SemanticsFormatting.ControlType(_bridge.Root, isRoot: true);

    protected override string GetClassNameCore() => "CompositionRoot";

    protected override string? GetAutomationIdCore() =>
        SemanticsFormatting.AutomationId(_bridge.Root) ?? base.GetAutomationIdCore();

    protected override bool IsEnabledCore() => true;
}

/// <summary>
/// 一个 <see cref="SemanticsNode"/> 的 UIA peer。角色、名称、状态、边界和 provider
/// 都直接来自语义配置，不依赖 Control 树。
///
/// 实现的 provider 只在语义里真的有对应属性时才由 <see cref="GetProviderCore"/> 暴露：
/// <list type="bullet">
/// <item><c>OnClick</c> → <see cref="IInvokeProvider"/>；</item>
/// <item><c>ToggleableState</c> → <see cref="IToggleProvider"/>；</item>
/// <item><c>Selected</c> → <see cref="ISelectionItemProvider"/>；</item>
/// <item><c>Expanded</c> → <see cref="IExpandCollapseProvider"/>。</item>
/// </list>
/// </summary>
internal sealed class SemanticsNodePeer : ControlAutomationPeer,
    IInvokeProvider,
    IToggleProvider,
    ISelectionItemProvider,
    ISelectionProvider,
    IExpandCollapseProvider,
    IScrollProvider,
    IValueProvider,
    IRangeValueProvider
{
    private readonly AvaloniaSemanticsBridge _bridge;
    private readonly int _id;
    private SemanticsPeerSnapshot _snapshot;
    private int[] _childIds;

    public SemanticsNodePeer(Control owner, SemanticsNode node, AvaloniaSemanticsBridge bridge)
        : base(owner)
    {
        _bridge = bridge;
        Node = node;
        _id = node.Id;
        _snapshot = SemanticsPeerSnapshot.Capture(node);
        _childIds = SemanticsPeerSnapshot.ChildIds(node);
    }

    public SemanticsNode Node { get; private set; }

    /// <summary>语义树里稳定的节点 ID；peer 也按它缓存。</summary>
    public int Id => _id;

    /// <summary>
    /// 是否有任一轴的滚动语义并且有 <c>ScrollBy</c> 动作；两者都有才暴露
    /// <see cref="IScrollProvider"/>。这和 Compose 只在同时存在
    /// <c>ScrollAxisRange</c> 与 <c>ScrollBy</c> 时才标记可滚动一致。
    /// </summary>
    internal bool IsScrollProvider =>
        (Node.Config.Contains(SemanticsProperties.HorizontalScrollAxisRange) ||
         Node.Config.Contains(SemanticsProperties.VerticalScrollAxisRange)) &&
        Node.Config.Contains(SemanticsProperties.ScrollBy);

    /// <summary>是否是选择容器；有才暴露 <see cref="ISelectionProvider"/>。</summary>
    internal bool IsSelectionContainer =>
        SemanticsFormatting.EffectiveSelectionMode(Node) != CoreSelectionMode.None;

    /// <summary>
    /// 是否暴露 Value 模式：文本框角色或有可编辑文本键才暴露（静态 Text 标签不暴露）。
    /// </summary>
    internal bool IsValueProvider =>
        Node.Config.Get(SemanticsProperties.Role) == SemanticsRole.TextField ||
        Node.Config.Contains(SemanticsProperties.EditableText);

    /// <summary>
    /// 是否暴露 RangeValue 模式：有范围进度信息才暴露（滑杆）；只读与否由 SetProgress 是否存在决定。
    /// </summary>
    internal bool IsRangeValueProvider =>
        Node.Config.Contains(SemanticsProperties.ProgressBarRangeInfo);

    /// <summary>语义快照更新：发属性变化事件，只有子节点集合变化时才刷新结构。</summary>
    internal void UpdateNode(SemanticsNode node)
    {
        var previous = _snapshot;
        Node = node;
        _snapshot = SemanticsPeerSnapshot.Capture(node);
        SemanticsPeerSnapshot.RaiseChanges(this, previous, _snapshot);

        var childIds = SemanticsPeerSnapshot.ChildIds(node);
        if (!childIds.SequenceEqual(_childIds))
        {
            _childIds = childIds;
            InvalidateChildren();
        }
    }

    /// <summary>节点已从语义树移除：断开父链，避免平台仍能向上导航到失效元素。</summary>
    internal void Detach()
    {
        TrySetParent(null);
        _childIds = Array.Empty<int>();
    }

    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore()
    {
        if (Node.Children.Count == 0)
            return null;

        var children = new List<AutomationPeer>(Node.Children.Count);
        foreach (var child in Node.Children)
            children.Add(_bridge.GetOrCreatePeer(child));

        return children;
    }

    protected override string? GetNameCore() => SemanticsFormatting.Name(Node);

    protected override string? GetHelpTextCore() =>
        Node.Config.Get(SemanticsProperties.StateDescription);

    protected override string? GetItemStatusCore() =>
        Node.Config.Get(SemanticsProperties.StateDescription);

    protected override int GetHeadingLevelCore() =>
        Node.Config.Get(SemanticsProperties.Heading) ? 1 : 0;

    protected override string? GetAutomationIdCore() => SemanticsFormatting.AutomationId(Node);

    protected override AutomationControlType GetAutomationControlTypeCore() =>
        SemanticsFormatting.ControlType(Node, isRoot: false);

    protected override AutomationControlType GetControlTypeOverrideCore() =>
        GetAutomationControlTypeCore();

    protected override string GetClassNameCore() => "ReactorSemanticsNode";

    protected override string GetClassNameOverrideCore() => GetClassNameCore();

    protected override AvaloniaRect GetBoundingRectangleCore()
    {
        var bounds = Node.BoundsInRoot;
        var root = TopLevel.GetTopLevel(Owner);

        if (root is null)
            return new AvaloniaRect(bounds.X, bounds.Y, bounds.Width, bounds.Height);

        var offset = Owner.TranslatePoint(new AvaloniaPoint(0, 0), root);
        var x = offset?.X ?? 0;
        var y = offset?.Y ?? 0;
        return new AvaloniaRect(bounds.X + x, bounds.Y + y, bounds.Width, bounds.Height);
    }

    protected override bool IsEnabledCore() =>
        !Node.Config.TryGet(SemanticsProperties.Enabled, out var enabled) || enabled;

    protected override bool IsKeyboardFocusableCore() =>
        Node.Config.Get(SemanticsProperties.Focusable) ||
        Node.Config.Contains(SemanticsProperties.OnClick);

    protected override bool HasKeyboardFocusCore() =>
        Node.Config.Get(SemanticsProperties.Focused);

    protected override bool IsContentElementCore() => true;

    protected override bool IsContentElementOverrideCore() => true;

    protected override bool IsControlElementCore() => true;

    protected override bool IsControlElementOverrideCore() => true;

    protected override bool IsOffscreenCore()
    {
        var bounds = Node.BoundsInRoot;
        return bounds.Width <= 0 || bounds.Height <= 0;
    }

    protected override void SetFocusCore()
    {
        if (Node.LayoutNode is { } layoutNode)
            _bridge.Host.FocusOwner?.RequestFocus(layoutNode);
    }

    protected override bool ShowContextMenuCore() => false;

    protected override void BringIntoViewCore()
    {
        if (Node.LayoutNode is { } layoutNode)
            ScrollBehavior.BringIntoViewNode(layoutNode);
    }

    protected override string? GetAcceleratorKeyCore() => null;

    protected override string? GetAccessKeyCore() => null;

    protected override AutomationPeer? GetLabeledByCore() => null;

    protected override object? GetProviderCore(Type providerType)
    {
        if (providerType == typeof(IInvokeProvider))
            return HasOnClick ? this : null;

        if (providerType == typeof(IToggleProvider))
            return Node.Config.Contains(SemanticsProperties.ToggleableState) ? this : null;

        if (providerType == typeof(ISelectionItemProvider))
            return Node.Config.Contains(SemanticsProperties.Selected) ? this : null;

        if (providerType == typeof(IExpandCollapseProvider))
            return Node.Config.Contains(SemanticsProperties.Expanded) ? this : null;

        if (providerType == typeof(IScrollProvider))
            return IsScrollProvider ? this : null;

        if (providerType == typeof(ISelectionProvider))
            return IsSelectionContainer ? this : null;

        if (providerType == typeof(IValueProvider))
            return IsValueProvider ? this : null;

        if (providerType == typeof(IRangeValueProvider))
            return IsRangeValueProvider ? this : null;

        return base.GetProviderCore(providerType);
    }

    private bool HasOnClick =>
        Node.Config.TryGet(SemanticsProperties.OnClick, out var onClick) && onClick is not null;

    private bool TryInvokeClick()
    {
        if (!Node.Config.TryGet(SemanticsProperties.OnClick, out var onClick) ||
            onClick is null ||
            !IsEnabled())
        {
            return false;
        }

        onClick();
        return true;
    }

    void IInvokeProvider.Invoke() => TryInvokeClick();

    AvaloniaToggleState IToggleProvider.ToggleState =>
        SemanticsPeerSnapshot.MapToggleState(Node.Config.Get(SemanticsProperties.ToggleableState));

    void IToggleProvider.Toggle() => TryInvokeClick();

    bool ISelectionItemProvider.IsSelected =>
        Node.Config.Get(SemanticsProperties.Selected);

    /// <summary>
    /// 沿语义树向上找最近的选择容器：带 <c>SelectionMode</c>（非 None）或
    /// <c>SelectableGroup</c> 的祖先。找不到就返回 null，不编造容器。
    /// </summary>
    ISelectionProvider? ISelectionItemProvider.SelectionContainer
    {
        get
        {
            for (var ancestor = Node.Parent; ancestor is not null; ancestor = ancestor.Parent)
            {
                if (SemanticsFormatting.IsSelectionContainer(ancestor))
                    return _bridge.GetOrCreatePeer(ancestor) as ISelectionProvider;
            }

            return null;
        }
    }

    void ISelectionItemProvider.Select() => TryInvokeClick();

    void ISelectionItemProvider.AddToSelection()
    {
        if (!IsEnabled())
            return;

        if (Node.Config.TryGet(SemanticsProperties.OnAddToSelection, out var action) &&
            action is not null)
        {
            action();
            return;
        }

        throw new InvalidOperationException(
            "节点没有 OnAddToSelection 语义动作。Compose 也没有多选动作；" +
            "请显式设置 SemanticsProperties.OnAddToSelection。");
    }

    void ISelectionItemProvider.RemoveFromSelection()
    {
        if (!IsEnabled())
            return;

        if (Node.Config.TryGet(SemanticsProperties.OnRemoveFromSelection, out var action) &&
            action is not null)
        {
            action();
            return;
        }

        throw new InvalidOperationException(
            "节点没有 OnRemoveFromSelection 语义动作。Compose 也没有多选动作；" +
            "请显式设置 SemanticsProperties.OnRemoveFromSelection。");
    }

    /// <summary>
    /// 选择容器是否允许同时选中多项。Compose 没有 <c>SelectionMode</c>；
    /// 这里由显式扩展键决定，未设置时 <c>SelectableGroup</c> 视为单选。
    /// </summary>
    bool ISelectionProvider.CanSelectMultiple =>
        SemanticsFormatting.EffectiveSelectionMode(Node) == CoreSelectionMode.Multiple;

    /// <summary>
    /// 是否必须至少选中一项。Compose 的语义树没有这个信息，UIA 侧固定为 false，
    /// 避免把“未知”猜成“必需”。
    /// </summary>
    bool ISelectionProvider.IsSelectionRequired => false;

    /// <summary>返回当前子树里所有 <c>Selected = true</c> 的项；嵌套选择容器各自管理自己。</summary>
    IReadOnlyList<AutomationPeer> ISelectionProvider.GetSelection() => GetSelectionPeers();

    internal IReadOnlyList<AutomationPeer> GetSelectionPeers()
    {
        var selected = new List<AutomationPeer>();
        CollectSelected(Node, selected);
        return selected;
    }

    private void CollectSelected(SemanticsNode parent, List<AutomationPeer> selected)
    {
        foreach (var child in parent.Children)
        {
            // 嵌套选择容器自己会暴露 ISelectionProvider，不要把它的项算到外层。
            if (SemanticsFormatting.IsSelectionContainer(child))
                continue;

            if (child.Config.Get(SemanticsProperties.Selected))
                selected.Add(_bridge.GetOrCreatePeer(child));

            CollectSelected(child, selected);
        }
    }

    bool IScrollProvider.HorizontallyScrollable =>
        SemanticsFormatting.HorizontalScrollMetrics(Node).Scrollable;

    double IScrollProvider.HorizontalScrollPercent =>
        SemanticsFormatting.HorizontalScrollMetrics(Node).ScrollPercent;

    double IScrollProvider.HorizontalViewSize =>
        SemanticsFormatting.HorizontalScrollMetrics(Node).ViewSize;

    bool IScrollProvider.VerticallyScrollable =>
        SemanticsFormatting.VerticalScrollMetrics(Node).Scrollable;

    double IScrollProvider.VerticalScrollPercent =>
        SemanticsFormatting.VerticalScrollMetrics(Node).ScrollPercent;

    double IScrollProvider.VerticalViewSize =>
        SemanticsFormatting.VerticalScrollMetrics(Node).ViewSize;

    void IScrollProvider.Scroll(
        AvaloniaScrollAmount horizontalAmount,
        AvaloniaScrollAmount verticalAmount)
    {
        if (!IsEnabled())
            return;

        var scrollBy = GetScrollByAction();
        if (scrollBy is null)
            return;

        var dx = ScrollDelta(Node, horizontal: true, horizontalAmount);
        var dy = ScrollDelta(Node, horizontal: false, verticalAmount);
        if (dx == 0 && dy == 0)
            return;

        scrollBy(dx, dy);
    }

    void IScrollProvider.SetScrollPercent(double horizontalPercent, double verticalPercent)
    {
        if (!IsEnabled())
            return;

        var scrollBy = GetScrollByAction();
        if (scrollBy is null)
            return;

        var dx = ScrollPercentDelta(Node, horizontal: true, horizontalPercent);
        var dy = ScrollPercentDelta(Node, horizontal: false, verticalPercent);
        if (dx == 0 && dy == 0)
            return;

        scrollBy(dx, dy);
    }

    private ScrollByAction? GetScrollByAction() =>
        Node.Config.TryGet(SemanticsProperties.ScrollBy, out var action) ? action : null;

    /// <summary>当前值：可编辑文本优先，其次只读 Text。</summary>
    string? IValueProvider.Value =>
        Node.Config.Get(SemanticsProperties.EditableText) ??
        Node.Config.Get(SemanticsProperties.Text);

    /// <summary>只读判定：没有 SetText 动作即只读（禁用文本框的动作已被摘除）。</summary>
    bool IValueProvider.IsReadOnly =>
        !Node.Config.Contains(SemanticsProperties.SetText);

    void IValueProvider.SetValue(string? value)
    {
        if (!Node.Config.TryGet(SemanticsProperties.SetText, out var setText))
        {
            throw new InvalidOperationException(
                "Value is read-only: no SetText action is configured for this element.");
        }

        if (!setText(value ?? string.Empty))
        {
            throw new InvalidOperationException(
                "SetText action did not accept the value.");
        }
    }

    private ProgressBarRangeInfo? RangeInfo =>
        Node.Config.TryGet(SemanticsProperties.ProgressBarRangeInfo, out var info) ? info : null;

    /// <summary>只读判定：没有 SetProgress 动作即只读（禁用滑杆的动作已被摘除）。</summary>
    bool IRangeValueProvider.IsReadOnly =>
        !Node.Config.Contains(SemanticsProperties.SetProgress);

    double IRangeValueProvider.Minimum => RangeInfo?.Min ?? 0;

    double IRangeValueProvider.Maximum => RangeInfo?.Max ?? 0;

    double IRangeValueProvider.Value => RangeInfo?.Value ?? 0;

    /// <summary>大步：范围的十分之一（与键盘 PageUp/PageDown 同源）。</summary>
    double IRangeValueProvider.LargeChange
    {
        get
        {
            var info = RangeInfo;
            return info is null ? 0 : (info.Max - info.Min) / 10.0;
        }
    }

    /// <summary>小步：显式步长优先，其次档位模式档距，连续模式为范围的百分之一。</summary>
    double IRangeValueProvider.SmallChange
    {
        get
        {
            var info = RangeInfo;
            if (info is null)
                return 0;

            if (info.SmallStep > 0)
                return info.SmallStep;

            var range = info.Max - info.Min;
            return info.Steps > 0 ? range / (info.Steps + 1) : range / 100.0;
        }
    }

    void IRangeValueProvider.SetValue(double value)
    {
        if (!Node.Config.TryGet(SemanticsProperties.SetProgress, out var setProgress))
        {
            throw new InvalidOperationException(
                "Value is read-only: no SetProgress action is configured for this element.");
        }

        // 动作内部钳到 [min, max] 并吸附档位；值未变时返回 false 视为无操作（不抛错）。
        setProgress((float)value);
    }

    /// <summary>
    /// UIA 的 Small/Large 增量没有像素单位。这里按 Compose 的 Android 桥近似：
    /// Large 滚一个视口，Small 滚视口的十分之一；方向再按 reverseScrolling 翻转。
    /// </summary>
    private static float ScrollDelta(
        SemanticsNode node,
        bool horizontal,
        AvaloniaScrollAmount amount)
    {
        if (amount == AvaloniaScrollAmount.NoAmount)
            return 0;

        var range = GetScrollAxisRange(node, horizontal);
        if (range is null)
            return 0;

        var max = range.MaxValue;
        if (!IsFinitePositive(max))
            return 0;

        var viewport = horizontal ? node.BoundsInRoot.Width : node.BoundsInRoot.Height;
        if (viewport <= 0)
            viewport = max / 2;

        var small = amount is AvaloniaScrollAmount.SmallIncrement or
            AvaloniaScrollAmount.SmallDecrement;
        var increment = amount is AvaloniaScrollAmount.SmallIncrement or
            AvaloniaScrollAmount.LargeIncrement;

        var delta = increment ? viewport / (small ? 10 : 1) : -viewport / (small ? 10 : 1);
        if (range.ReverseScrolling)
            delta = -delta;

        return ClampDelta(range, (float)delta);
    }

    /// <summary>把 UIA 的 0..100 百分比换算成 ScrollBy 需要的像素增量。</summary>
    private static float ScrollPercentDelta(
        SemanticsNode node,
        bool horizontal,
        double percent)
    {
        // UIA 用 -1 表示“这个方向不滚动”。
        if (percent < 0 || double.IsNaN(percent))
            return 0;

        var range = GetScrollAxisRange(node, horizontal);
        if (range is null)
            return 0;

        var max = range.MaxValue;
        if (!IsFinitePositive(max))
            return 0;

        var normalized = Math.Clamp(percent, 0, 100) / 100.0;
        var target = range.ReverseScrolling ? (1 - normalized) * max : normalized * max;
        return ClampDelta(range, (float)(target - range.Value));
    }

    private static ScrollAxisRange? GetScrollAxisRange(SemanticsNode node, bool horizontal)
    {
        var key = horizontal
            ? SemanticsProperties.HorizontalScrollAxisRange
            : SemanticsProperties.VerticalScrollAxisRange;

        return node.Config.TryGet(key, out var range) ? range : null;
    }

    private static bool IsFinitePositive(float value) =>
        value > 0 && !float.IsInfinity(value) && !float.IsNaN(value);

    /// <summary>和 Compose 的 <c>canScroll</c> 一样，不把动作滚出 [0, maxValue]。</summary>
    private static float ClampDelta(ScrollAxisRange range, float delta)
    {
        var max = range.MaxValue;
        var value = range.Value;

        if (float.IsNaN(value) || float.IsInfinity(value))
            return 0;

        // 先夹当前值，避免越界值把正向增量算成负向。
        value = Math.Clamp(value, 0, max);

        if (delta > 0)
            delta = Math.Min(delta, max - value);
        else if (delta < 0)
            delta = Math.Max(delta, -value);

        return delta;
    }

    AvaloniaExpandCollapseState IExpandCollapseProvider.ExpandCollapseState =>
        Node.Config.Get(SemanticsProperties.Expanded)
            ? AvaloniaExpandCollapseState.Expanded
            : AvaloniaExpandCollapseState.Collapsed;

    bool IExpandCollapseProvider.ShowsMenu => false;

    void IExpandCollapseProvider.Expand()
    {
        if (Node.Config.TryGet(SemanticsProperties.OnExpand, out var onExpand) &&
            onExpand is not null &&
            IsEnabled())
        {
            onExpand();
        }
    }

    void IExpandCollapseProvider.Collapse()
    {
        if (Node.Config.TryGet(SemanticsProperties.OnCollapse, out var onCollapse) &&
            onCollapse is not null &&
            IsEnabled())
        {
            onCollapse();
        }
    }
}

/// <summary>
/// 语义节点里能映射到 UIA 属性的值快照。对应 Avalonia 自己的
/// <c>ControlAutomationPeer.OwnerPropertyChanged</c>：它也在属性变化时调用
/// <see cref="AutomationPeer.RaisePropertyChangedEvent"/>。
///
/// 为什么需要快照：<see cref="SemanticsNode"/> 每次重建都是新对象，
/// 没有旧值就无法知道“哪一项变了”。这里在更新 peer 前后各取一份，逐项比较。
///
/// 只包含公开 <see cref="AutomationProperty"/> 能表达的属性。启用状态、可聚焦、
/// 焦点、是否离屏在 Avalonia 12.2.1 里没有公开的属性标识，所以不发事件，
/// 由客户端重新读取。
/// </summary>
internal readonly record struct SemanticsPeerSnapshot(
    string? Name,
    string? StateDescription,
    int HeadingLevel,
    string? AutomationId,
    AvaloniaRect Bounds,
    AvaloniaToggleState? ToggleState,
    bool? IsSelected,
    AvaloniaExpandCollapseState? ExpandState,
    bool HorizontallyScrollable,
    double HorizontalScrollPercent,
    double HorizontalViewSize,
    bool VerticallyScrollable,
    double VerticalScrollPercent,
    double VerticalViewSize,
    bool CanSelectMultiple,
    bool IsSelectionRequired,
    double? RangeValue,
    double? RangeMinimum,
    double? RangeMaximum)
{
    public static SemanticsPeerSnapshot Capture(SemanticsNode? node)
    {
        if (node is null)
            return default;

        var config = node.Config;
        var horizontal = SemanticsFormatting.HorizontalScrollMetrics(node);
        var vertical = SemanticsFormatting.VerticalScrollMetrics(node);

        return new SemanticsPeerSnapshot(
            SemanticsFormatting.Name(node),
            config.Get(SemanticsProperties.StateDescription),
            config.Get(SemanticsProperties.Heading) ? 1 : 0,
            SemanticsFormatting.AutomationId(node),
            BoundsOf(node),
            config.TryGet(SemanticsProperties.ToggleableState, out var toggle)
                ? MapToggleState(toggle)
                : null,
            config.TryGet(SemanticsProperties.Selected, out var selected) ? selected : null,
            config.TryGet(SemanticsProperties.Expanded, out var expanded)
                ? expanded ? AvaloniaExpandCollapseState.Expanded : AvaloniaExpandCollapseState.Collapsed
                : null,
            horizontal.Scrollable,
            horizontal.ScrollPercent,
            horizontal.ViewSize,
            vertical.Scrollable,
            vertical.ScrollPercent,
            vertical.ViewSize,
            SemanticsFormatting.EffectiveSelectionMode(node) == CoreSelectionMode.Multiple,
            false,
            config.TryGet(SemanticsProperties.ProgressBarRangeInfo, out var rangeInfo)
                ? rangeInfo.Value
                : null,
            config.TryGet(SemanticsProperties.ProgressBarRangeInfo, out var rangeMin)
                ? rangeMin.Min
                : null,
            config.TryGet(SemanticsProperties.ProgressBarRangeInfo, out var rangeMax)
                ? rangeMax.Max
                : null);
    }

    /// <summary>把新快照和旧快照比一遍，只对真正变化的属性发事件。</summary>
    public static void RaiseChanges(
        AutomationPeer peer,
        in SemanticsPeerSnapshot previous,
        in SemanticsPeerSnapshot current)
    {
        if (!string.Equals(previous.Name, current.Name, StringComparison.Ordinal))
        {
            peer.RaisePropertyChangedEvent(
                AutomationElementIdentifiers.NameProperty,
                previous.Name,
                current.Name);
        }

        if (!string.Equals(previous.StateDescription, current.StateDescription, StringComparison.Ordinal))
        {
            // HelpText 和 ItemStatus 都映射到同一个 StateDescription，两边都要通知。
            peer.RaisePropertyChangedEvent(
                AutomationElementIdentifiers.HelpTextProperty,
                previous.StateDescription,
                current.StateDescription);
            peer.RaisePropertyChangedEvent(
                AutomationElementIdentifiers.ItemStatusProperty,
                previous.StateDescription,
                current.StateDescription);
        }

        if (previous.HeadingLevel != current.HeadingLevel)
        {
            peer.RaisePropertyChangedEvent(
                AutomationElementIdentifiers.HeadingLevelProperty,
                previous.HeadingLevel,
                current.HeadingLevel);
        }

        if (!string.Equals(previous.AutomationId, current.AutomationId, StringComparison.Ordinal))
        {
            peer.RaisePropertyChangedEvent(
                AutomationElementIdentifiers.AutomationIdProperty,
                previous.AutomationId,
                current.AutomationId);
        }

        if (previous.Bounds != current.Bounds)
        {
            peer.RaisePropertyChangedEvent(
                AutomationElementIdentifiers.BoundingRectangleProperty,
                previous.Bounds,
                current.Bounds);
        }

        if (previous.ToggleState != current.ToggleState)
        {
            peer.RaisePropertyChangedEvent(
                TogglePatternIdentifiers.ToggleStateProperty,
                previous.ToggleState,
                current.ToggleState);
        }

        if (previous.IsSelected != current.IsSelected)
        {
            peer.RaisePropertyChangedEvent(
                SelectionItemPatternIdentifiers.IsSelectedProperty,
                previous.IsSelected,
                current.IsSelected);
        }

        if (previous.ExpandState != current.ExpandState)
        {
            peer.RaisePropertyChangedEvent(
                ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty,
                previous.ExpandState,
                current.ExpandState);
        }

        // 只有真的暴露 provider 的 peer 才发滚动/选择事件，避免非滚动节点也收到无关通知。
        if (peer is not SemanticsNodePeer nodePeer)
            return;

        if (nodePeer.IsScrollProvider ||
            previous.HorizontallyScrollable ||
            previous.VerticallyScrollable)
        {
            if (previous.HorizontallyScrollable != current.HorizontallyScrollable)
            {
                peer.RaisePropertyChangedEvent(
                    ScrollPatternIdentifiers.HorizontallyScrollableProperty,
                    previous.HorizontallyScrollable,
                    current.HorizontallyScrollable);
            }

            if (!previous.HorizontalScrollPercent.Equals(current.HorizontalScrollPercent))
            {
                peer.RaisePropertyChangedEvent(
                    ScrollPatternIdentifiers.HorizontalScrollPercentProperty,
                    previous.HorizontalScrollPercent,
                    current.HorizontalScrollPercent);
            }

            if (!previous.HorizontalViewSize.Equals(current.HorizontalViewSize))
            {
                peer.RaisePropertyChangedEvent(
                    ScrollPatternIdentifiers.HorizontalViewSizeProperty,
                    previous.HorizontalViewSize,
                    current.HorizontalViewSize);
            }

            if (previous.VerticallyScrollable != current.VerticallyScrollable)
            {
                peer.RaisePropertyChangedEvent(
                    ScrollPatternIdentifiers.VerticallyScrollableProperty,
                    previous.VerticallyScrollable,
                    current.VerticallyScrollable);
            }

            if (!previous.VerticalScrollPercent.Equals(current.VerticalScrollPercent))
            {
                peer.RaisePropertyChangedEvent(
                    ScrollPatternIdentifiers.VerticalScrollPercentProperty,
                    previous.VerticalScrollPercent,
                    current.VerticalScrollPercent);
            }

            if (!previous.VerticalViewSize.Equals(current.VerticalViewSize))
            {
                peer.RaisePropertyChangedEvent(
                    ScrollPatternIdentifiers.VerticalViewSizeProperty,
                    previous.VerticalViewSize,
                    current.VerticalViewSize);
            }
        }

        if (nodePeer.IsSelectionContainer || previous.CanSelectMultiple)
        {
            if (previous.CanSelectMultiple != current.CanSelectMultiple)
            {
                peer.RaisePropertyChangedEvent(
                    SelectionPatternIdentifiers.CanSelectMultipleProperty,
                    previous.CanSelectMultiple,
                    current.CanSelectMultiple);
            }

            if (previous.IsSelectionRequired != current.IsSelectionRequired)
            {
                peer.RaisePropertyChangedEvent(
                    SelectionPatternIdentifiers.IsSelectionRequiredProperty,
                    previous.IsSelectionRequired,
                    current.IsSelectionRequired);
            }
        }

        if (nodePeer.IsRangeValueProvider ||
            previous.RangeValue.HasValue)
        {
            if (previous.RangeValue != current.RangeValue)
            {
                peer.RaisePropertyChangedEvent(
                    RangeValuePatternIdentifiers.ValueProperty,
                    previous.RangeValue,
                    current.RangeValue);
            }

            if (previous.RangeMinimum != current.RangeMinimum)
            {
                peer.RaisePropertyChangedEvent(
                    RangeValuePatternIdentifiers.MinimumProperty,
                    previous.RangeMinimum,
                    current.RangeMinimum);
            }

            if (previous.RangeMaximum != current.RangeMaximum)
            {
                peer.RaisePropertyChangedEvent(
                    RangeValuePatternIdentifiers.MaximumProperty,
                    previous.RangeMaximum,
                    current.RangeMaximum);
            }
        }
    }

    /// <summary>当前子节点的稳定 ID 数组；顺序变化也算结构变化。</summary>
    public static int[] ChildIds(SemanticsNode? node)
    {
        if (node is null || node.Children.Count == 0)
            return Array.Empty<int>();

        var ids = new int[node.Children.Count];
        for (var i = 0; i < ids.Length; i++)
            ids[i] = node.Children[i].Id;

        return ids;
    }

    public static AvaloniaToggleState MapToggleState(CoreToggleableState state) => state switch
    {
        CoreToggleableState.On => AvaloniaToggleState.On,
        CoreToggleableState.Indeterminate => AvaloniaToggleState.Indeterminate,
        _ => AvaloniaToggleState.Off,
    };

    private static AvaloniaRect BoundsOf(SemanticsNode node)
    {
        var bounds = node.BoundsInRoot;
        return new AvaloniaRect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }
}

/// <summary>语义配置到 UIA 属性的映射规则；集中放这里，便于和 Compose 对照。</summary>
internal static class SemanticsFormatting
{
    public static string? Name(SemanticsNode? node)
    {
        if (node is null)
            return null;

        var description = node.Config.Get(SemanticsProperties.ContentDescription);
        if (!string.IsNullOrEmpty(description))
            return description;

        var text = node.Config.Get(SemanticsProperties.Text);
        return string.IsNullOrEmpty(text) ? null : text;
    }

    public static string? AutomationId(SemanticsNode? node)
    {
        if (node is null)
            return null;

        var tag = node.Config.Get(SemanticsProperties.TestTag);
        // AutomationId 规范：同一元素在任何应用实例中同值、与语言无关、同级唯一 ——
        // 故只用稳定的 TestTag/语义数字 id，绝不用调试路径 id（跨实例不稳定）。调试器关联走
        // dump 的 automationId 字段（同源同值join），见 ReactorDebug.WriteNodeTree。
        return string.IsNullOrEmpty(tag)
            ? node.Id.ToString(CultureInfo.InvariantCulture)
            : tag;
    }

    public static AutomationControlType ControlType(SemanticsNode? node, bool isRoot)
    {
        if (isRoot)
            return AutomationControlType.Pane;

        if (node is null)
            return AutomationControlType.Custom;

        if (node.Config.TryGet(SemanticsProperties.Role, out var role))
        {
            return role switch
            {
                SemanticsRole.Button => AutomationControlType.Button,
                SemanticsRole.CheckBox => AutomationControlType.CheckBox,
                SemanticsRole.Switch => AutomationControlType.CheckBox,
                SemanticsRole.RadioButton => AutomationControlType.RadioButton,
                SemanticsRole.Tab => AutomationControlType.TabItem,
                SemanticsRole.Image => AutomationControlType.Image,
                SemanticsRole.DropDownList => AutomationControlType.ComboBox,
                SemanticsRole.TextField => AutomationControlType.Edit,
                SemanticsRole.Slider => AutomationControlType.Slider,
                _ => AutomationControlType.Custom,
            };
        }

        // Compose 的 CollectionInfo 在 Android 上由 TalkBack 解析成列表/网格；
        // UIA 没有 grid provider，只能用控件类型表达“这是集合”。
        if (node.Config.TryGet(SemanticsProperties.CollectionInfo, out var collection))
        {
            return collection.ColumnCount == 1
                ? AutomationControlType.List
                : AutomationControlType.DataGrid;
        }

        if (node.Config.Contains(SemanticsProperties.CollectionItemInfo))
        {
            var parentCollection = node.Parent?.Config.Get(SemanticsProperties.CollectionInfo);
            return parentCollection is { ColumnCount: 1 }
                ? AutomationControlType.ListItem
                : AutomationControlType.DataItem;
        }

        if (node.Config.Contains(SemanticsProperties.ProgressBarRangeInfo))
        {
            return AutomationControlType.ProgressBar;
        }

        if (node.Config.Contains(SemanticsProperties.HorizontalScrollAxisRange) ||
            node.Config.Contains(SemanticsProperties.VerticalScrollAxisRange))
        {
            return AutomationControlType.ScrollViewer;
        }

        if (node.Config.Contains(SemanticsProperties.OnClick))
            return AutomationControlType.Button;

        if (node.Config.Contains(SemanticsProperties.Text))
            return AutomationControlType.Text;

        if (node.Config.Get(SemanticsProperties.Heading))
            return AutomationControlType.Header;

        if (node.Children.Count > 0)
            return AutomationControlType.Group;

        return AutomationControlType.Custom;
    }

    /// <summary>
    /// 计算一个语义节点的有效选择模式：显式 <c>SelectionMode</c> 优先；
    /// 否则 <c>SelectableGroup</c> 视为单选；两者都没有就是不可选。
    /// </summary>
    public static CoreSelectionMode EffectiveSelectionMode(SemanticsNode node)
    {
        if (node.Config.TryGet(SemanticsProperties.SelectionMode, out var mode))
            return mode;

        return node.Config.Get(SemanticsProperties.SelectableGroup)
            ? CoreSelectionMode.Single
            : CoreSelectionMode.None;
    }

    public static bool IsSelectionContainer(SemanticsNode node) =>
        EffectiveSelectionMode(node) != CoreSelectionMode.None;

    public static ScrollAxisMetrics HorizontalScrollMetrics(SemanticsNode node) =>
        ScrollMetrics(
            node,
            node.Config.TryGet(SemanticsProperties.HorizontalScrollAxisRange, out var range)
                ? range
                : null,
            node.BoundsInRoot.Width);

    public static ScrollAxisMetrics VerticalScrollMetrics(SemanticsNode node) =>
        ScrollMetrics(
            node,
            node.Config.TryGet(SemanticsProperties.VerticalScrollAxisRange, out var range)
                ? range
                : null,
            node.BoundsInRoot.Height);

    /// <summary>
    /// 把 Compose 的 <c>ScrollAxisRange</c> 换算成 UIA 的百分比。
    /// UIA 的 <c>ViewSize</c> 是“视口占内容总长的百分比”，而 Compose 的
    /// <c>maxValue</c> 是最大偏移，所以内容总长按 <c>maxValue + 视口</c> 计算。
    /// 反向滚动时百分比取反，让 0 始终代表视觉上的左/上。
    /// </summary>
    private static ScrollAxisMetrics ScrollMetrics(
        SemanticsNode node,
        ScrollAxisRange? range,
        double viewport)
    {
        if (range is null)
            return new ScrollAxisMetrics(false, ScrollPatternIdentifiers.NoScroll, 100);

        var max = range.MaxValue;
        if (float.IsNaN(max) || max <= 0)
            return new ScrollAxisMetrics(false, ScrollPatternIdentifiers.NoScroll, 100);

        if (float.IsInfinity(max))
            return new ScrollAxisMetrics(true, 0, 0);

        var value = Math.Clamp(range.Value, 0, max);
        var percent = range.ReverseScrolling
            ? (1 - value / max) * 100
            : value / max * 100;

        var content = max + viewport;
        var viewSize = content > 0 ? viewport / content * 100 : 100;

        return new ScrollAxisMetrics(
            true,
            Math.Clamp(percent, 0, 100),
            Math.Clamp(viewSize, 0, 100));
    }
}

/// <summary>
/// 一条滚动轴映射到 UIA 后的三个值。名字里的 Axis 表示它只描述水平或垂直其中一条轴；
/// Metrics 表示这是 UIA 需要的“是否可滚动 / 百分比 / 视口百分比”快照。
/// </summary>
internal readonly record struct ScrollAxisMetrics(
    bool Scrollable,
    double ScrollPercent,
    double ViewSize);
