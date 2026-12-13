using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>导航条族（函数组件）：面包屑、选择条、分段按钮、底部导航栏。</summary>
public static partial class Controls
{
    [Composable]
    public static Element BreadcrumbBar_Render(
        RenderContext ctx, IReadOnlyList<string> items,
        Action<int>? onItemClick = null, bool enabled = true)
    {
        var theme = ThemeAmbient.Current;
        var children = new System.Collections.Generic.List<Element>(items.Count * 2);
        for (var i = 0; i < items.Count; i++)
        {
            var index = i;
            if (i > 0)
            {
                children.Add(new Text
                {
                    Value = "›",
                    Style = LocalTextStyle.Current with { Color = theme.TextFillColorTertiary },
                });
            }

            children.Add(new Container
            {
                Layout = LayoutKind.Box,
                Modifier = Modifier.Empty
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onItemClick?.Invoke(index);
                    }) { Enabled = enabled })
                    .Then(new PaddingElement(new Thickness(4, 2, 4, 2))),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = items[i],
                        Style = LocalTextStyle.Current with
                        {
                            Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                        },
                    },
                },
            });
        }

        return new Container
        {
            Layout = LayoutKind.Row,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children = children,
        };
    }

    private sealed class SelectorSlot
    {
        public int SelectedIndex { get; set; } = -1;
        public bool Enabled { get; set; } = true;
    }

    [Composable]
    public static Element SelectorBar_Render(
        RenderContext ctx, IReadOnlyList<string> items, int selectedIndex,
        Action<int>? onSelectionChanged, bool enabled = true)
    {
        var theme = ThemeAmbient.Current;
        var slot = ctx.UseMemo(() => new SelectorSlot());
        slot.SelectedIndex = selectedIndex;
        slot.Enabled = enabled;

        var children = new System.Collections.Generic.List<Element>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var index = i;
            var selected = i == selectedIndex;
            var draw = new Action<DrawScope>(scope =>
            {
                var bounds = scope.SpaceBounds;
                var radius = CornerRadius.All(bounds.Height / 2);
                if (selected)
                    scope.Fill(bounds, radius, theme.SubtleFillColorSecondary);
                scope.Stroke(bounds, radius, theme.DividerStrokeColorDefault, 1);
            });

            children.Add(new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new CustomDrawElement(slot, draw))
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onSelectionChanged?.Invoke(index);
                    }) { Enabled = enabled })
                    .Then(new MinSizeElement(null, 32))
                    .Then(new PaddingElement(new Thickness(12, 5, 12, 6))),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = items[i],
                        Style = LocalTextStyle.Current with
                        {
                            Weight = selected ? FontWeight.SemiBold : FontWeight.Normal,
                            Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                        },
                    },
                },
            });
        }

        return new Container
        {
            Layout = LayoutKind.Row,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children = children,
        };
    }

    [Composable]
    public static Element SegmentedButton_Render(
        RenderContext ctx, IReadOnlyList<string> items, int selectedIndex,
        Action<int>? onSelectionChanged, bool enabled = true)
    {
        var theme = ThemeAmbient.Current;
        var slot = ctx.UseMemo(() => new SelectorSlot());
        slot.SelectedIndex = selectedIndex;
        slot.Enabled = enabled;

        var children = new System.Collections.Generic.List<Element>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var index = i;
            var selected = i == selectedIndex;
            var radius = new CornerRadius(
                i == 0 ? 4 : 0,
                i == items.Count - 1 ? 4 : 0,
                i == items.Count - 1 ? 4 : 0,
                i == 0 ? 4 : 0);
            var draw = new Action<DrawScope>(scope =>
            {
                var bounds = scope.SpaceBounds;
                if (selected)
                    scope.Fill(bounds, radius, theme.ControlFillColorSecondary);
                scope.Stroke(bounds, radius, theme.CardStrokeColorDefault, 1);
            });

            children.Add(new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new CustomDrawElement(slot, draw))
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onSelectionChanged?.Invoke(index);
                    }) { Enabled = enabled })
                    .Then(new MinSizeElement(null, 36))
                    .Then(new PaddingElement(new Thickness(12, 6, 12, 7))),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = items[i],
                        Style = LocalTextStyle.Current with
                        {
                            Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                        },
                    },
                },
            });
        }

        return new Container
        {
            Layout = LayoutKind.Row,
            Spacing = 0,
            VerticalAlignment = VerticalAlignment.Center,
            Children = children,
        };
    }

    [Composable]
    public static Element NavigationBar_Render(
        RenderContext ctx, IReadOnlyList<string> labels, IReadOnlyList<Element?>? icons,
        int selectedIndex, Action<int>? onSelectedChange, bool enabled = true)
    {
        var theme = ThemeAmbient.Current;

        var destinations = new System.Collections.Generic.List<Element>(labels.Count);
        for (var i = 0; i < labels.Count; i++)
        {
            var index = i;
            var selected = i == selectedIndex;
            var icon = icons is not null && i < icons.Count ? icons[i]
                : new Text
                {
                    Value = labels[i].Length > 0 ? labels[i][..1] : "?",
                    Style = LocalTextStyle.Current with { Color = theme.TextFillColorPrimary },
                };

            destinations.Add(new Container
            {
                Layout = LayoutKind.Column,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
                Spacing = 2,
                Modifier = Modifier.Empty
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onSelectedChange?.Invoke(index);
                    }) { Enabled = enabled })
                    .Then(new PaddingElement(new Thickness(4, 4, 4, 4))),
                Children = new Element[]
                {
                    new Container
                    {
                        Layout = LayoutKind.Box,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Modifier = Modifier.Empty
                            .Then(new CustomDrawElement(null, scope =>
                            {
                                if (selected)
                                {
                                    var bounds = scope.SpaceBounds;
                                    scope.Fill(bounds, CornerRadius.All(bounds.Height / 2), theme.AccentFillColorSecondary);
                                }
                            }))
                            .Then(new SizeElement(56, 32)),
                        Children = new Element[] { icon! },
                    },
                    new Text
                    {
                        Value = labels[i],
                        Style = LocalTextStyle.Current with
                        {
                            FontSize = 12,
                            Color = enabled
                                ? (selected ? theme.TextFillColorPrimary : theme.TextFillColorSecondary)
                                : theme.TextFillColorDisabled,
                        },
                    },
                },
            });
        }

        return new Container
        {
            Layout = LayoutKind.Box,
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(null, scope =>
                {
                    var bounds = scope.SpaceBounds;
                    scope.Fill(bounds, CornerRadius.Zero, theme.SolidBackgroundFillColorBase);
                    scope.Stroke(
                        new Rect(bounds.X, bounds.Y, bounds.Width, 1),
                        CornerRadius.Zero,
                        theme.DividerStrokeColorDefault,
                        1);
                }))
                .Then(new MinSizeElement(null, 64))
                .Then(new PaddingElement(new Thickness(8, 4, 8, 6))),
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Row,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = destinations,
                },
            },
        };
    }
}
