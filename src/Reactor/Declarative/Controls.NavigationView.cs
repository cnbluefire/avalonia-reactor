using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>导航视图数据项：标题 + 图标 + 内容（选中时显示在内容区）。</summary>
public sealed record NavigationItem(string Label, Element? Icon = null, Element? Content = null);

/// <summary>导航视图（函数组件）：左侧导航窗格（展开/紧凑双态）+ 顶栏（返回/窗格开关/标题）+ 内容切换。</summary>
public static partial class Controls
{
    private sealed class NavigationViewSlot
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

    [Composable]
    public static Element NavigationView_Render(
        RenderContext ctx, IReadOnlyList<NavigationItem> items, int selectedIndex,
        Action<int>? onSelectionChanged, Element? headerContent = null,
        Element? footerContent = null, bool isPaneOpen = true,
        Action<bool>? onPaneOpenChanged = null, bool isBackEnabled = false,
        Action? onBackRequested = null, bool enabled = true)
    {
        var slot = ctx.UseMemo(() => new NavigationViewSlot());
        var theme = ThemeAmbient.Current;

        var paneChildren = new List<Element>();
        if (headerContent is not null)
            paneChildren.Add(headerContent);

        for (var i = 0; i < items.Count; i++)
        {
            var index = i;
            var item = items[i];
            var selected = i == selectedIndex;
            var interaction = slot.For(i);

            var rowChildren = new List<Element>();
            if (selected && isPaneOpen)
            {
                rowChildren.Add(new Container
                {
                    Layout = LayoutKind.Box,
                    Modifier = Modifier.Empty
                        .Then(new BackgroundElement(theme.AccentFillColorDefault))
                        .Then(new SizeElement(3, 20)),
                });
            }

            rowChildren.Add(item.Icon ?? new Text
            {
                Value = item.Label.Length > 0 ? item.Label[..1] : "?",
                Style = TextStyle.Default with { Color = theme.TextFillColorPrimary },
            });

            if (isPaneOpen)
            {
                rowChildren.Add(new Text
                {
                    Value = item.Label,
                    Style = TextStyle.Default with
                    {
                        Weight = selected ? FontWeight.SemiBold : FontWeight.Normal,
                        Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                    },
                });
            }

            paneChildren.Add(new Container
            {
                Layout = LayoutKind.Row,
                Spacing = 10,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Modifier = Modifier.Empty
                    .Then(new BackgroundElement(selected ? theme.SubtleFillColorSecondary : theme.SubtleFillColorTransparent))
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onSelectionChanged?.Invoke(index);
                    }) { Enabled = enabled, InteractionSource = interaction.Source })
                    .Then(new FocusableElement(existingNode: interaction.Focusable))
                    .Then(new MinSizeElement(null, 40))
                    .Then(new PaddingElement(new Thickness(10, 6, 10, 7))),
                Children = rowChildren,
            });
        }

        paneChildren.Add(new Container { Layout = LayoutKind.Box, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch });
        if (footerContent is not null)
            paneChildren.Add(footerContent);

        var pane = new Container
        {
            Layout = LayoutKind.Column,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Stretch,
            Modifier = Modifier.Empty
                .Then(new BackgroundElement(theme.CardBackgroundFillColorDefault))
                .Then(new SizeElement(isPaneOpen ? 320 : 48, null))
                .Then(new PaddingElement(new Thickness(4, 8, 4, 8))),
            Children = paneChildren,
        };

        var topBarChildren = new List<Element>();
        if (isBackEnabled)
        {
            topBarChildren.Add(new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onBackRequested?.Invoke();
                    }) { Enabled = enabled })
                    .Then(new SizeElement(36, 36)),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = "←",
                        Style = TextStyle.Default with { FontSize = 16, Color = theme.TextFillColorPrimary },
                    },
                },
            });
        }

        topBarChildren.Add(new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .Then(new ClickableElement(() =>
                {
                    if (enabled)
                        onPaneOpenChanged?.Invoke(!isPaneOpen);
                }) { Enabled = enabled })
                .Then(new SizeElement(36, 36)),
            Children = new Element[]
            {
                new Text
                {
                    Value = "☰",
                    Style = TextStyle.Default with { Color = theme.TextFillColorPrimary },
                },
            },
        });

        if (selectedIndex >= 0 && selectedIndex < items.Count)
        {
            topBarChildren.Add(new Text
            {
                Value = items[selectedIndex].Label,
                Style = TextStyle.Default with { FontSize = 16, Weight = FontWeight.SemiBold, Color = theme.TextFillColorPrimary },
            });
        }

        topBarChildren.Add(new Container { Layout = LayoutKind.Box, HorizontalAlignment = HorizontalAlignment.Stretch });

        var topBar = new Container
        {
            Layout = LayoutKind.Row,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Modifier = Modifier.Empty
                .Then(new MinSizeElement(null, 48))
                .Then(new PaddingElement(new Thickness(8, 4, 12, 4))),
            Children = topBarChildren,
        };

        var content = selectedIndex >= 0 && selectedIndex < items.Count
            ? items[selectedIndex].Content ?? new Container { Layout = LayoutKind.Box }
            : new Container { Layout = LayoutKind.Box };

        return new Container
        {
            Layout = LayoutKind.Row,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Children = new Element[]
            {
                pane,
                new Container
                {
                    Layout = LayoutKind.Column,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch,
                    Spacing = 0,
                    Children = new Element[]
                    {
                        topBar,
                        new Container
                        {
                            Layout = LayoutKind.Box,
                            HorizontalAlignment = HorizontalAlignment.Stretch,
                            VerticalAlignment = VerticalAlignment.Stretch,
                            Padding = new Thickness(16, 12, 16, 16),
                            Children = new Element[] { content },
                        },
                    },
                },
            },
        };
    }
}
