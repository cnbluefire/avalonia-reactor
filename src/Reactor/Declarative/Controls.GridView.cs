using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>网格视图（函数组件，对应 WinUI <c>GridView</c>）：虚拟网格 + 选中同步 + 方向键导航。</summary>
public static partial class Controls
{
    private sealed class GridViewItemSlot
    {
        public required InteractionState Interaction { get; init; }
        public bool Selected { get; set; }
        public bool Enabled { get; set; } = true;

        public void Draw(DrawScope scope)
        {
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var radius = CornerRadius.All(UiTheme.ControlCornerRadius);
            var state = Interaction.Source.CaptureState(theme, Enabled);

            if (Selected)
                scope.Fill(bounds, radius, theme.AccentFillColorSecondary);
            else if (Enabled && state.Hovered)
                scope.Fill(bounds, radius, theme.SubtleFillColorTertiary);

            if (Selected)
                scope.Stroke(bounds, radius, theme.AccentFillColorDefault, 1);

            if (state.KeyboardFocused)
            {
                scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(UiTheme.ControlCornerRadius + 1), theme.FocusStrokeColorOuter, 1);
                scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
            }
        }
    }

    [Composable]
    public static Element GridViewItem_Render(
        RenderContext ctx, bool selected, bool enabled = true,
        Action? onClick = null, IReadOnlyList<Element>? children = null)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new GridViewItemSlot { Interaction = interaction });
        slot.Selected = selected;
        slot.Enabled = enabled;
        Action activate = () =>
        {
            if (enabled)
                onClick?.Invoke();
        };

        return new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(slot, slot.Draw))
                .Then(new ClickableElement(activate) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new KeyActivateElement(activate) { Enabled = enabled, Holder = slot })
                .Then(new PaddingElement(new Thickness(8, 20, 8, 20))),
            Children = children ?? Array.Empty<Element>(),
        };
    }

    [Composable]
    public static Element GridView_Render(
        RenderContext ctx, IReadOnlyList<Element> items, int selectedIndex,
        Action<int>? onSelectionChanged, int columns = 3,
        double spacing = 8, double crossSpacing = 8, bool enabled = true,
        ScrollOrientation orientation = ScrollOrientation.Vertical)
    {
        var state = ctx.UseMemo(() => new LazyGridState());

        ctx.UseEffect(() =>
        {
            if (selectedIndex >= 0 && selectedIndex < items.Count)
                state.ScrollToItem(selectedIndex);
        }, selectedIndex);

        bool OnKey(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (!enabled || pass != KeyEventPass.Main || keyEvent.Type != KeyEventType.KeyDown)
                return false;

            var delta = orientation == ScrollOrientation.Vertical
                ? keyEvent.Key switch
                {
                    Key.Right => 1,
                    Key.Left => -1,
                    Key.Down => Math.Max(1, columns),
                    Key.Up => -Math.Max(1, columns),
                    _ => 0,
                }
                : keyEvent.Key switch
                {
                    Key.Down => 1,
                    Key.Up => -1,
                    Key.Right => Math.Max(1, columns),
                    Key.Left => -Math.Max(1, columns),
                    _ => 0,
                };
            if (delta == 0 || items.Count == 0)
                return false;

            onSelectionChanged?.Invoke(Math.Clamp(selectedIndex + delta, 0, items.Count - 1));
            return true;
        }

        var grid = new LazyGrid
        {
            State = state,
            Cells = GridCells.Fixed(Math.Max(1, columns)),
            Orientation = orientation,
            ItemCount = () => items.Count,
            ItemFactory = i => new Controls.GridViewItem(
                selectedIndex == i, enabled,
                () =>
                {
                    if (enabled)
                        onSelectionChanged?.Invoke(i);
                },
                new Element[] { items[i] }),
            KeySelector = i => i,
            Spacing = spacing,
            CrossSpacing = crossSpacing,
        };
        var scrollbar = new Controls.Scrollbar(state, orientation);

        var core = orientation == ScrollOrientation.Vertical
            ? new Container
            {
                Layout = LayoutKind.Row,
                VerticalAlignment = VerticalAlignment.Stretch,
                Children = new Element[] { grid, scrollbar },
            }
            : new Container
            {
                Layout = LayoutKind.Column,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Children = new Element[] { grid, scrollbar },
            };

        return new Container
        {
            Layout = LayoutKind.Box,
            Modifier = Modifier.Empty.Then(new KeyHandlerElement(OnKey)),
            Children = new Element[] { core },
        };
    }
}
