using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>展开器、翻页视图与页指示点（函数组件）。</summary>
public static partial class Controls
{
    private sealed class ExpanderSlot
    {
        public required InteractionState Interaction { get; init; }
        public bool Expanded { get; set; }
        public bool Enabled { get; set; } = true;
        public Node? Host { get; set; }

        public void DrawChevron(DrawScope scope)
        {
            Host = scope.Node;
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            scope.FillGlyph(
                Expanded ? IconGlyphs.ChevronUp12 : IconGlyphs.ChevronDown12,
                new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2),
                Enabled ? theme.TextFillColorSecondary : theme.TextFillColorDisabled);
        }
    }

    [Composable]
    public static Element Expander_Render(
        RenderContext ctx, string header, Element content, bool expanded,
        Action<bool>? onExpandedChanged, bool enabled = true)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new ExpanderSlot { Interaction = interaction });
        slot.Expanded = expanded;
        slot.Enabled = enabled;

        var theme = ThemeAmbient.Current;
        var headerRow = new Container
        {
            Layout = LayoutKind.Row,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .Then(new ClickableElement(() =>
                {
                    if (enabled)
                        onExpandedChanged?.Invoke(!expanded);
                }) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new PaddingElement(new Thickness(8, 6, 8, 6))),
            Children = new Element[]
            {
                new Text
                {
                    Value = header,
                    Style = LocalTextStyle.Current with
                    {
                        Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                    },
                },
                new Container { Layout = LayoutKind.Box, HorizontalAlignment = HorizontalAlignment.Stretch },
                new Container
                {
                    Layout = LayoutKind.Box,
                    Modifier = Modifier.Empty
                        .Then(new CustomDrawElement(slot, slot.DrawChevron))
                        .Then(new SizeElement(12, 12)),
                },
            },
        };

        var children = new System.Collections.Generic.List<Element> { headerRow };
        if (expanded)
            children.Add(content);

        return new Container
        {
            Layout = LayoutKind.Column,
            Children = children,
        };
    }

    [Composable]
    public static Element FlipView_Render(
        RenderContext ctx, IReadOnlyList<Element> items, int selectedIndex,
        Action<int>? onSelectionChanged, double? width = null, double? height = null)
    {
        var pagerState = ctx.UseMemo(() => new PagerState());
        var current = pagerState.SettledPage;

        ctx.UseEffect(() =>
        {
            if (current != selectedIndex)
                onSelectionChanged?.Invoke(current);
        }, current);

        ctx.UseEffect(() =>
        {
            if (pagerState.SettledPage != selectedIndex)
                pagerState.ScrollToItem(selectedIndex);
        }, selectedIndex);

        _ = pagerState.Offset;
        Element pager = new Pager
        {
            State = pagerState,
            PageCount = () => items.Count,
            PageContent = i => items[i],
            Orientation = ScrollOrientation.Horizontal,
            PageSize = PageSize.Fill,
        };
        if (width is not null || height is not null)
            pager = new Container
            {
                Layout = LayoutKind.Box,
                Modifier = Modifier.Empty.Then(new SizeElement(width, height)),
                Children = new Element[] { pager },
            };

        return pager;
    }

    [Composable]
    public static Element PipsPager_Render(
        RenderContext ctx, PagerState state, int pageCount,
        double dotSize = 6, double spacing = 5, bool enabled = true)
    {
        _ = state.Offset;
        var current = state.CurrentPage;
        var theme = ThemeAmbient.Current;

        var dots = new System.Collections.Generic.List<Element>(pageCount);
        for (var i = 0; i < pageCount; i++)
        {
            var index = i;
            var selected = i == current;
            var w = selected ? dotSize * 2.4 : dotSize;
            dots.Add(new Container
            {
                Layout = LayoutKind.Box,
                Modifier = Modifier.Empty
                    .Then(new CustomDrawElement(null, scope =>
                    {
                        var bounds = scope.SpaceBounds;
                        scope.Fill(
                            bounds,
                            CornerRadius.All(bounds.Height / 2),
                            selected ? theme.AccentFillColorDefault : theme.ControlStrongStrokeColorDefault);
                    }))
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            state.ScrollToItem(index);
                    }) { Enabled = enabled })
                    .Then(new SizeElement(w, dotSize)),
            });
        }

        return new Container
        {
            Layout = LayoutKind.Row,
            Spacing = spacing,
            VerticalAlignment = VerticalAlignment.Center,
            Children = dots,
        };
    }
}
