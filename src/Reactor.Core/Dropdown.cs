using System;

namespace Reactor.Core;

/// <summary>
/// 菜单项绘制修饰符（对应 WinUI3 <c>MenuFlyoutItem</c>）：持有启用态与悬停/按下自跟踪状态，
/// 绘制悬停/聚焦 SubtleFillColorSecondary、按下 Tertiary 底色（禁用不绘）。
/// 参数由 <see cref="MenuItemControl"/> 在创建/更新时写入。
/// </summary>
internal sealed class MenuItemDrawModifierNode : DrawModifierNode
{
    private bool _enabled;

    internal MenuItemDrawModifierNode(bool enabled, Action? onClick, Focusable focusable)
    {
        _enabled = enabled;
        OnClick = onClick;
        Focusable = focusable;
        focusable.FocusStateChanged += _ => Host?.InvalidateDraw();
    }

    /// <summary>激活回调（点击或聚焦后 Space/Enter 触发；通常由调用方选值并关闭菜单）。</summary>
    internal Action? OnClick { get; set; }

    /// <summary>同节点钉住的焦点目标（供打开沿首项聚焦与绘制读焦点态）。</summary>
    internal Focusable Focusable { get; }

    /// <summary>是否可操作（禁用时不响应并灰显）。</summary>
    internal bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;

            _enabled = value;
            Host?.InvalidateDraw();
        }
    }

    /// <summary>指针悬停中（观察节点自跟踪写入）。</summary>
    internal bool PointerHovered { get; set; }

    /// <summary>指针按下中（观察节点自跟踪写入）。</summary>
    internal bool PointerPressed { get; set; }

    internal void Activate()
    {
        if (!_enabled)
            return;

        OnClick?.Invoke();
    }

    public override void Draw(DrawScope scope, DrawNext next)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        Color? wash = null;
        if (_enabled && PointerPressed)
            wash = theme.SubtleFillColorTertiary;
        else if (_enabled && (PointerHovered || Focusable.IsFocused))
            wash = theme.SubtleFillColorSecondary;
        if (wash is { } color)
            scope.Fill(bounds, CornerRadius.All(UiTheme.ControlCornerRadius), color);

        next(scope);
    }
}

/// <summary>菜单项悬停/按下观察节点（Main 趟）：按事件类型自跟踪并写回绘制节点，不消费事件。</summary>
internal sealed class MenuItemObserveModifierNode(MenuItemDrawModifierNode draw) : PointerInputModifierNode
{
    public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (pass != PointerEventPass.Main)
            return;

        switch (pointerEvent.Type)
        {
            case PointerEventType.Enter:
                draw.PointerHovered = true;
                break;
            case PointerEventType.Exit:
                draw.PointerHovered = false;
                draw.PointerPressed = false;
                break;
            case PointerEventType.Press:
                draw.PointerPressed = true;
                break;
            case PointerEventType.Release:
            case PointerEventType.Cancel:
                draw.PointerPressed = false;
                break;
            case PointerEventType.Move:
                if (draw.PointerPressed &&
                    !new Rect(0, 0, size.Width, size.Height).Contains(pointerEvent.Position))
                {
                    draw.PointerPressed = false;
                }

                break;
            default:
                return;
        }

        Host?.InvalidateDraw();
    }

    public override void OnCancelPointerInput()
    {
        draw.PointerPressed = false;
        Host?.InvalidateDraw();
    }
}

/// <summary>菜单项键盘激活节点：焦点后 Space/Enter 触发绘制节点的激活。</summary>
internal sealed class MenuItemKeyModifierNode(MenuItemDrawModifierNode draw) : KeyInputModifierNode
{
    public override bool OnKeyEvent(KeyEvent keyEvent, KeyEventPass pass)
    {
        if (pass != KeyEventPass.Main ||
            keyEvent.Type != KeyEventType.KeyDown ||
            keyEvent.Key is not (Key.Space or Key.Enter) ||
            !draw.Enabled)
        {
            return false;
        }

        draw.Activate();
        return true;
    }
}

/// <summary>
/// 组合式菜单项组装工厂（供声明层工厂与测试共用同一套接线）：
/// 通用容器节点（RowLayout 横排居中、间距 8，种类 MenuItem）+ 钉住的绘制/Clickable/Focusable/
/// Semantics/键盘/观察节点 + 最小高 36 与内边距 12×8 布局节点；语义角色 Button。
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
        var focusable = new Focusable();
        var draw = new MenuItemDrawModifierNode(enabled, onClick, focusable);
        var clickable = new Clickable
        {
            Enabled = enabled,
            OnClick = draw.Activate,
        };
        var semantics = new Semantics { Role = SemanticsRole.Button };

        container.Modifiers.AddPinned(draw);
        container.Modifiers.AddPinned(clickable);
        container.Modifiers.AddPinned(focusable);
        container.Modifiers.AddPinned(semantics);
        container.Modifiers.AddPinned(new MenuItemKeyModifierNode(draw));
        container.Modifiers.AddPinned(new MenuItemObserveModifierNode(draw));
        container.Modifiers.AddPinned(new MinSizeModifierNode(null, ItemMinHeight));
        container.Modifiers.AddPinned(new PaddingModifierNode(ItemPadding));
        return container;
    }

    /// <summary>声明层更新路径：把新参数写入同一组钉住节点（绘制节点属性变化自失效绘制）。</summary>
    internal static void Update(ContainerNode container, Action? onClick, bool enabled)
    {
        var draw = container.Modifiers.Find<MenuItemDrawModifierNode>()!;
        draw.OnClick = onClick;
        draw.Enabled = enabled;

        var clickable = container.Modifiers.Find<Clickable>()!;
        clickable.Enabled = enabled;
    }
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
            if (child.Modifiers.Find<MenuItemDrawModifierNode>() is { } draw)
            {
                draw.Focusable.RequestFocus();
                return true;
            }

            if (FocusFirstMenuItem(child))
                return true;
        }

        return false;
    }
}
