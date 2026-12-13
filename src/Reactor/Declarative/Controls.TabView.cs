using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>标签数据（TabView 用）：标题 + 内容 + 可否关闭。</summary>
public sealed record TabData(string Header, Element Content, bool Closable = true);

/// <summary>标签视图（函数组件）：标签行（选中指示 + 关闭钮 + 新增钮）+ 内容区切换。</summary>
public static partial class Controls
{
    private sealed class TabViewSlot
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
    public static Element TabView_Render(
        RenderContext ctx, IReadOnlyList<TabData> tabs, int selectedIndex,
        Action<int>? onSelectionChanged, Action? onAddTab = null,
        Action<int>? onCloseTab = null, bool enabled = true)
    {
        var slot = ctx.UseMemo(() => new TabViewSlot());
        var theme = ThemeAmbient.Current;

        var headers = new List<Element>(tabs.Count + 1);
        for (var i = 0; i < tabs.Count; i++)
        {
            var index = i;
            var selected = i == selectedIndex;
            var interaction = slot.For(i);
            var tab = tabs[i];

            var headerChildren = new List<Element>
            {
                new Text
                {
                    Value = tab.Header,
                    Style = LocalTextStyle.Current with
                    {
                        Color = enabled
                            ? (selected ? theme.TextFillColorPrimary : theme.TextFillColorSecondary)
                            : theme.TextFillColorDisabled,
                    },
                },
            };
            if (tab.Closable && onCloseTab is not null)
            {
                headerChildren.Add(new Container
                {
                    Layout = LayoutKind.Box,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Modifier = Modifier.Empty
                        .Then(new ClickableElement(() =>
                        {
                            if (enabled)
                                onCloseTab.Invoke(index);
                        }) { Enabled = enabled })
                        .Then(new SizeElement(18, 18)),
                    Children = new Element[]
                    {
                        new Text
                        {
                            Value = "✕",
                            Style = LocalTextStyle.Current with { FontSize = 10, Color = theme.TextFillColorSecondary },
                        },
                    },
                });
            }

            headers.Add(new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new CustomDrawElement(null, scope =>
                    {
                        var bounds = scope.SpaceBounds;
                        var state = interaction.Source.CaptureState(theme, enabled);
                        if (selected)
                            scope.Fill(bounds, CornerRadius.Zero, theme.SolidBackgroundFillColorBase);
                        else if (enabled && state.Hovered)
                            scope.Fill(bounds, CornerRadius.Zero, theme.SubtleFillColorTertiary);
                        if (selected)
                        {
                            scope.Fill(
                                new Rect(bounds.X, bounds.Y, bounds.Width, 2),
                                CornerRadius.Zero,
                                theme.AccentFillColorDefault);
                        }
                    }))
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onSelectionChanged?.Invoke(index);
                    }) { Enabled = enabled, InteractionSource = interaction.Source })
                    .Then(new FocusableElement(existingNode: interaction.Focusable))
                    .Then(new MinSizeElement(null, 36))
                    .Then(new PaddingElement(new Thickness(12, 6, 12, 7))),
                Children = new Element[]
                {
                    new Container
                    {
                        Layout = LayoutKind.Row,
                        Spacing = 6,
                        VerticalAlignment = VerticalAlignment.Center,
                        Children = headerChildren,
                    },
                },
            });
        }

        if (onAddTab is not null)
        {
            headers.Add(new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onAddTab.Invoke();
                    }) { Enabled = enabled })
                    .Then(new SizeElement(28, 28)),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = "+",
                        Style = LocalTextStyle.Current with { Color = theme.TextFillColorSecondary },
                    },
                },
            });
        }

        var content = selectedIndex >= 0 && selectedIndex < tabs.Count
            ? tabs[selectedIndex].Content
            : new Container { Layout = LayoutKind.Box };

        return new Container
        {
            Layout = LayoutKind.Column,
            Spacing = 10,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Row,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = headers,
                },
                new Container
                {
                    Layout = LayoutKind.Box,
                    Modifier = Modifier.Empty
                        .Then(new CustomDrawElement(null, scope =>
                        {
                            var bounds = scope.SpaceBounds;
                            scope.Stroke(
                                new Rect(bounds.X, bounds.Y, bounds.Width, 1),
                                CornerRadius.Zero,
                                theme.DividerStrokeColorDefault,
                                1);
                        })),
                },
                content,
            },
        };
    }
}
