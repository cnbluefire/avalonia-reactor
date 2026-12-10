using System;
using System.Collections.Generic;

namespace Reactor.Core;

/// <summary>按钮变体（对应 WinUI 的 AccentButtonStyle / 默认 Button / SubtleButton）。</summary>
public enum ButtonVariant
{
    /// <summary>强调按钮（accent 底，对应 WinUI AccentButtonStyle）。</summary>
    Filled,

    /// <summary>标准按钮（描边 + 半透明底，对应 WinUI 默认 Button）。</summary>
    Outlined,

    /// <summary>微妙按钮（透明底 + 悬停/按下底色，对应 WinUI SubtleButton）。</summary>
    Text,
}

/// <summary>
/// 按钮节点（源样式对齐 WinUI3 <c>Button</c>）：内容居中（内边距 11,5,11,6、最小高 32、圆角 4），
/// Clickable 按下/抬起激活 + 焦点后 Space/Enter；悬停/按下/禁用色由主题语义色板决定，
/// 焦点为 WinUI 双层描边（外 FocusStrokeColorOuter、内 FocusStrokeColorInner）；
/// 语义角色 Button，OnClick 由 Clickable 自动抄入语义树。
/// </summary>
public sealed class ButtonNode : Node
{
    private const double PaddingLeft = 11;
    private const double PaddingTop = 5;
    private const double PaddingRight = 11;
    private const double PaddingBottom = 6;
    private const double MinHeight = 32;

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

    /// <summary>由变体与启用/悬停/按下态决定的底色；无底返回 null（Subtle 常态透明）。</summary>
    Color? ResolveBackground(UiTheme theme)
    {
        var hovered = _enabled && _clickable.Hovered;
        var pressed = _enabled && _clickable.Pressed;
        if (!_enabled)
        {
            return _variant switch
            {
                ButtonVariant.Filled => theme.AccentFillColorDisabled,
                ButtonVariant.Outlined => theme.ControlFillColorDisabled,
                _ => null,
            };
        }

        return _variant switch
        {
            // AccentButton：Default/Secondary(hover)/Tertiary(pressed)。
            ButtonVariant.Filled => pressed ? theme.AccentFillColorTertiary
                : hovered ? theme.AccentFillColorSecondary
                : theme.AccentFillColorDefault,
            // 标准 Button：ControlFill 三级。
            ButtonVariant.Outlined => pressed ? theme.ControlFillColorTertiary
                : hovered ? theme.ControlFillColorSecondary
                : theme.ControlFillColorDefault,
            // SubtleButton：透明 → Secondary → Tertiary。
            _ => pressed ? theme.SubtleFillColorTertiary
                : hovered ? theme.SubtleFillColorSecondary
                : null,
        };
    }

    /// <summary>由变体决定的边框色（ elevation 渐变近似为纯色描边）。</summary>
    Color? ResolveBorder(UiTheme theme)
    {
        var pressed = _enabled && _clickable.Pressed;
        return _variant switch
        {
            ButtonVariant.Filled => pressed || !_enabled ? null : theme.ControlStrokeColorOnAccentDefault,
            ButtonVariant.Outlined => theme.ControlStrokeColorDefault,
            _ => null,
        };
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        var contentConstraints = constraints.Deflate(new Thickness(PaddingLeft, PaddingTop, PaddingRight, PaddingBottom));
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
            maxWidth + PaddingLeft + PaddingRight,
            Math.Max(MinHeight, maxHeight + PaddingTop + PaddingBottom));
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
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var radius = CornerRadius.All(UiTheme.ControlCornerRadius);

        if (ResolveBackground(theme) is { } background)
            scope.Fill(bounds, radius, background);

        if (ResolveBorder(theme) is { } border)
            scope.Stroke(bounds, radius, border, 1);

        if (_isDefault)
        {
            var inset = bounds.Deflate(new Thickness(2, 2, 2, 2));
            scope.Stroke(inset, CornerRadius.All(Math.Max(0, UiTheme.ControlCornerRadius - 2)), theme.AccentFillColorDefault, 1);
        }

        if (_focusable.IsFocused)
        {
            // WinUI 焦点视觉：外层 1px 外框 + 内层 1px 边框。
            var outer = bounds.Inflate(Thickness.All(1));
            scope.Stroke(outer, CornerRadius.All(UiTheme.ControlCornerRadius + 1), theme.FocusStrokeColorOuter, 1);
            scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
        }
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
