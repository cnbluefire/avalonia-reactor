using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>模态对话框与教学提示（函数组件）：居中模态浮层（焦点陷阱/默认按钮）与锚点教学卡片。</summary>
public static partial class Controls
{
    private sealed class ContentDialogSlot
    {
        public Action? OnCloseRequest { get; set; }

        public bool OnKey(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (pass != KeyEventPass.Main || keyEvent.Type != KeyEventType.KeyDown || keyEvent.Key != Key.Escape)
                return false;

            OnCloseRequest?.Invoke();
            return true;
        }
    }

    [Composable]
    public static Element ContentDialog_Render(
        RenderContext ctx, bool isOpen, string? title, Element? content,
        string? primaryText = null, Action? onPrimaryClick = null,
        string? secondaryText = null, Action? onSecondaryClick = null,
        string? closeText = "关闭", Action? onCloseClick = null,
        Action? onCloseRequest = null, Action? onClosed = null,
        bool isLightDismissEnabled = false, bool enabled = true,
        Element? anchorContent = null, double maxHeight = 560)
    {
        var slot = ctx.UseMemo(() => new ContentDialogSlot());
        slot.OnCloseRequest = onCloseRequest;
        var scrollState = ctx.UseMemo(() => new ScrollState());
        var theme = ThemeAmbient.Current;

        Element? primaryButton = primaryText is null ? null
            : ctx.Button(ButtonVariant.Filled, () =>
            {
                if (enabled)
                {
                    onPrimaryClick?.Invoke();
                    onCloseRequest?.Invoke();
                }
            }, enabled, isDefault: true, TxtElement(primaryText, theme.TextOnAccentFillColorPrimary));

        Element? secondaryButton = secondaryText is null ? null
            : ctx.Button(ButtonVariant.Outlined, () =>
            {
                if (enabled)
                {
                    onSecondaryClick?.Invoke();
                    onCloseRequest?.Invoke();
                }
            }, enabled, false, TxtElement(secondaryText, theme.TextFillColorPrimary));

        Element? closeButton = closeText is null ? null
            : ctx.Button(ButtonVariant.Outlined, () =>
            {
                if (enabled)
                {
                    onCloseClick?.Invoke();
                    onCloseRequest?.Invoke();
                }
            }, enabled, false, TxtElement(closeText, theme.TextFillColorPrimary));

        var panelChildren = new System.Collections.Generic.List<Element>();
        if (!string.IsNullOrEmpty(title))
            panelChildren.Add(new Text
            {
                Value = title,
                Style = LocalTextStyle.Current with { FontSize = 20, Weight = FontWeight.SemiBold, Color = theme.TextFillColorPrimary },
            });

        panelChildren.Add(new Scroll
        {
            State = scrollState,
            FillCrossAxis = false,
            Children = content is null ? Array.Empty<Element>() : new Element[] { content },
        });

        var buttonRow = new System.Collections.Generic.List<Element>
        {
            new Container { Layout = LayoutKind.Box, HorizontalAlignment = HorizontalAlignment.Stretch },
        };
        if (secondaryButton is not null)
            buttonRow.Add(secondaryButton);
        if (closeButton is not null)
            buttonRow.Add(closeButton);
        if (primaryButton is not null)
            buttonRow.Add(primaryButton);

        if (buttonRow.Count > 1)
        {
            panelChildren.Add(new Container
            {
                Layout = LayoutKind.Row,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
                Children = buttonRow,
            });
        }

        var panelBody = new Container
        {
            Layout = LayoutKind.Column,
            Spacing = 14,
            Modifier = Modifier.Empty
                .Then(new DropShadowElement(CornerRadius.All(8), PopupShadow.ShadowsFor(theme.Variant == ThemeVariant.Dark)))
                .Then(new ClipElement(radius: CornerRadius.All(8)))
                .Then(new BackgroundElement(theme.SolidBackgroundFillColorBase))
                .Then(new BorderElement(theme.CardStrokeColorDefault, 1))
                .Then(new KeyHandlerElement(slot.OnKey))
                .Then(new MinSizeElement(320, null))
                .Then(new PaddingElement(new Thickness(24, 20, 24, 20))),
            Children = panelChildren,
        };

        var decorated = new Container
        {
            Layout = LayoutKind.Box,
            Padding = PopupShadow.Insets,
            Children = new Element[] { panelBody },
        };

        return new Container
        {
            Layout = LayoutKind.Box,
            Modifier = new PopupAnchorElement
            {
                Content = decorated,
                IsOpen = isOpen,
                PlacementMode = FlyoutPlacementMode.Center,
                FocusTrapping = true,
                IsLightDismissEnabled = isLightDismissEnabled,
                OnDismissRequest = onCloseRequest,
                OnClosed = onClosed,
                DefaultButton = primaryButton ?? closeButton,
                MaxPopupHeight = maxHeight,
                DecorationInsets = PopupShadow.Insets,
            },
            Children = anchorContent is null ? Array.Empty<Element>() : new Element[] { anchorContent },
        };
    }

