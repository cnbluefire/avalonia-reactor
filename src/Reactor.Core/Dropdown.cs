using System;
using System.Collections.Generic;

namespace Reactor.Core;

/// <summary>
/// 菜单项节点（对应 Compose Material3 <c>DropdownMenuItem</c>）：内容横排左对齐
///（内边距 12×8、最小高 36），Clickable 按下/抬起激活 + 焦点后 Space/Enter，
/// 悬停/按下底色与聚焦描边，禁用灰显；语义角色 Button。
/// </summary>
public sealed class MenuItemNode : Node
{
    private const double PaddingX = 12;
    private const double PaddingY = 8;

    private static readonly Color Accent = Color.FromRgb(0x00, 0x78, 0xD4);

    private readonly Clickable _clickable = new();
    private readonly Focusable _focusable = new();
    private readonly Semantics _semantics = new();

    private bool _enabled = true;

    public MenuItemNode(Action? onClick = null, bool enabled = true)
        : base(NodeKind.Custom)
    {
        OnClick = onClick;
        _enabled = enabled;

        _clickable.Enabled = enabled;
        _clickable.OnClick = Activate;
        _semantics.Role = SemanticsRole.Button;
        _focusable.FocusStateChanged += _ => InvalidateDraw();

        Modifiers.AddPinned(_clickable);
        Modifiers.AddPinned(_focusable);
        Modifiers.AddPinned(new MenuItemObserveNode(this));
        Modifiers.AddPinned(new MenuItemKeyNode(this));
        Modifiers.AddPinned(_semantics);
    }

    /// <summary>激活回调（点击或聚焦后 Space/Enter 触发；通常由调用方选值并关闭菜单）。</summary>
    public Action? OnClick { get; set; }

    /// <summary>是否可操作（禁用时不响应并灰显）。</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;

            _enabled = value;
            _clickable.Enabled = value;
            InvalidateDraw();
        }
    }

    internal Focusable Focusable => _focusable;

    internal void Activate()
    {
        if (!_enabled)
            return;

        OnClick?.Invoke();
    }

    Color Dim(Color color) =>
        _enabled ? color : Color.FromArgb((byte)(color.A * 0.45), color.R, color.G, color.B);

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        var contentConstraints = constraints.Deflate(new Thickness(PaddingX, PaddingY, PaddingX, PaddingY));
        var placeables = new List<Placeable>(Children.Count);
        double totalWidth = 0;
        double maxHeight = 0;
        foreach (var child in Children)
        {
            var placeable = scope.Measure(child, contentConstraints);
            placeables.Add(placeable);
            totalWidth += placeable.Width;
            maxHeight = Math.Max(maxHeight, placeable.Height);
        }

        if (placeables.Count > 1)
            totalWidth += 8 * (placeables.Count - 1);

        var desired = new Size(
            totalWidth + PaddingX * 2,
            Math.Max(36, maxHeight + PaddingY * 2));
        var size = constraints.Constrain(desired);
        return scope.Layout(size.Width, size.Height, s =>
        {
            var x = PaddingX;
            foreach (var placeable in placeables)
            {
                s.Place(placeable, x, (size.Height - placeable.Height) / 2);
                x += placeable.Width + 8;
            }
        });
    }

    protected override void DrawCore(DrawScope scope)
    {
        var bounds = scope.SpaceBounds;
        Color? wash = null;
        if (_enabled && _clickable.Pressed)
            wash = Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF);
        else if (_enabled && _clickable.Hovered)
            wash = Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF);
        if (wash is { } color)
            scope.Fill(bounds, CornerRadius.All(4), color);

        if (_focusable.IsFocused)
            scope.Stroke(bounds, CornerRadius.All(4), Dim(Accent), 2);
    }

    /// <summary>悬停/按下状态变化时让节点重绘（不消费事件，同 Button 观察节点）。</summary>
    private sealed class MenuItemObserveNode(MenuItemNode owner) : PointerInputModifierNode
    {
        public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size)
        {
            if (pass != PointerEventPass.Main)
                return;

            if (pointerEvent.Type is
                PointerEventType.Enter or PointerEventType.Exit or
                PointerEventType.Press or PointerEventType.Release or PointerEventType.Move)
            {
                owner.InvalidateDraw();
            }
        }
    }

    /// <summary>键盘激活节点：焦点后 Space/Enter 触发 OnClick。</summary>
    private sealed class MenuItemKeyNode(MenuItemNode owner) : KeyInputModifierNode
    {
        public override bool OnKeyEvent(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (pass != KeyEventPass.Main ||
                keyEvent.Type != KeyEventType.KeyDown ||
                keyEvent.Key is not (Key.Space or Key.Enter) ||
                !owner.Enabled)
            {
                return false;
            }

            owner.Activate();
            return true;
        }
    }
}

/// <summary>
/// 下拉菜单节点（对应 Compose Material3 <c>DropdownMenu</c>）：子节点约定为
/// [锚点, 可选 PopupNode 菜单]；本体只占锚点尺寸，菜单浮层从锚点下方溢出展开
///（溢出子节点仍参与绘制与命中）；打开沿（关闭→打开）自动聚焦第一项。
/// 外点/Escape 关闭由 PopupNode 既有机制负责并经其 OnDismissRequest 上报。
/// </summary>
public sealed class DropdownMenuNode : Node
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
                FocusFirstMenuItem(menu);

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
            if (child is MenuItemNode item)
            {
                item.Focusable.RequestFocus();
                return true;
            }

            if (FocusFirstMenuItem(child))
                return true;
        }

        return false;
    }
}
