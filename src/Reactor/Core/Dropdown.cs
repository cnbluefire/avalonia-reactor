using System;

namespace Reactor.Core;

/// <summary>
/// 菜单项状态持有者（纯状态对象，对应 WinUI3 <c>MenuFlyoutItem</c> 的参数面）：
/// 工厂持有并在更新时写入启用/回调；底色规则在工厂的解析委托里。
/// </summary>
internal sealed class MenuItemState
{
    internal bool Enabled { get; set; } = true;

    internal Action? OnClick { get; set; }

    internal void Activate()
    {
        if (Enabled)
            OnClick?.Invoke();
    }
}

/// <summary>
/// 组合式菜单项组装工厂（供声明层工厂与测试共用同一套接线，对应 Compose 菜单行组合方式）：
/// 通用容器节点（RowLayout 横排居中、间距 8，种类 MenuItem）+ 通用件拼装——状态背景
/// （悬停/聚焦 Secondary、按下 Tertiary 底）、Clickable（写交互快照）、Focusable、Semantics（Button）、
/// 通用键盘激活、最小高 36 与内边距 12×8 布局节点。
/// </summary>
internal static class MenuItemControl
{
    // WinUI MenuFlyoutItem：Padding 12,8、MinHeight 36、项间间距 8。
    private static readonly Thickness ItemPadding = new(12, 8, 12, 8);
    private const double ItemMinHeight = 36;
    private const double ItemSpacing = 8;

    internal static ContainerNode Create(Action? onClick, bool enabled)
    {
        var container = new ContainerNode(
            new RowLayout(ItemSpacing) { VerticalAlignment = VerticalAlignment.Center },
            NodeKind.MenuItem);

        var source = new InteractionSource();
        var focusable = new Focusable { InteractionSource = source };
        var state = new MenuItemState { Enabled = enabled, OnClick = onClick };

        var clickable = new Clickable
        {
            Enabled = enabled,
            InteractionSource = source,
            OnClick = state.Activate,
        };
        var semantics = new Semantics { Role = SemanticsRole.Button };
        var key = new KeyActivateModifierNode
        {
            Enabled = enabled,
            Callback = state.Activate,
            Holder = state,
        };

        container.Modifiers.AddPinned(new StatefulBackgroundModifierNode
        {
            Source = source,
            Enabled = enabled,
            Radius = CornerRadius.All(UiTheme.ControlCornerRadius),
            ColorResolver = s => !s.Enabled ? null
                : s.Pressed ? s.Theme.SubtleFillColorTertiary
                : s.Hovered || s.Focused ? s.Theme.SubtleFillColorSecondary
                : null,
        });
        container.Modifiers.AddPinned(clickable);
        container.Modifiers.AddPinned(focusable);
        container.Modifiers.AddPinned(semantics);
        container.Modifiers.AddPinned(key);
        container.Modifiers.AddPinned(new MinSizeModifierNode(null, ItemMinHeight));
        container.Modifiers.AddPinned(new PaddingModifierNode(ItemPadding));
        return container;
    }

    /// <summary>声明层更新路径：新参数写入状态对象与节点属性。</summary>
    internal static void Update(ContainerNode container, Action? onClick, bool enabled)
    {
        var state = StateOf(container);
        state.OnClick = onClick;
        state.Enabled = enabled;

        container.Modifiers.Find<Clickable>()!.Enabled = enabled;
        container.Modifiers.Find<KeyActivateModifierNode>()!.Enabled = enabled;
        container.Modifiers.Find<StatefulBackgroundModifierNode>()!.Enabled = enabled;
    }

    internal static MenuItemState StateOf(ContainerNode container) =>
        (MenuItemState)container.Modifiers.Find<KeyActivateModifierNode>()!.Holder!;
}

/// <summary>
/// 下拉菜单节点（对应 WinUI3 <c>MenuFlyout</c>）：子节点约定为
/// [锚点, 可选 PopupNode 菜单]；本体只占锚点尺寸，菜单浮层从锚点下方溢出展开
///（溢出子节点仍参与绘制与命中）；打开沿（关闭→打开）自动聚焦第一项。
/// 外点/Escape 关闭由 PopupNode 既有机制负责并经其 OnDismissRequest 上报。
/// </summary>
internal sealed class DropdownMenuNode : Node
{
    private bool _wasOpen;

    public DropdownMenuNode()
        : base(NodeKind.Custom)
    {
    }

    /// <summary>当前菜单浮层（若有）；无浮层子节点时为 null。</summary>
    internal PopupNode? MenuPopup =>
        Children.Count > 1 ? Children[1] as PopupNode : null;

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        if (Children.Count == 0)
        {
            var empty = constraints.Constrain(Size.Zero);
            return scope.Layout(empty.Width, empty.Height, _ => { });
        }

        var anchor = scope.Measure(Children[0], constraints);
        var size = constraints.Constrain(anchor.MeasuredSize);

        Placeable? popup = null;
        var menu = MenuPopup;
        if (menu is not null)
        {
            // 菜单落在锚点正下方：TopLeft 角 + 纵偏移为锚点高度（PopupNode 再钳进可用范围）。
            menu.Placement = PopupPlacement.TopLeft;
            menu.OffsetX = 0;
            menu.OffsetY = anchor.MeasuredSize.Height;
            popup = scope.Measure(
                menu,
                constraints with { MinWidth = 0, MinHeight = 0 });

            var open = menu.HasContent;
            if (open && !_wasOpen)
            {
                // 弹窗树模式下焦点域在呈现层，先登记回调待弹窗树首次量测后执行；旧形态当场聚焦。
                if (menu.Presenter is not null)
                    menu.OnFirstPopupMeasure = () => FocusFirstMenuItem(menu);
                else
                    FocusFirstMenuItem(menu);
            }

            _wasOpen = open;
        }
        else
        {
            _wasOpen = false;
        }

        return scope.Layout(size.Width, size.Height, s =>
        {
            s.Place(anchor, 0, 0);
            if (popup is not null)
                s.Place(popup, 0, 0);
        });
    }

    static bool FocusFirstMenuItem(Node subtree)
    {
        foreach (var child in subtree.Children)
        {
            if (child.Modifiers.Find<KeyActivateModifierNode>()?.Holder is MenuItemState)
            {
                child.Modifiers.Find<Focusable>()!.RequestFocus();
                return true;
            }

            if (FocusFirstMenuItem(child))
                return true;
        }

        return false;
    }
}
