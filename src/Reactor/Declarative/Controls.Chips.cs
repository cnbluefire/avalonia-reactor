using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>芯片（函数组件，对照 Compose Material3 Chip 家族）：药丸形容器 + 标签行，四变体共用组装核。</summary>
public static partial class Controls
{
    static Element ChipCore(
        InteractionState interaction, string label, bool selected, bool enabled,
        Action? onClick, Element? leading, Action? onClose)
    {
        var theme = ThemeAmbient.Current;

        var children = new System.Collections.Generic.List<Element>();
        if (leading is not null)
            children.Add(leading);
        if (selected)
        {
            children.Add(new Text
            {
                Value = "✓",
                Style = LocalTextStyle.Current with
                    { Color = theme.TextOnAccentFillColorPrimary },
            });
        }

        children.Add(new Text
        {
            Value = label,
            Style = LocalTextStyle.Current with
            {
                Color = !enabled ? theme.TextFillColorDisabled
                    : selected ? theme.TextOnAccentFillColorPrimary
                    : theme.TextFillColorPrimary,
            },
        });

        if (onClose is not null)
        {
            children.Add(new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onClose.Invoke();
                    }) { Enabled = enabled })
                    .Then(new SizeElement(18, 18)),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = "✕",
                        Style = LocalTextStyle.Current with
                        {
                            FontSize = 10,
                            Color = enabled ? theme.TextFillColorSecondary : theme.TextFillColorDisabled,
                        },
                    },
                },
            });
        }

        Action activate = () =>
        {
            if (enabled)
                onClick?.Invoke();
        };

        Modifier modifier = Modifier.Empty
            .Then(new ClipElement(radius: CornerRadius.All(16)))
            .Then(new BackgroundElement(selected
                ? theme.AccentFillColorDefault
                : theme.SubtleFillColorSecondary));
        if (!selected)
            modifier = modifier.Then(new BorderElement(theme.CardStrokeColorDefault, 1));

        modifier = modifier
            .Then(new ClickableElement(activate) { Enabled = enabled, InteractionSource = interaction.Source })
            .Then(new FocusableElement(existingNode: interaction.Focusable))
            .Then(new KeyActivateElement(activate) { Enabled = enabled })
            .Then(new MinSizeElement(null, 32))
            .Then(new PaddingElement(new Thickness(12, 5, 12, 6)));

        return new Container
        {
            Layout = LayoutKind.Row,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = modifier,
            Children = children,
        };
    }

    /// <summary>辅助芯片（Compose AssistChip）：图标 + 标签，无选中态。</summary>
    [Composable]
    public static Element AssistChip_Render(
        RenderContext ctx, string label, Action? onClick = null,
        Element? leadingIcon = null, bool enabled = true)
    {
        var interaction = ctx.UseInteraction();
        return ChipCore(interaction, label, selected: false, enabled, onClick, leadingIcon, onClose: null);
    }

    /// <summary>筛选芯片（Compose FilterChip）：点击切换选中（回调收新值），选中带对勾。</summary>
    [Composable]
    public static Element FilterChip_Render(
        RenderContext ctx, string label, bool selected, Action<bool>? onSelected = null,
        Element? leadingIcon = null, bool enabled = true)
    {
        var interaction = ctx.UseInteraction();
        return ChipCore(interaction, label, selected, enabled,
            () =>
            {
                if (enabled)
                    onSelected?.Invoke(!selected);
            },
            leadingIcon, onClose: null);
    }

    /// <summary>输入芯片（Compose InputChip）：前置元素 + 标签 + 关闭钮（回调与主体点击分离）。</summary>
    [Composable]
    public static Element InputChip_Render(
        RenderContext ctx, string label, Action? onClick = null, Action? onClose = null,
        Element? leadingElement = null, bool enabled = true)
    {
        var interaction = ctx.UseInteraction();
        return ChipCore(interaction, label, selected: false, enabled, onClick, leadingElement, onClose);
    }

    /// <summary>建议芯片（Compose SuggestionChip）：纯标签建议项。</summary>
    [Composable]
    public static Element SuggestionChip_Render(
        RenderContext ctx, string label, Action? onClick = null, bool enabled = true)
    {
        var interaction = ctx.UseInteraction();
        return ChipCore(interaction, label, selected: false, enabled, onClick, leading: null, onClose: null);
    }
}
