using System;
using System.Collections.Generic;

namespace Reactor.Core;

/// <summary>按钮变体（对应 Compose Material3 的 Filled/Outlined/Text Button）。</summary>
public enum ButtonVariant
{
    /// <summary>实心填充（accent 底）。</summary>
    Filled,

    /// <summary>描边（透明底 + accent 边）。</summary>
    Outlined,

    /// <summary>纯文本（无底无边，仅悬停/按下底色）。</summary>
    Text,
}

/// <summary>
/// 按钮节点（对应 Compose Material3 <c>Button</c>）：内容子节点居中（内边距 24×8、最小 64×40），
/// Clickable 按下/抬起激活 + 焦点后 Space/Enter；悬停/按下底色反馈由观察节点触发重绘，
/// 聚焦描边，禁用灰显且不响应；语义角色 Button，OnClick 由 Clickable 自动抄入语义树。
/// </summary>
public sealed class ButtonNode : Node
{
    private const double PaddingX = 24;
    private const double PaddingY = 8;

    private static readonly Color Accent = Color.FromRgb(0x00, 0x78, 0xD4);
    private static readonly Color White = Color.FromRgb(0xFF, 0xFF, 0xFF);
    private static readonly Color Black = Color.FromRgb(0x00, 0x00, 0x00);

    private readonly Clickable _clickable = new();
    private readonly Focusable _focusable = new();
    private readonly Semantics _semantics = new();

    private ButtonVariant _variant;
    private bool _enabled = true;
    private bool _isDefault;

    public ButtonNode(ButtonVariant variant = ButtonVariant.Filled, Action? onClick = null, bool enabled = true)
        : base(NodeKind.Custom)
    {
        _variant = variant;
        OnClick = onClick;
        _enabled = enabled;

        _clickable.Enabled = enabled;
        _clickable.OnClick = Activate;
        _semantics.Role = SemanticsRole.Button;
        _focusable.FocusStateChanged += _ => InvalidateDraw();

        Modifiers.AddPinned(_clickable);
        Modifiers.AddPinned(_focusable);
        Modifiers.AddPinned(new ButtonObserveNode(this));
        Modifiers.AddPinned(new ButtonKeyNode(this));
        Modifiers.AddPinned(_semantics);
    }

    /// <summary>按钮变体（变化只影响绘制）。</summary>
    public ButtonVariant Variant
    {
        get => _variant;
        set
        {
            if (_variant == value)
                return;

            _variant = value;
            InvalidateDraw();
        }
    }

    /// <summary>激活回调（点击或聚焦后 Space/Enter 触发；可空）。</summary>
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

    /// <summary>
    /// 是否默认按钮（对话框语义）：绘制双描边；浮层陷阱开启时 Enter 优先触发本按钮。
    /// 禁用时不激活、双描边灰显。
    /// </summary>
    public bool IsDefault
    {
        get => _isDefault;
        set
        {
            if (_isDefault == value)
                return;

            _isDefault = value;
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

    /// <summary>按动画比例在两色间线性插值（RGB）。</summary>
    static Color Lerp(Color from, Color to, float t)
    {
        byte Ch(byte a, byte b) => (byte)Math.Round(a + (b - a) * t);
        return Color.FromArgb(
            Ch(from.A, to.A), Ch(from.R, to.R), Ch(from.G, to.G), Ch(from.B, to.B));
    }

    Color Dim(Color color) =>
        _enabled ? color : Color.FromArgb((byte)(color.A * 0.45), color.R, color.G, color.B);

    /// <summary>由变体与悬停/按下态决定的底色；无底返回 null。</summary>
    Color? ResolveBackground()
    {
        var hovered = _enabled && _clickable.Hovered;
        var pressed = _enabled && _clickable.Pressed;
        return _variant switch
        {
            ButtonVariant.Filled => pressed
                ? Dim(Lerp(Accent, Black, 0.15f))
                : hovered
                    ? Dim(Lerp(Accent, White, 0.08f))
                    : Dim(Accent),
            ButtonVariant.Outlined => pressed
                ? Dim(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF))
                : hovered
                    ? Dim(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF))
                    : null,
            _ => pressed
                ? Dim(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF))
                : hovered
                    ? Dim(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF))
                    : null,
        };
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        var contentConstraints = constraints.Deflate(new Thickness(PaddingX, PaddingY, PaddingX, PaddingY));
        var placeables = new List<Placeable>(Children.Count);
        double maxWidth = 0;
        double maxHeight = 0;
        foreach (var child in Children)
        {
            var placeable = scope.Measure(child, contentConstraints);
            placeables.Add(placeable);
            maxWidth = Math.Max(maxWidth, placeable.Width);
            maxHeight = Math.Max(maxHeight, placeable.Height);
        }

        var desired = new Size(
            Math.Max(64, maxWidth + PaddingX * 2),
            Math.Max(40, maxHeight + PaddingY * 2));
        var size = constraints.Constrain(desired);
        return scope.Layout(size.Width, size.Height, s =>
        {
            foreach (var placeable in placeables)
            {
                s.Place(
                    placeable,
                    (size.Width - placeable.Width) / 2,
                    (size.Height - placeable.Height) / 2);
            }
        });
    }

    protected override void DrawCore(DrawScope scope)
    {
        var bounds = scope.SpaceBounds;
        var radius = _variant == ButtonVariant.Text
            ? CornerRadius.All(4)
            : CornerRadius.All(bounds.Height / 2);

        if (ResolveBackground() is { } background)
            scope.Fill(bounds, radius, background);

        if (_variant == ButtonVariant.Outlined)
            scope.Stroke(bounds, radius, Dim(Accent), 1);

        if (_isDefault)
        {
            var inset = bounds.Deflate(new Thickness(2, 2, 2, 2));
            scope.Stroke(inset, radius, Dim(Accent), 1);
        }

        if (_focusable.IsFocused)
            scope.Stroke(bounds, CornerRadius.All(4), Accent, 2);
    }

    /// <summary>
    /// 状态观察节点：Clickable 的悬停/按下是普通属性、不自带失效，
    /// 本节点在指针状态变化时只负责让节点重绘（不消费事件）。
    /// </summary>
    private sealed class ButtonObserveNode(ButtonNode owner) : PointerInputModifierNode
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
    private sealed class ButtonKeyNode(ButtonNode owner) : KeyInputModifierNode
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
