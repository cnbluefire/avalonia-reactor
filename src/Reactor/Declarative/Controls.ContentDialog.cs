using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>ContentDialog 模板动效规格（ContentDialog_themeresources）：缩放入场 250ms、退场 167ms，
/// 曲线均为 ControlFastOutSlowInKeySpline(0,0,0,1)；根不透明度 83ms Linear。
/// 缩放与淡出是两个独立过渡节点，各用各的规格（不退化成同一条曲线）。</summary>
internal static class ContentDialogMotion
{
    internal static readonly TweenSpec<float> ScaleEnter = new(250, easing: EasingFunctions.WinUiFastOutSlowIn);

    internal static readonly TweenSpec<float> ScaleExit = new(167, easing: EasingFunctions.WinUiFastOutSlowIn);

    internal static readonly TweenSpec<float> Opacity = new(83, easing: EasingFunctions.Linear);
}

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
        Element? anchorContent = null, double maxHeight = 756)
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

        // 模板两层（ContentDialog_themeresources）：内容区（TopOverlay 底 + Padding 24 + 底分隔线）
        // 与命令区（SolidBackground 底 + Padding 24）是两个独立区域，标题下边距 12，按钮星格均分。
        var contentChildren = new System.Collections.Generic.List<Element>();
        if (!string.IsNullOrEmpty(title))
            contentChildren.Add(new Text
            {
                Value = title,
                Style = LocalTextStyle.Current with { FontSize = 20, Weight = FontWeight.SemiBold, Color = theme.TextFillColorPrimary },
            });

        contentChildren.Add(new Scroll
        {
            State = scrollState,
            FillCrossAxis = false,
            Children = content is null ? Array.Empty<Element>() : new Element[] { content },
        });

        var contentArea = new Box {
            Modifier = Modifier.Empty.Background(theme.LayerFillColorAlt),
            Children = new Element[]
            {
                new Column {
                    Spacing = 12,
                    Children = contentChildren},
            }}.Padding(new Thickness(24, 24, 24, 24))
            .Align(HorizontalAlignment.Stretch);

        var panelParts = new System.Collections.Generic.List<Element> { contentArea };

        // 命令区按钮网格（模板 ButtonsVisibilityStates）：列 = [Primary*, FirstSpacer, Secondary*, SecondSpacer8, Close*]，
        // 三钮齐全时三等分星格拉满；缺钮时按状态把在场按钮放到对应星格（单钮在最右星格），FirstSpacer 只在三钮齐全时为 8。
        var hasPrimary = primaryButton is not null;
        var hasSecondary = secondaryButton is not null;
        var hasClose = closeButton is not null;
        if (hasPrimary || hasSecondary || hasClose)
        {
            panelParts.Add(new Box {
                Modifier = Modifier.Empty
                    .Then(new BackgroundElement(theme.CardStrokeColorDefault))
                    .Then(new SizeElement(null, 1))}.Align(HorizontalAlignment.Stretch));

            var allThree = hasPrimary && hasSecondary && hasClose;
            var columnDefinitions = new[]
            {
                GridTrack.Star(1),
                GridTrack.Pixel(allThree ? 8 : 0),
                allThree ? GridTrack.Star(1) : GridTrack.Pixel(0),
                GridTrack.Pixel(8),
                GridTrack.Star(1),
            };
            var commandChildren = new System.Collections.Generic.List<Element>();
            if (hasPrimary)
            {
                var column = hasSecondary && hasClose ? 0 : hasSecondary || hasClose ? 0 : 4;
                commandChildren.Add(primaryButton!.GridCell(0, column));
            }

            if (hasSecondary)
            {
                var column = allThree ? 2 : hasPrimary || hasClose ? 4 : 4;
                if (hasClose && !hasPrimary)
                    column = 0;
                commandChildren.Add(secondaryButton!.GridCell(0, column));
            }

            if (hasClose)
                commandChildren.Add(closeButton!.GridCell(0, 4));

            panelParts.Add((Element)new Grid {
                RowDefinitions = new[] { GridTrack.Auto },
                ColumnDefinitions = columnDefinitions,
                Children = commandChildren}
                .Background(theme.SolidBackgroundFillColorBase)
                .Padding(new Thickness(24, 24, 24, 24))
                .Align(HorizontalAlignment.Stretch));
        }

        // 模板指标（ContentDialog_themeresources）：MinWidth 320 / MaxWidth 548、MinHeight 184 / MaxHeight 756、
        // 圆角 OverlayCornerRadius(8)；内容根为全窗 LayoutRoot 两层结构：SmokeLayerBackground 烟雾层打底 +
        // 对话框本体居中（应用内 Popup 铺满客户区）；进场本体 Scale 1.05→1（250ms FastOutSlowIn）、
        // 整根 Opacity 0→1（83ms Linear），退场 Scale 1→1.05（167ms）、Opacity→0（83ms）。
        var panelBody = new Column {
            Modifier = PanelSurface(theme, 8, new Thickness(0, 0, 0, 0), minWidth: 320, maxWidth: 548, minHeight: 184, maxHeight: maxHeight)
                .Then(new KeyHandlerElement(slot.OnKey))
                .Then(new TransitionElement(
                    Transition.Enter(Transition.Scale(1.05f)), ContentDialogMotion.ScaleEnter))
                .Then(new TransitionElement(
                    Transition.Exit(Transition.Scale(1.05f)), ContentDialogMotion.ScaleExit)),
            Children = panelParts};

        var decoratedPanel = new Box {
            Children = new Element[] { panelBody }}.Padding(ThemeShadow.MediumExtent)
            .Align(HorizontalAlignment.Center, VerticalAlignment.Center);

        var smokeLayer = new Box {
            Modifier = Modifier.Empty.Background(theme.SmokeFillColorDefault)};

        var decorated = new Box {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Modifier = Modifier.Empty
                .Then(new TransitionElement(
                    Transition.Enter(Transition.Fade), ContentDialogMotion.Opacity))
                .Then(new TransitionElement(
                    Transition.Exit(Transition.Fade), ContentDialogMotion.Opacity)),
            Children = new Element[] { smokeLayer, decoratedPanel }}.FillMax();

        return new Box {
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
            },
            Children = anchorContent is null ? Array.Empty<Element>() : new Element[] { anchorContent }};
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
                new Spacer(),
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
