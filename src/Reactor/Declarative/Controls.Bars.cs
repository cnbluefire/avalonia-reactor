using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>选择条视觉样式（三合一）：SelectorBar 胶囊 / Segmented 连体段 / TabRow 下划线标签行。</summary>
public enum SelectorBarStyle
{
    SelectorBar,
    Segmented,
    TabRow,
}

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
                children.Add(new Controls.Icon(
                    IconImages.ChevronRight8, 8, theme.TextFillColorTertiary, enabled));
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
        public Dictionary<int, InteractionState> Interactions { get; } = new();

        public InteractionState For(int index)
        {
            if (!Interactions.TryGetValue(index, out var interaction))
            {
                var source = new InteractionSource();
                interaction = new InteractionState(source, new Focusable { InteractionSource = source });
                Interactions[index] = interaction;
            }

            return interaction;
        }
    }

    [Composable]
    public static Element SelectorBar_Render(
        RenderContext ctx, IReadOnlyList<string> items, int selectedIndex,
        Action<int>? onSelectionChanged, bool enabled = true,
        SelectorBarStyle style = SelectorBarStyle.SelectorBar, Element? content = null)
    {
        var theme = ThemeAmbient.Current;
        var slot = ctx.UseMemo(() => new SelectorSlot());
        slot.SelectedIndex = selectedIndex;
        slot.Enabled = enabled;

        Element SelectorItem(int index, bool selected)
        {
            var draw = new Action<DrawScope>(scope =>
            {
                var bounds = scope.SpaceBounds;
                var radius = CornerRadius.All(bounds.Height / 2);
                if (selected)
                    scope.Fill(bounds, radius, theme.SubtleFillColorSecondary);
                scope.Stroke(bounds, radius, theme.DividerStrokeColorDefault, 1);
            });

            return new Container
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
                        Value = items[index],
                        Style = LocalTextStyle.Current with
                        {
                            Weight = selected ? FontWeight.SemiBold : FontWeight.Normal,
                            Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                        },
                    },
                },
            };
        }

        Element SegmentedItem(int index, bool selected)
        {
            var radius = new CornerRadius(
                index == 0 ? 4 : 0,
                index == items.Count - 1 ? 4 : 0,
                index == items.Count - 1 ? 4 : 0,
                index == 0 ? 4 : 0);
            var draw = new Action<DrawScope>(scope =>
            {
                var bounds = scope.SpaceBounds;
                if (selected)
                    scope.Fill(bounds, radius, theme.ControlFillColorSecondary);
                scope.Stroke(bounds, radius, theme.CardStrokeColorDefault, 1);
            });

            return new Container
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
                        Value = items[index],
                        Style = LocalTextStyle.Current with
                        {
                            Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                        },
                    },
                },
            };
        }

        Element TabRowItem(int index, bool selected)
        {
            var interaction = slot.For(index);
            var semantics = new SemanticsConfiguration();
            semantics.Set(SemanticsProperties.Role, SemanticsRole.Tab);
            semantics.Set(SemanticsProperties.Selected, selected);
            return new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .CustomDraw(interaction, scope => DrawTab(scope, selected, enabled, interaction.Source))
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onSelectionChanged?.Invoke(index);
                    }) { Enabled = enabled, InteractionSource = interaction.Source })
                    .Then(new FocusableElement(existingNode: interaction.Focusable))
                    .Then(new SemanticsElement(semantics))
                    .Then(new KeyActivateElement(() =>
                    {
                        if (enabled)
                            onSelectionChanged?.Invoke(index);
                    }) { Enabled = enabled, Holder = interaction })
                    .Then(new MinSizeElement(null, 32))
                    .Then(new PaddingElement(new Thickness(16, 12, 16, 12))),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = items[index],
                        Style = LocalTextStyle.Current with
                        {
                            Color = enabled
                                ? (selected ? theme.TextFillColorPrimary : theme.TextFillColorSecondary)
                                : theme.TextFillColorDisabled,
                        },
                    },
                },
            };
        }

        var children = new System.Collections.Generic.List<Element>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var selected = i == selectedIndex;
            children.Add(style switch
            {
                SelectorBarStyle.Segmented => SegmentedItem(i, selected),
                SelectorBarStyle.TabRow => TabRowItem(i, selected),
                _ => SelectorItem(i, selected),
            });
        }

        Element bar;
        if (style == SelectorBarStyle.TabRow)
        {
            var semantics = new SemanticsConfiguration();
            semantics.Set(SemanticsProperties.SelectableGroup, true);
            bar = new Container
            {
                Layout = LayoutKind.Row,
                Spacing = 0,
                VerticalAlignment = VerticalAlignment.Center,
                Modifier = new SemanticsElement(semantics),
                Children = children,
            };
        }
        else
        {
            bar = new Container
            {
                Layout = LayoutKind.Row,
                Spacing = style == SelectorBarStyle.Segmented ? 0 : 4,
                VerticalAlignment = VerticalAlignment.Center,
                Children = children,
            };
        }

        return content is null
            ? bar
            : new Container
            {
                Layout = LayoutKind.Column,
                Spacing = 8,
                Children = new Element[] { bar, content },
            };
    }

    private sealed class NavigationBarSlot
    {
        public Dictionary<int, InteractionState> Interactions { get; } = new();

        public InteractionState For(int index)
        {
            if (!Interactions.TryGetValue(index, out var interaction))
            {
                var source = new InteractionSource();
                interaction = new InteractionState(source, new Focusable { InteractionSource = source });
                Interactions[index] = interaction;
            }

            return interaction;
        }
    }

    /// <summary>
    /// 底部导航栏（对照 Fluent bottom-nav 规范：图标+标签+选中指示胶囊；无 WinUI 源）。
    /// 选中指示为图标后 56×32 胶囊（Accent 次级色）；未选中悬停/按下给胶囊 subtle 状态层；
    /// 每项可聚焦（键盘环 + Enter/Space 选中），语义 Tab+Selected、条容器 SelectableGroup。
    /// 指示胶囊滑动动画与 SelectorBar 胶囊移动一并留待后续（见 Plan §7.3）。
    /// </summary>
    [Composable]
    public static Element NavigationBar_Render(
        RenderContext ctx, IReadOnlyList<string> labels, IReadOnlyList<Element?>? icons,
        int selectedIndex, Action<int>? onSelectedChange, bool enabled = true)
    {
        var theme = ThemeAmbient.Current;
        var slot = ctx.UseMemo(() => new NavigationBarSlot());

        var destinations = new System.Collections.Generic.List<Element>(labels.Count);
        for (var i = 0; i < labels.Count; i++)
        {
            var index = i;
            var selected = i == selectedIndex;
            var interaction = slot.For(i);

            var textColor = !enabled
                ? theme.TextFillColorDisabled
                : selected ? theme.TextFillColorPrimary : theme.TextFillColorSecondary;
            var icon = icons is not null && i < icons.Count ? icons[i]
                : new Text
                {
                    Value = labels[i].Length > 0 ? labels[i][..1] : "?",
                    Style = LocalTextStyle.Current with { Color = textColor },
                };

            var semantics = new SemanticsConfiguration();
            semantics.Set(SemanticsProperties.Role, SemanticsRole.Tab);
            semantics.Set(SemanticsProperties.Selected, selected);

            destinations.Add(new Container
            {
                Layout = LayoutKind.Column,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
                Spacing = 2,
                Modifier = Modifier.Empty
                    .CustomDraw(interaction, scope =>
                    {
                        var state = interaction.Source.CaptureState(theme, enabled);
                        if (state.KeyboardFocused)
                        {
                            var bounds = scope.SpaceBounds;
                            scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(6), theme.FocusStrokeColorOuter, 1);
                        }
                    })
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onSelectedChange?.Invoke(index);
                    }) { Enabled = enabled, InteractionSource = interaction.Source })
                    .Then(new FocusableElement(existingNode: interaction.Focusable))
                    .Then(new SemanticsElement(semantics))
                    .Then(new KeyActivateElement(() =>
                    {
                        if (enabled)
                            onSelectedChange?.Invoke(index);
                    }) { Enabled = enabled, Holder = interaction })
                    .Then(new PaddingElement(new Thickness(4, 4, 4, 4))),
                Children = new Element[]
                {
                    new Container
                    {
                        Layout = LayoutKind.Box,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Modifier = Modifier.Empty
                            .CustomDraw(interaction, scope =>
                            {
                                if (!enabled)
                                    return;
                                var state = interaction.Source.CaptureState(theme, enabled);
                                var bounds = scope.SpaceBounds;
                                var pillRadius = CornerRadius.All(bounds.Height / 2);
                                if (selected)
                                    scope.Fill(bounds, pillRadius, theme.AccentFillColorSecondary);
                                else if (state.Pressed)
                                    scope.Fill(bounds, pillRadius, theme.SubtleFillColorTertiary);
                                else if (state.Hovered)
                                    scope.Fill(bounds, pillRadius, theme.SubtleFillColorSecondary);
                            })
                            .Then(new SizeElement(56, 32)),
                        Children = new Element[] { icon! },
                    },
                    new Text
                    {
                        Value = labels[i],
                        Style = LocalTextStyle.Current with
                        {
                            FontSize = 12,
                            Color = textColor,
                        },
                    },
                },
            });
        }

        var groupSemantics = new SemanticsConfiguration();
        groupSemantics.Set(SemanticsProperties.SelectableGroup, true);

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
                    Modifier = new SemanticsElement(groupSemantics),
                    Children = destinations,
                },
            },
        };
    }
}
