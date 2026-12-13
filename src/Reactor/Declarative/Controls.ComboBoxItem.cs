using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

public static partial class Controls
{
    private static readonly Thickness ComboBoxItemPadding = new(16, 7, 16, 9);
    private const double ComboBoxItemMinHeight = 36;

    [Composable]
    public static Element ComboBoxItem_Render(
        RenderContext ctx, Action? onClick, bool enabled,
        IReadOnlyList<Element> children, bool selected = false)
    {
        var interaction = ctx.UseInteraction();

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
        semantics.Set(SemanticsProperties.Selected, selected);

        return new Container
        {
            Layout = LayoutKind.Row,
            // 最小宽穿透到文本：旧 ComboBoxItemComponent 的无条件 override 落点（§6.4 核对）。
            PropagateMinConstraints = true,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(interaction.Source, scope => DrawComboBoxItem(scope, selected, enabled, interaction.Source))
                .Then(new ClickableElement(() =>
                {
                    if (enabled)
                        onClick?.Invoke();
                }) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(() =>
                {
                    if (enabled)
                        onClick?.Invoke();
                }) { Enabled = enabled, Holder = interaction.Source })
                .Then(new FillMaxWidthElement())
                .Then(new MinSizeElement(null, ComboBoxItemMinHeight))
                .Then(new PaddingElement(ComboBoxItemPadding)),
            Children = children,
        };
    }

    static void DrawComboBoxItem(DrawScope scope, bool selected, bool enabled, InteractionSource source)
    {
        var theme = ThemeAmbient.Current;
        var state = source.CaptureState(theme, enabled);
        var bounds = scope.SpaceBounds;

        var fillBounds = new Rect(
            bounds.X + 5,
            bounds.Y + 2,
            Math.Max(0, bounds.Width - 10),
            Math.Max(0, bounds.Height - 4));

        Color? background;
        if (selected)
        {
            if (!state.Enabled || state.Pressed)
                background = theme.SubtleFillColorSecondary;
            else if (state.Hovered)
                background = theme.SubtleFillColorTertiary;
            else if (state.Focused)
                background = theme.SubtleFillColorSecondary;
            else
                background = theme.SubtleFillColorTertiary;
        }
        else if (!state.Enabled)
        {
            background = theme.SubtleFillColorDisabled;
        }
        else if (state.Pressed)
        {
            background = theme.SubtleFillColorTertiary;
        }
        else if (state.Hovered || state.Focused)
        {
            background = theme.SubtleFillColorSecondary;
        }
        else
        {
            background = null;
        }

        if (background is { } color)
            scope.Fill(fillBounds, CornerRadius.All(3), color);

        // 模板 FocusVisualMargin=-3：键盘聚焦项在高亮区内描焦点环。
        if (state.KeyboardFocused)
        {
            scope.Stroke(fillBounds, CornerRadius.All(3), theme.FocusStrokeColorOuter, 1);
            scope.Stroke(fillBounds.Deflate(Thickness.All(1)), CornerRadius.All(2), theme.FocusStrokeColorInner, 1);
        }

        if (selected)
        {
            var pillHeight = state.Pressed ? 16 * 0.625 : 16;
            var pill = new Rect(
                fillBounds.X,
                fillBounds.Y + (fillBounds.Height - pillHeight) / 2,
                3,
                pillHeight);
            scope.Fill(pill, CornerRadius.All(1.5), theme.AccentFillColorDefault);
        }
    }
}
