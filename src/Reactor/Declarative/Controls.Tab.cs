using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

public static partial class Controls
{
    private static readonly Thickness TabPadding = new(16, 12, 16, 12);
    private const double TabMinHeight = 32;
    private const double TabIndicatorHeight = 3;

    /// <summary>Tab 的槽位状态（焦点目标 + 当前激活委托，键盘激活持有人）。</summary>
    internal sealed class TabState
    {
        public required Focusable Focusable { get; init; }
        public Action Activate { get; set; } = () => { };
        public bool Enabled { get; set; }
    }

    [Composable]
    public static Element Tab_Render(
        RenderContext ctx, bool selected, Action? onClick, bool enabled,
        IReadOnlyList<Element> children)
    {
        var interaction = ctx.UseInteraction();
        var state = ctx.UseMemo(() => new TabState { Focusable = interaction.Focusable });
        state.Enabled = enabled;
        state.Activate = () =>
        {
            if (enabled)
                onClick?.Invoke();
        };

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Tab);
        semantics.Set(SemanticsProperties.Selected, selected);

        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(state, scope => DrawTab(scope, selected, enabled, interaction.Source))
                .Then(new ClickableElement(() =>
                {
                    if (enabled)
                        onClick?.Invoke();
                }) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(() => state.Activate()) { Enabled = enabled, Holder = state })
                .Then(new MinSizeElement(null, TabMinHeight))
                .Then(new PaddingElement(TabPadding)),
            Children = children,
        };
    }

    static void DrawTab(DrawScope scope, bool selected, bool enabled, InteractionSource source)
    {
        var theme = ThemeAmbient.Current;
        var state = source.CaptureState(theme, enabled);
        var bounds = scope.SpaceBounds;
        var radius = CornerRadius.All(UiTheme.ControlCornerRadius);

        Color? background = !state.Enabled ? null
            : state.Pressed ? theme.SubtleFillColorTertiary
            : state.Hovered ? theme.SubtleFillColorSecondary
            : null;
        if (background is { } color)
            scope.Fill(bounds, radius, color);

        if (selected)
        {
            var indicator = new Rect(bounds.X, bounds.Bottom - TabIndicatorHeight, bounds.Width, TabIndicatorHeight);
            scope.Fill(
                indicator,
                CornerRadius.All(TabIndicatorHeight / 2),
                state.Enabled ? theme.AccentFillColorDefault : theme.AccentFillColorDisabled);
        }

        if (state.KeyboardFocused)
        {
            scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(UiTheme.ControlCornerRadius + 1), theme.FocusStrokeColorOuter, 1);
            scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
        }
    }

    [Composable]
    public static Element TabRow_Render(RenderContext ctx, double spacing, IReadOnlyList<Element> children)
    {
        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.SelectableGroup, true);
        return new ContainerElement
        {
            Layout = LayoutKind.Row,
            Spacing = spacing,
            Modifier = new SemanticsElement(semantics),
            Children = children,
        };
    }
}
