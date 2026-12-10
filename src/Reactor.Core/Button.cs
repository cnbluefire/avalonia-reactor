using System;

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
/// 按钮绘制修饰符（源样式对齐 WinUI3 <c>Button</c>）：持有变体/启用/默认按钮态与悬停/按下自跟踪状态，
/// 绘制底色、边框、默认按钮双描边与焦点双环。悬停/按下底色由主题语义色板决定。
/// 参数由 <see cref="ButtonControl"/> 在创建/更新时写入。
/// </summary>
internal sealed class ButtonDrawModifierNode : DrawModifierNode
{
    private ButtonVariant _variant;
    private bool _enabled;
    private bool _isDefault;

    internal ButtonDrawModifierNode(
        ButtonVariant variant, bool enabled, bool isDefault, Action? onClick, Focusable focusable)
    {
        _variant = variant;
        _enabled = enabled;
        _isDefault = isDefault;
        OnClick = onClick;
        Focusable = focusable;
        focusable.FocusStateChanged += _ => Host?.InvalidateDraw();
    }

    /// <summary>激活回调（点击或聚焦后 Space/Enter 触发；可空）。</summary>
    internal Action? OnClick { get; set; }

    /// <summary>同节点钉住的焦点目标（供浮层默认按钮聚焦与绘制读焦点态）。</summary>
    internal Focusable Focusable { get; }

    /// <summary>按钮变体（变化只影响绘制）。</summary>
    internal ButtonVariant Variant
    {
        get => _variant;
        set
        {
            if (_variant == value)
                return;

            _variant = value;
            Host?.InvalidateDraw();
        }
    }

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

    /// <summary>
    /// 是否默认按钮（对话框语义）：绘制双描边；浮层陷阱开启时 Enter 优先触发本按钮。
    /// 禁用时不激活、双描边灰显。
    /// </summary>
    internal bool IsDefault
    {
        get => _isDefault;
        set
        {
            if (_isDefault == value)
                return;

            _isDefault = value;
            Host?.InvalidateDraw();
        }
    }

    /// <summary>指针悬停中（观察节点自跟踪写入；同节点 Main 趟逆序派发，读 Clickable 会读到旧值）。</summary>
    internal bool PointerHovered { get; set; }

    /// <summary>指针按下中（观察节点自跟踪写入）。</summary>
    internal bool PointerPressed { get; set; }

    internal void Activate()
    {
        if (!_enabled)
            return;

        OnClick?.Invoke();
    }

    /// <summary>由变体与启用/悬停/按下态决定的底色；无底返回 null（Subtle 常态透明）。</summary>
    Color? ResolveBackground(UiTheme theme)
    {
        var hovered = _enabled && PointerHovered;
        var pressed = _enabled && PointerPressed;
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
        var pressed = _enabled && PointerPressed;
        return _variant switch
        {
            ButtonVariant.Filled => pressed || !_enabled ? null : theme.ControlStrokeColorOnAccentDefault,
            ButtonVariant.Outlined => theme.ControlStrokeColorDefault,
            _ => null,
        };
    }

    public override void Draw(DrawScope scope, DrawNext next)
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

        if (Focusable.IsFocused)
        {
            // WinUI 焦点视觉：外层 1px 外框 + 内层 1px 边框。
            var outer = bounds.Inflate(Thickness.All(1));
            scope.Stroke(outer, CornerRadius.All(UiTheme.ControlCornerRadius + 1), theme.FocusStrokeColorOuter, 1);
            scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
        }

        next(scope);
    }
}

/// <summary>
/// 按钮悬停/按下观察节点（Main 趟）：按事件类型自跟踪状态写回绘制节点并失效绘制，不消费事件。
/// 自跟踪的原因见 <see cref="ButtonDrawModifierNode.PointerHovered"/>。
/// </summary>
internal sealed class ButtonObserveModifierNode(ButtonDrawModifierNode draw) : PointerInputModifierNode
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

/// <summary>按钮键盘激活节点：焦点后 Space/Enter 触发绘制节点的激活（禁用时不触发）。</summary>
internal sealed class ButtonKeyModifierNode(ButtonDrawModifierNode draw) : KeyInputModifierNode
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
/// 组合式按钮组装工厂（供声明层工厂与测试共用同一套接线）：
/// 通用容器节点（Box 居中，种类 Button）+ 钉住的绘制/Clickable/Focusable/Semantics/键盘/观察节点
/// + 最小高 32 与内边距 11,5,11,6 布局节点。绘制在链最前取整块边界（含内边距），
/// 交互/焦点/语义节点同取整块；布局节点只约束内容区。
/// </summary>
internal static class ButtonControl
{
    // WinUI Button 模板：Padding 11,5,11,6、MinHeight 32、CornerRadius 4（圆角由绘制节点读主题常量）。
    private static readonly Thickness ButtonPadding = new(11, 5, 11, 6);
    private const double ButtonMinHeight = 32;

    internal static ContainerNode Create(
        ButtonVariant variant, Action? onClick, bool enabled, bool isDefault)
    {
        var container = new ContainerNode(
            new BoxLayout
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
            NodeKind.Button);
        var focusable = new Focusable();
        var draw = new ButtonDrawModifierNode(variant, enabled, isDefault, onClick, focusable);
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
        container.Modifiers.AddPinned(new ButtonKeyModifierNode(draw));
        container.Modifiers.AddPinned(new ButtonObserveModifierNode(draw));
        container.Modifiers.AddPinned(new MinSizeModifierNode(null, ButtonMinHeight));
        container.Modifiers.AddPinned(new PaddingModifierNode(ButtonPadding));
        return container;
    }

    /// <summary>声明层更新路径：把新参数写入同一组钉住节点（绘制节点属性变化自失效绘制）。</summary>
    internal static void Update(
        ContainerNode container, ButtonVariant variant, Action? onClick, bool enabled, bool isDefault)
    {
        var draw = container.Modifiers.Find<ButtonDrawModifierNode>()!;
        draw.Variant = variant;
        draw.OnClick = onClick;
        draw.Enabled = enabled;
        draw.IsDefault = isDefault;

        var clickable = container.Modifiers.Find<Clickable>()!;
        clickable.Enabled = enabled;
        // OnClick 恒为 draw.Activate（稳定引用），实际回调由绘制节点持有。
    }
}
