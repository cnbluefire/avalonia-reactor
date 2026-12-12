using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>按钮参数（对应 Compose Material3 <c>Button</c>）：变体 + 激活回调 + 内容子元素。</summary>
public sealed record ButtonProps(
    ButtonVariant Variant,
    Action? OnClick,
    bool Enabled,
    bool IsDefault,
    IReadOnlyList<Element> Children);

/// <summary>
/// 按钮组件（对应 Compose Material3 <c>Button</c>）：绘制逻辑就在本组件（读交互快照直接画底色/边框/焦点环），
/// 参数全在 <see cref="ButtonProps"/> 里，没有额外的状态句柄对象。
/// </summary>
public class ButtonComponent : Component<ButtonProps>
{
    // WinUI Button 模板：Padding 11,5,11,6、MinHeight 32、CornerRadius 4。
    private static readonly Thickness ButtonPadding = new(11, 5, 11, 6);
    private const double ButtonMinHeight = 32;

    private readonly InteractionSource _source = new();
    private readonly Focusable _focusable;
    private Action<DrawScope>? _draw;
    private Action? _activate;

    public ButtonComponent()
    {
        _focusable = new Focusable { InteractionSource = _source };
    }

    /// <summary>本按钮的焦点目标（浮层默认按钮解析用）。</summary>
    internal Focusable FocusableNode => _focusable;

    /// <summary>激活入口（浮层默认按钮 Enter 触发用；禁用时不触发）。</summary>
    internal void Activate()
    {
        if (Props.Enabled)
            Props.OnClick?.Invoke();
    }

    void Draw(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var state = _source.CaptureState(theme, Props.Enabled);
        var bounds = scope.SpaceBounds;
        var radius = CornerRadius.All(UiTheme.ControlCornerRadius);

        if (ResolveBackground(state) is { } background)
            scope.Fill(bounds, radius, background);

        if (ResolveBorder(state) is { } border)
            scope.Stroke(bounds, radius, border, 1);

        if (Props.IsDefault)
        {
            var inner = bounds.Deflate(new Thickness(2, 2, 2, 2));
            scope.Stroke(
                inner,
                CornerRadius.All(Math.Max(0, UiTheme.ControlCornerRadius - 2)),
                theme.AccentFillColorDefault,
                1);
        }

        if (state.KeyboardFocused)
        {
            scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(UiTheme.ControlCornerRadius + 1), theme.FocusStrokeColorOuter, 1);
            scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
        }
    }

    /// <summary>由变体与启用/悬停/按下态决定的底色；无底返回 null（Subtle 常态透明）。</summary>
    Color? ResolveBackground(VisualState state)
    {
        var theme = state.Theme;
        var hovered = state.Enabled && state.Hovered;
        var pressed = state.Enabled && state.Pressed;
        if (!state.Enabled)
        {
            return Props.Variant switch
            {
                ButtonVariant.Filled => theme.AccentFillColorDisabled,
                ButtonVariant.Outlined => theme.ControlFillColorDisabled,
                _ => null,
            };
        }

        return Props.Variant switch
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
    Color? ResolveBorder(VisualState state)
    {
        var theme = state.Theme;
        var pressed = state.Enabled && state.Pressed;
        return Props.Variant switch
        {
            ButtonVariant.Filled => pressed || !state.Enabled ? null : theme.ControlStrokeColorOnAccentDefault,
            ButtonVariant.Outlined => theme.ControlStrokeColorDefault,
            _ => null,
        };
    }

    public override Element Render()
    {
        _draw ??= Draw;
        _activate ??= Activate;

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);

        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty.CustomDraw(this, _draw)
                .Then(new ClickableElement(_activate) { Enabled = Props.Enabled, InteractionSource = _source })
                .Then(new FocusableElement(existingNode: _focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(_activate) { Enabled = Props.Enabled, Holder = this })
                .Then(new MinSizeElement(null, ButtonMinHeight))
                .Then(new PaddingElement(ButtonPadding)),
            Children = Props.Children,
        };
    }
}
