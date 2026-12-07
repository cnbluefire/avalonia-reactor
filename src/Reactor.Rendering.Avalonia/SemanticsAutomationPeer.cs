using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Reactor.Core;
using AvaloniaPoint = Avalonia.Point;
using AvaloniaRect = Avalonia.Rect;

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
/// 语义节点 ID 缓存 peer，避免每次排列都新建。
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
            _peers.Remove(id);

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

    public SemanticsAutomationPeer(CompositionRoot owner, AvaloniaSemanticsBridge bridge)
        : base(owner)
    {
        _bridge = bridge;
        bridge.AttachRootPeer(this);
    }

    public void RefreshFromSemantics() => InvalidateChildren();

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
/// 一个 <see cref="SemanticsNode"/> 的 UIA peer。角色、名称、状态、边界和 Invoke
/// 模式都直接来自语义配置，不依赖 Control 树。
/// </summary>
internal sealed class SemanticsNodePeer : ControlAutomationPeer, IInvokeProvider
{
    private readonly AvaloniaSemanticsBridge _bridge;

    public SemanticsNodePeer(Control owner, SemanticsNode node, AvaloniaSemanticsBridge bridge)
        : base(owner)
    {
        Node = node;
        _bridge = bridge;
    }

    public SemanticsNode Node { get; private set; }

    internal void UpdateNode(SemanticsNode node)
    {
        Node = node;
        InvalidateChildren();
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
        {
            return Node.Config.Contains(SemanticsProperties.OnClick)
                ? this
                : null;
        }

        return base.GetProviderCore(providerType);
    }

    void IInvokeProvider.Invoke()
    {
        if (Node.Config.TryGet(SemanticsProperties.OnClick, out var onClick) && IsEnabled())
            onClick();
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
