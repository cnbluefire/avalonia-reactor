using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 第一方的函数组件库：每个组件是一个 <c>[Composable]</c> Builder 函数，
/// 生成器据此生成同容器内的嵌套 Element 类型（如 <see cref="Button"/>，由生成器产出）。
/// </summary>
public static partial class Controls
{
    private static readonly Thickness ButtonPadding = new(11, 5, 11, 6);
    private const double ButtonMinHeight = 32;

    /// <summary>新 Button 的槽位状态（弹窗默认按钮解析与键盘激活用）。</summary>
    internal sealed class ButtonState
    {
        public required Focusable Focusable { get; init; }
        public Action Activate { get; set; } = () => { };
        public bool Enabled { get; set; }
        public bool IsDefault { get; set; }
    }

    [Composable]
    public static Element Button_Render(
        RenderContext ctx, ButtonVariant variant, Action? onClick,
        bool enabled, bool isDefault, IReadOnlyList<Element> children)
    {
        var interaction = ctx.UseInteraction();
        var state = ctx.UseMemo(() => new ButtonState { Focusable = interaction.Focusable });
        state.Enabled = enabled;
        state.IsDefault = isDefault;
        state.Activate = () =>
        {
            if (enabled)
                onClick?.Invoke();
        };

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);

        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(state, scope => DrawButton(scope, variant, enabled, isDefault, interaction.Source))
                .Then(new ClickableElement(() =>
                {
                    if (enabled)
                        onClick?.Invoke();
                }) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(() => state.Activate()) { Enabled = enabled, Holder = state })
                .Then(new MinSizeElement(null, ButtonMinHeight))
                .Then(new PaddingElement(ButtonPadding)),
            Children = children,
        };
    }

    static void DrawButton(
        DrawScope scope, ButtonVariant variant, bool enabled, bool isDefault, InteractionSource source)
    {
        var theme = ThemeAmbient.Current;
        var state = source.CaptureState(theme, enabled);
        var bounds = scope.SpaceBounds;
        var radius = CornerRadius.All(UiTheme.ControlCornerRadius);

        if (ResolveButtonBackground(variant, state) is { } background)
            scope.Fill(bounds, radius, background);

        if (ResolveButtonBorder(variant, state) is { } border)
            scope.Stroke(bounds, radius, border, 1);

        if (isDefault)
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

    static Color? ResolveButtonBackground(ButtonVariant variant, VisualState state)
    {
        var theme = state.Theme;
        var hovered = state.Enabled && state.Hovered;
        var pressed = state.Enabled && state.Pressed;
        if (!state.Enabled)
        {
            return variant switch
            {
                ButtonVariant.Filled => theme.AccentFillColorDisabled,
                ButtonVariant.Outlined => theme.ControlFillColorDisabled,
                _ => null,
            };
        }

        return variant switch
        {
            ButtonVariant.Filled => pressed ? theme.AccentFillColorTertiary
                : hovered ? theme.AccentFillColorSecondary
                : theme.AccentFillColorDefault,
            ButtonVariant.Outlined => pressed ? theme.ControlFillColorTertiary
                : hovered ? theme.ControlFillColorSecondary
                : theme.ControlFillColorDefault,
            _ => pressed ? theme.SubtleFillColorTertiary
                : hovered ? theme.SubtleFillColorSecondary
                : null,
        };
    }

    static Color? ResolveButtonBorder(ButtonVariant variant, VisualState state)
    {
        var theme = state.Theme;
        var pressed = state.Enabled && state.Pressed;
        return variant switch
        {
            ButtonVariant.Filled => pressed || !state.Enabled ? null : theme.ControlStrokeColorOnAccentDefault,
            ButtonVariant.Outlined => theme.ControlStrokeColorDefault,
            _ => null,
        };
    }
}
