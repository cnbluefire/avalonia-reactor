using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>信息提醒条严重程度（对应 WinUI <c>InfoBarSeverity</c>）。</summary>
public enum InfoBarSeverity
{
    Informational,
    Success,
    Warning,
    Error,
}

/// <summary>信息提醒条（函数组件）：严重程度色条 + 图标 + 标题/消息 + 可选操作与关闭。</summary>
public static partial class Controls
{
    private sealed class InfoBarSlot
    {
        public InfoBarSeverity Severity { get; set; }

        public void Draw(DrawScope scope)
        {
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var accent = SeverityColor(theme, Severity);
            scope.Fill(bounds, CornerRadius.All(4), accent.WithAlpha(0x2E));
            scope.Fill(new Rect(bounds.X, bounds.Y, 3, bounds.Height), CornerRadius.Zero, accent);
        }

        internal static Color SeverityColor(UiTheme theme, InfoBarSeverity severity) => severity switch
        {
            InfoBarSeverity.Success => theme.SystemFillColorSuccess,
            InfoBarSeverity.Warning => theme.SystemFillColorCaution,
            InfoBarSeverity.Error => theme.SystemFillColorCritical,
            _ => theme.AccentFillColorDefault,
        };

        internal static string SeverityGlyph(InfoBarSeverity severity) => severity switch
        {
            InfoBarSeverity.Success => "✓",
            InfoBarSeverity.Warning => "!",
            InfoBarSeverity.Error => "✕",
            _ => "i",
        };
    }

    [Composable]
    public static Element InfoBar_Render(
        RenderContext ctx, InfoBarSeverity severity, string title,
        string? message = null, bool isOpen = true,
        Action? onCloseRequest = null, string? actionText = null,
        Action? onActionClick = null, bool enabled = true)
    {
        var slot = ctx.UseMemo(() => new InfoBarSlot());
        slot.Severity = severity;

        if (!isOpen)
            return new Container { Layout = LayoutKind.Box };

        var theme = ThemeAmbient.Current;
        var accent = InfoBarSlot.SeverityColor(theme, severity);

        var rowChildren = new System.Collections.Generic.List<Element>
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
                        scope.Fill(bounds, CornerRadius.All(bounds.Height / 2), accent);
                    }))
                    .Then(new SizeElement(20, 20)),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = InfoBarSlot.SeverityGlyph(severity),
                        Style = LocalTextStyle.Current with { FontSize = 12, Color = theme.TextOnAccentFillColorPrimary },
                    },
                },
            },
        };

        var texts = new System.Collections.Generic.List<Element>
        {
            new Text
            {
                Value = title,
                Style = LocalTextStyle.Current with { Weight = FontWeight.SemiBold, Color = theme.TextFillColorPrimary },
            },
        };
        if (!string.IsNullOrEmpty(message))
        {
            texts.Add(new Text
            {
                Value = message,
                Style = LocalTextStyle.Current with { Color = theme.TextFillColorSecondary },
            });
        }

        rowChildren.Add(new Container { Layout = LayoutKind.Column, Spacing = 2, Children = texts });
        rowChildren.Add(new Container { Layout = LayoutKind.Box, HorizontalAlignment = HorizontalAlignment.Stretch });

        if (!string.IsNullOrEmpty(actionText))
        {
            rowChildren.Add(new Controls.Button(
                ButtonVariant.Text, onActionClick, enabled, false,
                new Element[]
                {
                    new Text
                    {
                        Value = actionText,
                        Style = LocalTextStyle.Current with { Color = theme.AccentTextFillColorPrimary },
                    },
                }));
        }

        if (onCloseRequest is not null)
        {
            var closeSemantics = new SemanticsConfiguration();
            closeSemantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
            rowChildren.Add(new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onCloseRequest.Invoke();
                    }) { Enabled = enabled })
                    .Then(new SemanticsElement(closeSemantics))
                    .Then(new SizeElement(32, 32)),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = "✕",
                        Style = LocalTextStyle.Current with { Color = theme.TextFillColorSecondary },
                    },
                },
            });
        }

        return new Container
        {
            Layout = LayoutKind.Box,
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(slot, slot.Draw))
                .Then(new PaddingElement(new Thickness(12, 10, 8, 10))),
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Row,
                    Spacing = 10,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = rowChildren,
                },
            },
        };
    }
}
