using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>教学提示（函数组件）：锚点浮层卡片，尾巴朝锚、卡片主轴居中。</summary>
public static partial class Controls
{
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
                new Spacer(),
            };
            if (actionText is not null)
            {
                actions.Add(new Controls.Button(ButtonVariant.Filled, onActionClick, enabled, false, new Element[] { TxtElement(actionText, theme.TextOnAccentFillColorPrimary) }));
            }

            if (onCloseRequest is not null)
            {
                actions.Add(new Controls.Button(ButtonVariant.Outlined, () =>
                    {
                        if (enabled)
                            onCloseRequest.Invoke();
                    }, enabled, false, new Element[] { TxtElement("关闭", theme.TextFillColorPrimary) }));
            }

            cardChildren.Add(new Row {
                Spacing = 8,
                VerticalContentAlignment = VerticalAlignment.Center,
                Children = actions});
        }

        // 模板指标（TeachingTip_themeresources）：MinWidth 320 / MaxWidth 336、内容边距 12、圆角 OverlayCornerRadius(8)；
        // 尾巴为卡片朝锚一侧的三角（20×10，居中），装饰边距在尾侧加出尾巴空间。
        var baseInsets = ThemeShadow.MediumExtent;
        var insets = placement switch
        {
            FlyoutPlacementMode.Top => new Thickness(baseInsets.Left, baseInsets.Top + 10, baseInsets.Right, baseInsets.Bottom),
            FlyoutPlacementMode.Bottom => new Thickness(baseInsets.Left, baseInsets.Top, baseInsets.Right, baseInsets.Bottom + 10),
            FlyoutPlacementMode.Left => new Thickness(baseInsets.Left + 10, baseInsets.Top, baseInsets.Right, baseInsets.Bottom),
            FlyoutPlacementMode.Right => new Thickness(baseInsets.Left, baseInsets.Top, baseInsets.Right + 10, baseInsets.Bottom),
            _ => baseInsets,
        };

        var card = new Column {
            Spacing = 6,
            Modifier = PanelSurface(theme, 8, new Thickness(12, 12, 12, 12), minWidth: 320, maxWidth: 336)
                .Then(new TransitionElement(
                    Transition.Enter(Transition.Fade) | Transition.Exit(Transition.Fade), PopupFadeFastSpec)),
            Children = cardChildren};

        var decorated = new Box {
            Modifier = new CustomDrawElement(null, scope => DrawTeachingTipTail(scope, insets, placement, theme)),
            Children = new Element[] { card }}.Padding(insets);

        return new Box {
            Children = new Element[]
            {
                anchor,
                new PopupContainer
                {
                    IsOpen = isOpen,
                    Content = decorated,
                    PlacementMode = placement,
                    PlacementStrategy = TeachingTipPlacement,
                    IsLightDismissEnabled = false,
                    OnDismissRequest = onCloseRequest,
                    DecorationInsets = insets,
                },
            }};
    }

    /// <summary>TeachingTip 摆放策略：卡片主轴居中于锚（模板行为），尾巴朝锚；钳进界矩形（入坐标系为面板口径）。</summary>
    static Point TeachingTipPlacement(PopupPlacementContext c)
    {
        var w = c.DesiredSize.Width;
        var h = c.DesiredSize.Height;
        var a = c.AnchorRect;
        var b = c.Bounds;
        double x, y;
        switch (c.Mode)
        {
            case FlyoutPlacementMode.Bottom:
                x = a.X + a.Width / 2 - w / 2;
                y = a.Y - h - 2;
                break;
            case FlyoutPlacementMode.Left:
                x = a.Right + 2;
                y = a.Y + a.Height / 2 - h / 2;
                break;
            case FlyoutPlacementMode.Right:
                x = a.X - w - 2;
                y = a.Y + a.Height / 2 - h / 2;
                break;
            case FlyoutPlacementMode.Center:
                x = a.X + a.Width / 2 - w / 2;
                y = a.Y + a.Height / 2 - h / 2;
                break;
            default:
                x = a.X + a.Width / 2 - w / 2;
                y = a.Bottom + 2;
                break;
        }

        x = w >= b.Width ? b.X : Math.Clamp(x, b.X, b.Right - w);
        y = h >= b.Height ? b.Y : Math.Clamp(y, b.Y, b.Bottom - h);
        return new Point(x + c.OffsetX, y + c.OffsetY);
    }

    /// <summary>TeachingTip 尾巴（模板 TailPolygon 20×10）：朝锚侧卡片边缘居中，底边与卡边重合，斜边描边同卡描边色。</summary>
    static void DrawTeachingTipTail(DrawScope scope, Thickness insets, FlyoutPlacementMode placement, UiTheme theme)
    {
        var b = scope.SpaceBounds;
        var card = new Rect(
            b.X + insets.Left, b.Y + insets.Top,
            Math.Max(0, b.Width - insets.Left - insets.Right),
            Math.Max(0, b.Height - insets.Top - insets.Bottom));

        Point tip, base1, base2;
        switch (placement)
        {
            case FlyoutPlacementMode.Bottom:
            {
                var cx = card.X + card.Width / 2;
                tip = new Point(cx, card.Bottom + 10);
                base1 = new Point(cx - 10, card.Bottom);
                base2 = new Point(cx + 10, card.Bottom);
                break;
            }
            case FlyoutPlacementMode.Left:
            {
                var cy = card.Y + card.Height / 2;
                tip = new Point(card.X - 10, cy);
                base1 = new Point(card.X, cy - 10);
                base2 = new Point(card.X, cy + 10);
                break;
            }
            case FlyoutPlacementMode.Right:
            {
                var cy = card.Y + card.Height / 2;
                tip = new Point(card.Right + 10, cy);
                base1 = new Point(card.Right, cy + 10);
                base2 = new Point(card.Right, cy - 10);
                break;
            }
            case FlyoutPlacementMode.Top:
            case FlyoutPlacementMode.TopEdgeAlignedRight:
            case FlyoutPlacementMode.BottomEdgeAlignedRight:
            {
                var cx = card.X + card.Width / 2;
                tip = new Point(cx, card.Y - 10);
                base1 = new Point(cx - 10, card.Y);
                base2 = new Point(cx + 10, card.Y);
                break;
            }
            default:
                return;
        }

        scope.FillPath(new PathNode[]
        {
            new PathNode.MoveTo(base1.X, base1.Y),
            new PathNode.LineTo(tip.X, tip.Y),
            new PathNode.LineTo(base2.X, base2.Y),
            PathNode.Close.Instance,
        }, theme.SolidBackgroundFillColorBase);
        scope.StrokePath(new PathNode[]
        {
            new PathNode.MoveTo(base1.X, base1.Y),
            new PathNode.LineTo(tip.X, tip.Y),
            new PathNode.LineTo(base2.X, base2.Y),
        }, theme.CardStrokeColorDefault, 1);
    }
}
