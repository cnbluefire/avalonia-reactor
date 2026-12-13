using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>芯片（函数组件，对照 Compose Material3 Chip 家族）：四变体共用组装核，语义按型分工——Assist 无选中动作片、Filter 可选切勾、Input 带尾部关闭、Suggestion 纯标签建议。</summary>
public static partial class Controls
{
    /// <summary>芯片槽位（持有关闭钮交互对，供绘制读悬停/按下态）。</summary>
    private sealed class ChipSlot
    {
        public required InteractionState Interaction { get; init; }
        public InteractionState? CloseInteraction { get; init; }
        public bool Selected { get; set; }
        public bool Enabled { get; set; } = true;
    }

    static Element ChipCore(
        InteractionState interaction, string label, bool selected, bool selectable, bool enabled,
        Action? onClick, Element? leading, Action? onClose, InteractionState? closeInteraction)
    {
        var theme = ThemeAmbient.Current;
        var slot = new ChipSlot { Interaction = interaction, CloseInteraction = closeInteraction, Selected = selected, Enabled = enabled };

        // 前导视觉：可选型选中时对勾替换前导图标（Material3 FilterChip/InputChip 语义）。
        Element? leadVisual = selected && selectable
            ? new Controls.Icon(IconImages.Check16, 16, theme.TextOnAccentFillColorPrimary, true)
            : leading;
        var hasLead = leadVisual is not null;

        var children = new System.Collections.Generic.List<Element>();
        if (leadVisual is not null)
            children.Add(leadVisual);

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
            var closeSemantics = new SemanticsConfiguration();
            closeSemantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
            children.Add(new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .CustomDraw(slot, scope =>
                    {
                        var b = scope.SpaceBounds;
                        var st = closeInteraction?.Source.CaptureState(ThemeAmbient.Current, enabled)
                            ?? new VisualState(false, false, false, enabled, ThemeAmbient.Current);
                        if (enabled && (st.Hovered || st.Pressed))
                        {
                            scope.Fill(
                                new Rect(b.X, b.Y, b.Width, b.Height),
                                CornerRadius.All(Math.Min(b.Width, b.Height) / 2),
                                st.Pressed ? ThemeAmbient.Current.SubtleFillColorTertiary : ThemeAmbient.Current.SubtleFillColorSecondary);
                        }

                        scope.FillGlyph(
                            IconGlyphs.Close16,
                            new Point(b.X + b.Width / 2, b.Y + b.Height / 2),
                            enabled ? ThemeAmbient.Current.TextFillColorSecondary : ThemeAmbient.Current.TextFillColorDisabled,
                            0.75);
                    })
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onClose.Invoke();
                    }) { Enabled = enabled, InteractionSource = closeInteraction?.Source })
                    .Then(new SemanticsElement(closeSemantics))
                    .Then(new SizeElement(24, 24)),
            });
        }

        Action activate = () =>
        {
            if (enabled)
                onClick?.Invoke();
        };

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
        semantics.Set(SemanticsProperties.Selected, selected);

        // 内边距（Material3）：无前导 16；有前导左 8；带关闭钮右 8。
        var padding = new Thickness(
            hasLead ? 8 : 16,
            5,
            onClose is not null ? 8 : 16,
            6);

        Modifier modifier = Modifier.Empty
            .CustomDraw(slot, scope => DrawChip(scope, slot))
            .Then(new ClickableElement(activate) { Enabled = enabled, InteractionSource = interaction.Source })
            .Then(new FocusableElement(existingNode: interaction.Focusable))
            .Then(new SemanticsElement(semantics))
            .Then(new KeyActivateElement(activate) { Enabled = enabled })
            .Then(new MinSizeElement(null, 32))
            .Then(new PaddingElement(padding));

        return new Container
        {
            Layout = LayoutKind.Row,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = modifier,
            Children = children,
        };
    }

    /// <summary>芯片绘制：选中强调底（悬停/按下加深）、未选透明底+描边（悬停/按下应用 Subtle 底），键盘聚焦环。</summary>
    static void DrawChip(DrawScope scope, ChipSlot slot)
    {
        var theme = ThemeAmbient.Current;
        var state = slot.Interaction.Source.CaptureState(theme, slot.Enabled);
        var bounds = scope.SpaceBounds;
        // Material3 芯片圆角 8dp。
        var radius = CornerRadius.All(8);

        if (slot.Selected)
        {
            var fill = !slot.Enabled ? theme.AccentFillColorDisabled
                : state.Pressed ? theme.AccentFillColorTertiary
                : state.Hovered ? theme.AccentFillColorSecondary
                : theme.AccentFillColorDefault;
            scope.Fill(bounds, radius, fill);
        }
        else
        {
            if (slot.Enabled && state.Pressed)
                scope.Fill(bounds, radius, theme.SubtleFillColorTertiary);
            else if (slot.Enabled && state.Hovered)
                scope.Fill(bounds, radius, theme.SubtleFillColorSecondary);
            scope.Stroke(bounds, radius, theme.ControlStrokeColorDefault, 1);
        }

        if (slot.Enabled && state.KeyboardFocused)
        {
            scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(9), theme.FocusStrokeColorOuter, 1);
            scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
        }
    }

    /// <summary>辅助芯片（Compose AssistChip）：图标 + 标签，无选中态。</summary>
    [Composable]
    public static Element AssistChip_Render(
        RenderContext ctx, string label, Action? onClick = null,
        Element? leadingIcon = null, bool enabled = true)
    {
        var interaction = ctx.UseInteraction();
        return ChipCore(interaction, label, selected: false, selectable: false, enabled, onClick, leadingIcon, onClose: null, closeInteraction: null);
    }

    /// <summary>筛选芯片（Compose FilterChip）：点击切换选中（回调收新值），选中带勾且勾替换前导图标。</summary>
    [Composable]
    public static Element FilterChip_Render(
        RenderContext ctx, string label, bool selected, Action<bool>? onSelected = null,
        Element? leadingIcon = null, bool enabled = true)
    {
        var interaction = ctx.UseInteraction();
        return ChipCore(interaction, label, selected, selectable: true, enabled,
            () =>
            {
                if (enabled)
                    onSelected?.Invoke(!selected);
            },
            leadingIcon, onClose: null, closeInteraction: null);
    }

    /// <summary>输入芯片（Compose InputChip）：前置元素 + 标签 + 关闭钮（回调与主体点击分离，关闭钮独立交互源与语义）。</summary>
    [Composable]
    public static Element InputChip_Render(
        RenderContext ctx, string label, Action? onClick = null, Action? onClose = null,
        Element? leadingElement = null, bool enabled = true, bool selected = false)
    {
        var interaction = ctx.UseInteraction();
        var closeInteraction = ctx.UseInteraction();
        return ChipCore(interaction, label, selected, selectable: true, enabled, onClick, leadingElement, onClose, closeInteraction);
    }

    /// <summary>建议芯片（Compose SuggestionChip）：纯标签建议项。</summary>
    [Composable]
    public static Element SuggestionChip_Render(
        RenderContext ctx, string label, Action? onClick = null, bool enabled = true)
    {
        var interaction = ctx.UseInteraction();
        return ChipCore(interaction, label, selected: false, selectable: false, enabled, onClick, leading: null, onClose: null, closeInteraction: null);
    }
}