    static Element TxtElement(string value, Color color) =>
        new Text { Value = value, Style = LocalTextStyle.Current with { Color = color } };

    [Composable]
    public static Element TeachingTip_Render(
        RenderContext ctx, Element anchor, string? title, string? subtitle,
        Element? content, bool isOpen, Action? onCloseRequest = null,
        string? actionText = null, Action? onActionClick = null,
        FlyoutPlacementMode placement = FlyoutPlacementMode.Top, bool enabled = true)
    {
        var theme = ThemeAmbient.Current;

        var cardChildren = new System.Collections.Generic.List<Element>();
        if (!string.IsNullOrEmpty(title))
        {
            cardChildren.Add(new Text
            {
                Value = title,
                Style = LocalTextStyle.Current with { FontSize = 16, Weight = FontWeight.SemiBold, Color = theme.TextFillColorPrimary },
            });
        }

        if (!string.IsNullOrEmpty(subtitle))
        {
            cardChildren.Add(new Text
            {
                Value = subtitle,
                Style = LocalTextStyle.Current with { Color = theme.TextFillColorSecondary },
            });
        }

        if (content is not null)
            cardChildren.Add(content);

        if (actionText is not null || onCloseRequest is not null)
        {
            var actions = new System.Collections.Generic.List<Element>
            {
                new Container { Layout = LayoutKind.Box, HorizontalAlignment = HorizontalAlignment.Stretch },
            };
            if (actionText is not null)
            {
                actions.Add(new Controls.Button(
                    ButtonVariant.Filled, onActionClick, enabled, false,
                    new Element[] { TxtElement(actionText, theme.TextOnAccentFillColorPrimary) }));
            }

            if (onCloseRequest is not null)
            {
                actions.Add(new Controls.Button(
                    ButtonVariant.Outlined, () =>
                    {
                        if (enabled)
                            onCloseRequest.Invoke();
                    }, enabled, false,
                    new Element[] { TxtElement("关闭", theme.TextFillColorPrimary) }));
            }

            cardChildren.Add(new Container
            {
                Layout = LayoutKind.Row,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
                Children = actions,
            });
        }

        var card = new Container
        {
            Layout = LayoutKind.Column,
            Spacing = 6,
            Modifier = Modifier.Empty
                .Then(new DropShadowElement(CornerRadius.All(8), PopupShadow.ShadowsFor(theme.Variant == ThemeVariant.Dark)))
                .Then(new ClipElement(radius: CornerRadius.All(8)))
                .Then(new BackgroundElement(theme.SolidBackgroundFillColorBase))
                .Then(new BorderElement(theme.CardStrokeColorDefault, 1))
                .Then(new MinSizeElement(280, null))
                .Then(new PaddingElement(new Thickness(16, 14, 16, 14))),
            Children = cardChildren,
        };

        var decorated = new Container
        {
            Layout = LayoutKind.Box,
            Padding = PopupShadow.Insets,
            Children = new Element[] { card },
        };

        return new Container
        {
            Layout = LayoutKind.Box,
            Children = new Element[]
            {
                anchor,
                new PopupContainer
                {
                    IsOpen = isOpen,
                    Content = decorated,
                    PlacementMode = placement,
                    IsLightDismissEnabled = false,
                    OnDismissRequest = onCloseRequest,
                    DecorationInsets = PopupShadow.Insets,
                },
            },
        };
    }
}
