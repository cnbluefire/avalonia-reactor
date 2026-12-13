using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>标题栏（函数组件，对应 WinUI <c>TitleBar</c>）：返回钮 + 图标/标题副标题 + 头内容 + 标题栏按钮（回调面；窗口拖动/系统关闭属宿主职责）。</summary>
public static partial class Controls
{
    [Composable]
    public static Element TitleBar_Render(
        RenderContext ctx, string? title = null, string? subtitle = null,
        Element? icon = null, Element? headerContent = null,
        bool isBackButtonVisible = false, bool isBackEnabled = true, Action? onBackRequested = null,
        bool isPaneToggleButtonVisible = false, bool isPaneToggleEnabled = true, Action? onPaneToggleRequested = null,
        bool showCaptionButtons = false, Action? onMinimize = null, Action? onMaximize = null,
        Action? onClose = null, double height = 48, bool enabled = true)
    {
        var theme = ThemeAmbient.Current;
        // 标题栏按钮的交互态无条件登记（钩子纪律），未显示时闲置。
        var paneToggleInteraction = ctx.UseInteraction();
        var minInteraction = ctx.UseInteraction();
        var maxInteraction = ctx.UseInteraction();
        var closeInteraction = ctx.UseInteraction();

        Element CaptionButton(string glyph, Action? action, bool isClose, InteractionState interaction)
        {
            return new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new CustomDrawElement(null, scope =>
                    {
                        var bounds = scope.SpaceBounds;
                        var state = interaction.Source.CaptureState(theme, enabled);
                        // 标题栏按钮底：常态透明；悬停灰、关闭悬停系统红 #E81123 / 按下 #F1707A（WinUI 模板口径）。
                        if (enabled && state.Pressed)
                        {
                            scope.Fill(bounds, CornerRadius.Zero,
                                isClose ? Color.FromRgb(241, 112, 122) : theme.SubtleFillColorTertiary);
                        }
                        else if (enabled && state.Hovered)
                        {
                            scope.Fill(bounds, CornerRadius.Zero,
                                isClose ? Color.FromRgb(232, 17, 35) : theme.SubtleFillColorSecondary);
                        }
                    }))
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            action?.Invoke();
                    }) { Enabled = enabled, InteractionSource = interaction.Source })
                    .Then(new SizeElement(46, height)),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = glyph,
                        Style = LocalTextStyle.Current with
                        {
                            FontSize = 11,
                            Color = theme.TextFillColorPrimary,
                        },
                    },
                },
            };
        }

        var children = new List<Element>();

        if (isBackButtonVisible)
        {
            // 返回钮：宽 40（TitleBarBackButtonWidth）、Margin 2、纵向拉伸满栏高（模板口径）。
            children.Add(new Container
            {
                Layout = LayoutKind.Box,
                Modifier = Modifier.Empty.Then(new PaddingElement(new Thickness(2, 2, 2, 2))),
                Children = new Element[]
                {
                    new Container
                    {
                        Layout = LayoutKind.Box,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Modifier = Modifier.Empty
                            .Then(new ClickableElement(() =>
                            {
                                if (enabled && isBackEnabled)
                                    onBackRequested?.Invoke();
                            }) { Enabled = enabled && isBackEnabled })
                            .Then(new SizeElement(40, height - 4)),
                        Children = new Element[]
                        {
                            new Controls.Icon(IconImages.NavBack16, 16,
                                enabled && isBackEnabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                                enabled && isBackEnabled),
                        },
                    },
                },
            });
        }

        if (isPaneToggleButtonVisible)
        {
            // 窗格切换钮：宽 40（TitleBarPaneToggleButtonWidth）、Margin 2、纵向拉伸满栏高。
            children.Add(new Container
            {
                Layout = LayoutKind.Box,
                Modifier = Modifier.Empty.Then(new PaddingElement(new Thickness(2, 2, 2, 2))),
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
                                var bounds = scope.SpaceBounds;
                                var state = paneToggleInteraction.Source.CaptureState(theme, enabled && isPaneToggleEnabled);
                                if (enabled && isPaneToggleEnabled && state.Pressed)
                                    scope.Fill(bounds, CornerRadius.All(UiTheme.ControlCornerRadius), theme.SubtleFillColorTertiary);
                                else if (enabled && isPaneToggleEnabled && state.Hovered)
                                    scope.Fill(bounds, CornerRadius.All(UiTheme.ControlCornerRadius), theme.SubtleFillColorSecondary);
                                if (state.KeyboardFocused)
                                    scope.Stroke(bounds, CornerRadius.All(UiTheme.ControlCornerRadius), theme.FocusStrokeColorOuter, 1);
                            }))
                            .Then(new ClickableElement(() =>
                            {
                                if (enabled && isPaneToggleEnabled)
                                    onPaneToggleRequested?.Invoke();
                            }) { Enabled = enabled && isPaneToggleEnabled, InteractionSource = paneToggleInteraction.Source })
                            .Then(new FocusableElement(existingNode: paneToggleInteraction.Focusable))
                            .Then(new KeyActivateElement(() =>
                            {
                                if (enabled && isPaneToggleEnabled)
                                    onPaneToggleRequested?.Invoke();
                            }) { Enabled = enabled && isPaneToggleEnabled })
                            .Then(new SizeElement(40, height - 4)),
                        Children = new Element[]
                        {
                            new Controls.Icon(IconImages.NavHamburger16, 16,
                                enabled && isPaneToggleEnabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                                enabled && isPaneToggleEnabled),
                        },
                    },
                },
            });
        }

        if (icon is not null)
            children.Add(icon);

        if (title is not null || subtitle is not null)
        {
            var textChildren = new List<Element>();
            if (!string.IsNullOrEmpty(title))
            {
                textChildren.Add(new Text
                {
                    Value = title,
                    Style = LocalTextStyle.Current with
                    {
                        Weight = FontWeight.SemiBold,
                        Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                    },
                });
            }

            if (!string.IsNullOrEmpty(subtitle))
            {
                textChildren.Add(new Text
                {
                    Value = subtitle,
                    Style = LocalTextStyle.Current with
                    {
                        FontSize = 12,
                        Color = enabled ? theme.TextFillColorSecondary : theme.TextFillColorDisabled,
                    },
                });
            }

            children.Add(new Container
            {
                Layout = LayoutKind.Column,
                Spacing = 1,
                VerticalAlignment = VerticalAlignment.Center,
                Children = textChildren,
            });
        }

        children.Add(new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        });

        if (headerContent is not null)
            children.Add(headerContent);

        if (showCaptionButtons)
        {
            children.Add(CaptionButton("─", onMinimize, isClose: false, minInteraction));
            children.Add(CaptionButton("▢", onMaximize, isClose: false, maxInteraction));
            children.Add(CaptionButton("✕", onClose, isClose: true, closeInteraction));
        }

        return new Container
        {
            Layout = LayoutKind.Row,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Modifier = Modifier.Empty
                .Then(new MinSizeElement(null, height))
                .Then(new PaddingElement(new Thickness(12, 0, 0, 0))),
            Children = children,
        };
    }
}
