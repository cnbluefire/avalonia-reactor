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
using CoreToggleableState = Reactor.Core.ToggleableState;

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
    IExpandCollapseProvider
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
        // 语义树没有自己的滚动容器；滚动由上层滚动语义处理。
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
    /// 当前语义只描述“这一项是否选中”，没有 Compose 的 <c>CollectionInfo</c> 容器信息，
    /// 也不实现 <see cref="ISelectionProvider"/>；因此这里返回 null，而不是编造容器。
    /// </summary>
    ISelectionProvider? ISelectionItemProvider.SelectionContainer => null;

    void ISelectionItemProvider.Select() => TryInvokeClick();

    void ISelectionItemProvider.AddToSelection() =>
        throw new InvalidOperationException(
            "语义 Selected 只描述单选状态，没有多选动作；请用 OnClick 表达选择行为。");

    void ISelectionItemProvider.RemoveFromSelection() =>
        throw new InvalidOperationException(
            "语义 Selected 只描述单选状态，没有多选动作；请用 OnClick 表达选择行为。");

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
    AvaloniaExpandCollapseState? ExpandState)
{
    public static SemanticsPeerSnapshot Capture(SemanticsNode? node)
    {
        if (node is null)
            return default;

        var config = node.Config;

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
                _ => AutomationControlType.Custom,
            };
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
}
