using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>卡片变体（对应 WinUI 的卡片样式族：投影卡面 / 填充卡面 / 描边卡面）。</summary>
public enum CardVariant
{
    Elevated,
    Filled,
    Outlined,
}

/// <summary>简单容器/徽章类第一方控件（函数组件）：分割线、卡片、图标按钮、徽章、头像。</summary>
public static partial class Controls
{
    [Composable]
    public static Element Divider_Render(
        RenderContext ctx, bool vertical = false, double thickness = 1, Color? color = null)
    {
        var theme = ThemeAmbient.Current;
        var resolved = color ?? theme.DividerStrokeColorDefault;
        return new Container
        {
            Layout = LayoutKind.Box,
            Modifier = Modifier.Empty
                .Then(new SizeElement(vertical ? thickness : null, vertical ? null : thickness))
                .Then(new BackgroundElement(resolved)),
        };
    }

    /// <summary>卡片槽位：交互源 + 启用态（无点击时仅静态绘制）。</summary>
    private sealed class CardSlot
    {
        public required InteractionState Interaction { get; init; }
        public bool Enabled { get; set; } = true;
    }

    [Composable]
    public static Element Card_Render(
        RenderContext ctx, CardVariant variant, Action? onClick = null,
        bool enabled = true, double padding = 16, IReadOnlyList<Element>? children = null)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new CardSlot { Interaction = interaction });
        slot.Enabled = enabled;

        var modifier = Modifier.Empty;
        if (variant == CardVariant.Elevated)
        {
            var theme = ThemeAmbient.Current;
            modifier = modifier.Then(new DropShadowElement(
                CornerRadius.All(8), PopupShadow.ShadowsFor(theme.Variant == ThemeVariant.Dark)));
        }

        modifier = modifier
            .Then(new CustomDrawElement(slot, scope => DrawCard(scope, variant, enabled, interaction.Source)))
            .Then(new ClipElement(radius: CornerRadius.All(8)));

        if (onClick is not null)
        {
            modifier = modifier
                .Then(new ClickableElement(() =>
                {
                    if (enabled)
                        onClick.Invoke();
                }) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new KeyActivateElement(() =>
                {
                    if (enabled)
                        onClick.Invoke();
                }) { Enabled = enabled, Holder = slot });
        }

        modifier = modifier.Then(new PaddingElement(new Thickness(padding, padding, padding, padding)));

        return new Container
        {
            Layout = LayoutKind.Box,
            Modifier = modifier,
            Children = children ?? Array.Empty<Element>(),
        };
    }

    static void DrawCard(DrawScope scope, CardVariant variant, bool enabled, InteractionSource source)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var radius = CornerRadius.All(8);
        var state = source.CaptureState(theme, enabled);

        var fill = variant switch
        {
            CardVariant.Filled => enabled ? theme.ControlFillColorDefault : theme.ControlFillColorDisabled,
            CardVariant.Outlined => enabled ? theme.CardBackgroundFillColorDefault : theme.ControlFillColorDisabled,
            _ => enabled ? theme.SolidBackgroundFillColorBase : theme.ControlFillColorDisabled,
        };
        if (enabled && state.Pressed)
            fill = theme.SubtleFillColorTertiary;
        else if (enabled && state.Hovered)
            fill = theme.SubtleFillColorSecondary;

        scope.Fill(bounds, radius, fill);
        if (variant == CardVariant.Outlined)
            scope.Stroke(bounds, radius, theme.CardStrokeColorDefault, 1);

        if (state.KeyboardFocused)
        {
            scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(9), theme.FocusStrokeColorOuter, 1);
            scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
        }
    }

    /// <summary>图标按钮槽位（兼作 KeyActivate 持有者）。</summary>
    private sealed class IconButtonSlot
    {
        public required InteractionState Interaction { get; init; }
        public Action? Activate { get; set; }
    }

    [Composable]
    public static Element IconButton_Render(
        RenderContext ctx, Action? onClick, bool enabled = true,
        IReadOnlyList<Element>? children = null)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new IconButtonSlot { Interaction = interaction });
        slot.Activate = () =>
        {
            if (enabled)
                onClick?.Invoke();
        };

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);

        return new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(slot, scope => DrawIconButton(scope, enabled, interaction.Source))
                .Then(new ClickableElement(slot.Activate!) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(slot.Activate!) { Enabled = enabled, Holder = slot })
                .Then(new MinSizeElement(40, 40))
                .Then(new PaddingElement(new Thickness(8, 8, 8, 8))),
            Children = children ?? Array.Empty<Element>(),
        };
    }

    static void DrawIconButton(DrawScope scope, bool enabled, InteractionSource source)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var radius = CornerRadius.All(UiTheme.ControlCornerRadius);
        var state = source.CaptureState(theme, enabled);
        if (enabled && state.Pressed)
            scope.Fill(bounds, radius, theme.SubtleFillColorTertiary);
        else if (enabled && state.Hovered)
            scope.Fill(bounds, radius, theme.SubtleFillColorSecondary);

        if (state.KeyboardFocused)
        {
            scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(UiTheme.ControlCornerRadius + 1), theme.FocusStrokeColorOuter, 1);
            scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
        }
    }

    [Composable]
    public static Element Badge_Render(
        RenderContext ctx, string? content = null, Color? background = null,
        Color? foreground = null, double dotSize = 8)
    {
        var theme = ThemeAmbient.Current;
        var fill = background ?? theme.SystemFillColorCritical;

        if (string.IsNullOrEmpty(content))
        {
            return new Container
            {
                Layout = LayoutKind.Box,
                Modifier = Modifier.Empty
                    .Then(new CustomDrawElement(null, scope =>
                    {
                        var bounds = scope.SpaceBounds;
                        scope.Fill(bounds, CornerRadius.All(bounds.Height / 2), fill);
                    }))
                    .Then(new SizeElement(dotSize, dotSize)),
            };
        }

        var textColor = foreground ?? theme.TextOnAccentFillColorPrimary;
        return new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(null, scope =>
                {
                    var bounds = scope.SpaceBounds;
                    scope.Fill(bounds, CornerRadius.All(bounds.Height / 2), fill);
                }))
                .Then(new MinSizeElement(18, 18))
                .Then(new PaddingElement(new Thickness(6, 1, 6, 1))),
            Children = new Element[]
            {
                new Text
                {
                    Value = content,
                    Style = LocalTextStyle.Current with { FontSize = 11, Color = textColor },
                },
            },
        };
    }

    [Composable]
    public static Element PersonPicture_Render(
        RenderContext ctx, string? initials = null, double size = 40, Color? background = null)
    {
        var theme = ThemeAmbient.Current;
        var fill = background ?? theme.AccentFillColorDefault;
        var label = string.IsNullOrWhiteSpace(initials) ? "?" : initials.Trim()[..1].ToUpperInvariant();

        return new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(null, scope =>
                {
                    var bounds = scope.SpaceBounds;
                    scope.Fill(bounds, CornerRadius.All(bounds.Height / 2), fill);
                }))
                .Then(new SizeElement(size, size)),
            Children = new Element[]
            {
                new Text
                {
                    Value = label,
                    Style = LocalTextStyle.Current with { FontSize = size * 0.42, Color = theme.TextOnAccentFillColorPrimary },
                },
            },
        };
    }
}
