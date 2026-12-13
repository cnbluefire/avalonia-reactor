using System;
using System.Threading.Tasks;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>按钮族补充控件（函数组件）：超链接按钮、切换按钮、重复按钮、下拉按钮、分离按钮。
/// 视觉与 Button 共用同一绘制口径（描边/底色/焦点环），交互状态走槽位。</summary>
public static partial class Controls
{
    /// <summary>超链接槽位：共享交互源 + 激活回调；下划线绘制按模式（按钮：悬停/聚焦时下划线；内联链接：常下划线）。</summary>
    private sealed class HyperlinkSlot
    {
        public required InteractionState Interaction { get; init; }
        public Action? Activate { get; set; }
        public bool Enabled { get; set; } = true;
        public bool AlwaysUnderline { get; set; }

        public void Draw(DrawScope scope)
        {
            if (!Enabled)
                return;

            var theme = ThemeAmbient.Current;
            var state = Interaction.Source.CaptureState(theme, Enabled);
            if (!AlwaysUnderline && !state.Hovered && !state.KeyboardFocused)
                return;

            var bounds = scope.SpaceBounds;
            scope.Fill(
                new Rect(bounds.X + 1, bounds.Bottom - 1, Math.Max(0, bounds.Width - 2), 1),
                CornerRadius.Zero,
                theme.AccentTextFillColorPrimary);
        }
    }

    [Composable]
    public static Element HyperlinkButton_Render(
        RenderContext ctx, Action? onClick, bool enabled = true,
        IReadOnlyList<Element>? children = null)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new HyperlinkSlot { Interaction = interaction });
        slot.Enabled = enabled;
        slot.AlwaysUnderline = false;
        slot.Activate = () =>
        {
            if (enabled)
                onClick?.Invoke();
        };

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);

        return new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(slot, slot.Draw)
                .Then(new ClickableElement(slot.Activate) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(slot.Activate) { Enabled = enabled, Holder = slot })
                .Then(new PaddingElement(new Thickness(0, 2, 0, 2))),
            Children = children ?? Array.Empty<Element>(),
        };
    }

    [Composable]
    public static Element Hyperlink_Render(
        RenderContext ctx, string text, Action? onClick,
        bool enabled = true, TextStyle style = default)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new HyperlinkSlot { Interaction = interaction });
        slot.Enabled = enabled;
        slot.AlwaysUnderline = true;
        slot.Activate = () =>
        {
            if (enabled)
                onClick?.Invoke();
        };

        var theme = ThemeAmbient.Current;
        var effectiveStyle = style.MergeOver(LocalTextStyle.Current);
        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);

        return new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(slot, slot.Draw)
                .Then(new ClickableElement(slot.Activate) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(slot.Activate) { Enabled = enabled, Holder = slot }),
            Children = new Element[]
            {
                new Text { Value = text, Style = effectiveStyle.WithColor(theme.AccentTextFillColorPrimary) },
            },
        };
    }

    /// <summary>切换按钮槽位（兼作 KeyActivate 持有者）。</summary>
    private sealed class ToggleButtonSlot
    {
        public required InteractionState Interaction { get; init; }
        public bool IsChecked { get; set; }
        public bool Enabled { get; set; } = true;
        public Action? Activate { get; set; }
    }

    [Composable]
    public static Element ToggleButton_Render(
        RenderContext ctx, bool isChecked, Action<bool>? onCheckedChange,
        bool enabled = true, IReadOnlyList<Element>? children = null)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new ToggleButtonSlot { Interaction = interaction });
        slot.IsChecked = isChecked;
        slot.Enabled = enabled;
        slot.Activate = () =>
        {
            if (enabled)
                onCheckedChange?.Invoke(!isChecked);
        };

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
        semantics.Set(
            SemanticsProperties.ToggleableState,
            isChecked ? ToggleableState.On : ToggleableState.Off);

        return new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(slot, scope => DrawButton(scope, isChecked ? ButtonVariant.Filled : ButtonVariant.Outlined, enabled, false, interaction.Source))
                .Then(new ClickableElement(slot.Activate) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(slot.Activate) { Enabled = enabled, Holder = slot })
                .Then(new MinSizeElement(null, ButtonMinHeight))
                .Then(new PaddingElement(ButtonPadding)),
            Children = children ?? Array.Empty<Element>(),
        };
    }

    /// <summary>重复按钮槽位：按住期间按延迟+间隔重复触发（代次防串扰，帧时钟驱动）。</summary>
    private sealed class RepeatButtonSlot
    {
        public required InteractionState Interaction { get; init; }
        public Animatable<float, AnimationVector1D>? DelayAnimatable { get; set; }
        public Action? OnClick { get; set; }
        public bool Enabled { get; set; } = true;
        public int DelayMillis { get; set; } = 400;
        public int IntervalMillis { get; set; } = 50;
        public Node? Host { get; set; }
        public bool Pressed { get; set; }
        public int Generation { get; set; }

        public void Draw(DrawScope scope)
        {
            Host = scope.Node;
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var radius = CornerRadius.All(UiTheme.ControlCornerRadius);
            var state = Interaction.Source.CaptureState(theme, Enabled);
            var pressed = Enabled && Pressed;
            var background = !Enabled ? theme.ControlFillColorDisabled
                : pressed ? theme.ControlFillColorTertiary
                : state.Hovered ? theme.ControlFillColorSecondary
                : theme.ControlFillColorDefault;
            scope.Fill(bounds, radius, background);
            scope.Stroke(bounds, radius, Enabled ? theme.ControlStrokeColorDefault : theme.ControlFillColorDisabled, 1);
            if (state.KeyboardFocused)
            {
                scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(UiTheme.ControlCornerRadius + 1), theme.FocusStrokeColorOuter, 1);
                scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
            }
        }

        public void OnPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
        {
            if (pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0)
                return;

            var change = pointerEvent.Changes[0];
            switch (pointerEvent.Type)
            {
                case PointerEventType.Press:
                    if (!Enabled || !change.Pressed)
                        return;
                    Pressed = true;
                    var generation = ++Generation;
                    OnClick?.Invoke();
                    change.Consume();
                    _ = RepeatLoopAsync(generation);
                    Host?.InvalidateDraw();
                    break;
                case PointerEventType.Release:
                case PointerEventType.Cancel:
                    if (Pressed)
                    {
                        Pressed = false;
                        Generation++;
                        DelayAnimatable?.Stop();
                        Host?.InvalidateDraw();
                    }
                    break;
            }
        }

        async Task RepeatLoopAsync(int generation)
        {
            var animatable = DelayAnimatable;
            if (animatable is null)
                return;

            try
            {
                animatable.SnapTo(0f);
                await animatable.AnimateTo(1f, new TweenSpec<float>(1, DelayMillis, EasingFunctions.Linear));
                while (Pressed && Enabled && generation == Generation)
                {
                    OnClick?.Invoke();
                    animatable.SnapTo(0f);
                    await animatable.AnimateTo(1f, new TweenSpec<float>(1, IntervalMillis, EasingFunctions.Linear));
                }
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    [Composable]
    public static Element RepeatButton_Render(
        RenderContext ctx, Action? onClick, bool enabled = true,
        int delayMillis = 400, int intervalMillis = 50,
        IReadOnlyList<Element>? children = null)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new RepeatButtonSlot { Interaction = interaction });
        slot.DelayAnimatable = ctx.UseAnimatable(0f, TwoWayConverters.Float);
        slot.Enabled = enabled;
        slot.OnClick = onClick;
        slot.DelayMillis = delayMillis;
        slot.IntervalMillis = intervalMillis;

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);

        return new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(slot, slot.Draw)
                .Then(new PointerHandlerElement(slot.OnPointer))
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(() =>
                {
                    if (enabled)
                        onClick?.Invoke();
                }) { Enabled = enabled, Holder = slot })
                .Then(new MinSizeElement(null, ButtonMinHeight))
                .Then(new PaddingElement(ButtonPadding)),
            Children = children ?? Array.Empty<Element>(),
        };
    }

    /// <summary>下拉按钮槽位（兼作 KeyActivate 持有者）。</summary>
    private sealed class DropDownButtonSlot
    {
        public required InteractionState Interaction { get; init; }
        public Action? Activate { get; set; }
    }

    static Container ChevronBox(bool expanded, bool enabled, InteractionSource? source = null,
        HorizontalAlignment horizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment verticalAlignment = VerticalAlignment.Top)
    {
        return new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = horizontalAlignment,
            VerticalAlignment = verticalAlignment,
            Modifier = new CustomDrawElement(null, scope =>
            {
                var theme = ThemeAmbient.Current;
                var bounds = scope.SpaceBounds;
                // 箭头段前景（SplitButton 模板）：按下/浮层打开时为三级文本色，其余为二级文本色。
                var color = !enabled ? theme.TextFillColorDisabled
                    : source is not null && (expanded || source.CaptureState(theme, enabled).Pressed)
                        ? theme.TextFillColorTertiary
                        : theme.TextFillColorSecondary;
                scope.FillGlyph(
                    expanded ? IconGlyphs.ChevronUp12 : IconGlyphs.ChevronDown12,
                    new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2),
                    color);
            }).Then(new SizeElement(12, 12)),
        };
    }

    [Composable]
    public static Element DropDownButton_Render(
        RenderContext ctx, Element? content = null, bool enabled = true,
        Action? onDismissRequest = null, IReadOnlyList<Element>? children = null)
    {
        var (open, setOpen) = ctx.UseState(false);
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new DropDownButtonSlot { Interaction = interaction });
        slot.Activate = () =>
        {
            if (enabled)
                setOpen(!open);
        };

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.DropDownList);
        semantics.Set(SemanticsProperties.Expanded, open);

        var rowChildren = new System.Collections.Generic.List<Element>();
        if (children is not null)
            rowChildren.AddRange(children);
        rowChildren.Add(new Container
        {
            Layout = LayoutKind.Box,
            Modifier = new SizeElement(4, 1),
        });
        rowChildren.Add(ChevronBox(open, enabled));

        var button = new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(slot, scope => DrawButton(scope, ButtonVariant.Outlined, enabled, false, interaction.Source))
                .Then(new ClickableElement(slot.Activate!) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(slot.Activate!) { Enabled = enabled, Holder = slot })
                .Then(new MinSizeElement(null, ButtonMinHeight))
                .Then(new PaddingElement(ButtonPadding)),
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Row,
                    VerticalAlignment = VerticalAlignment.Center,
                    Spacing = 4,
                    Children = rowChildren,
                },
            },
        };

        var scrollState = ctx.UseMemo(() => new ScrollState());
        if (content is null)
            return button;

        return AttachSelectionPopup(button, scrollState, open, new Element[] { content }, () =>
        {
            setOpen(false);
            onDismissRequest?.Invoke();
        }, onClosed: null);
    }

    /// <summary>分离按钮槽位：主段与箭头段各一份交互源。</summary>
    private sealed class SplitButtonSlot
    {
        public required InteractionState Primary { get; init; }
        public required InteractionState Chevron { get; init; }
        public Action? OnPrimary { get; set; }
        public Action? Toggle { get; set; }
        public bool FlyoutOpen { get; set; }
        public bool Enabled { get; set; } = true;
    }

    // SplitButton 模板尺寸（SplitButton_themeresources.xaml）：主段 MinWidth 35、箭头段宽 35、Padding 11,6,11,7、箭头右距 12。
    private static readonly Thickness SplitButtonPadding = new(11, 6, 11, 7);
    private const double SplitButtonPrimaryMinWidth = 35;
    private const double SplitButtonSecondaryWidth = 35;

    /// <summary>
    /// 分段绘制（对照 SplitButton.xaml 模板）：每段独立背景（ControlFill 状态色）+ 半边框（主段 1,1,0,1 / 箭头段 0,1,1,1，
    /// 圆角 4,0,0,4 / 0,4,4,0），接缝由 1px 分割列承担。边框色各状态在主题资源中同为 ControlElevationBorder/ControlStrokeColorDefault，
    /// 按现有按钮口径取 ControlStrokeColorDefault 实色近似。FlyoutOpen 时两段同为按下色。
    /// </summary>
    static void DrawSplitSegment(DrawScope scope, VisualState state, bool isPrimary, bool flyoutOpen)
    {
        var theme = state.Theme;
        var bounds = scope.SpaceBounds;
        var r = UiTheme.ControlCornerRadius;
        var radius = isPrimary
            ? new CornerRadius(r, 0, 0, r)
            : new CornerRadius(0, r, r, 0);

        if (state.Enabled)
        {
            var background = state.Pressed || flyoutOpen ? theme.ControlFillColorTertiary
                : state.Hovered ? theme.ControlFillColorSecondary
                : theme.ControlFillColorDefault;
            scope.Fill(bounds, radius, background);
        }

        // 边框中心线矩形：内缩 0.5 使 1px 描边完整落在段内（接缝侧端点止于分割列前）。
        var borderRect = new Rect(bounds.X + 0.5, bounds.Y + 0.5, bounds.Width - 1, bounds.Height - 1);
        StrokeSplitBorder(scope, borderRect, isPrimary, r, theme.ControlStrokeColorDefault);

        if (state.KeyboardFocused)
        {
            // 焦点外环只向外侧扩张（接缝侧不越界），内环与边框同矩形。
            var outerRect = isPrimary
                ? new Rect(bounds.X - 1, bounds.Y - 1, bounds.Width + 1, bounds.Height + 2)
                : new Rect(bounds.X, bounds.Y - 1, bounds.Width + 1, bounds.Height + 2);
            StrokeSplitBorder(scope, outerRect, isPrimary, r + 1, theme.FocusStrokeColorOuter);
            StrokeSplitBorder(scope, borderRect, isPrimary, r, theme.FocusStrokeColorInner);
        }
    }

    /// <summary>描外侧三边（主段左/上/下，箭头段右/上/下），接缝侧开口；rect 为描边中心线矩形。</summary>
    static void StrokeSplitBorder(DrawScope scope, Rect bounds, bool isPrimary, double radius, Color color)
    {
        var x0 = bounds.X;
        var x1 = bounds.X + bounds.Width;
        var y0 = bounds.Y;
        var y1 = bounds.Y + bounds.Height;
        var r = Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2);
        PathNode[] path = isPrimary
            ? new PathNode[]
            {
                new PathNode.MoveTo(x1, y0),
                new PathNode.LineTo(x0 + r, y0),
                new PathNode.QuadTo(x0, y0, x0, y0 + r),
                new PathNode.LineTo(x0, y1 - r),
                new PathNode.QuadTo(x0, y1, x0 + r, y1),
                new PathNode.LineTo(x1, y1),
            }
            : new PathNode[]
            {
                new PathNode.MoveTo(x0, y0),
                new PathNode.LineTo(x1 - r, y0),
                new PathNode.QuadTo(x1, y0, x1, y0 + r),
                new PathNode.LineTo(x1, y1 - r),
                new PathNode.QuadTo(x1, y1, x1 - r, y1),
                new PathNode.LineTo(x0, y1),
            };
        scope.StrokePath(path, color, 1);
    }

    [Composable]
    public static Element SplitButton_Render(
        RenderContext ctx, Action? onClick, Element? content = null, bool enabled = true,
        IReadOnlyList<Element>? children = null)
    {
        var (open, setOpen) = ctx.UseState(false);
        var primaryInteraction = ctx.UseInteraction();
        var chevronInteraction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new SplitButtonSlot { Primary = primaryInteraction, Chevron = chevronInteraction });
        slot.Enabled = enabled;
        slot.FlyoutOpen = open;
        slot.OnPrimary = () =>
        {
            if (enabled)
                onClick?.Invoke();
        };
        slot.Toggle = () =>
        {
            if (enabled)
                setOpen(!open);
        };

        var primarySemantics = new SemanticsConfiguration();
        primarySemantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
        var chevronSemantics = new SemanticsConfiguration();
        chevronSemantics.Set(SemanticsProperties.Role, SemanticsRole.DropDownList);
        chevronSemantics.Set(SemanticsProperties.Expanded, open);

        var primary = new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(slot, scope => DrawSplitSegment(scope,
                    slot.Primary.Source.CaptureState(ThemeAmbient.Current, slot.Enabled), true, slot.FlyoutOpen))
                .Then(new ClickableElement(slot.OnPrimary!) { Enabled = enabled, InteractionSource = primaryInteraction.Source })
                .Then(new FocusableElement(existingNode: primaryInteraction.Focusable))
                .Then(new SemanticsElement(primarySemantics))
                .Then(new KeyActivateElement(slot.OnPrimary!) { Enabled = enabled, Holder = slot })
                .Then(new MinSizeElement(SplitButtonPrimaryMinWidth, ButtonMinHeight))
                .Then(new PaddingElement(SplitButtonPadding)),
            Children = children ?? Array.Empty<Element>(),
        };

        // 分割列（模板 Separator 列宽 1，DividerBackgroundGrid 全高描线）。
        var divider = new Container
        {
            Layout = LayoutKind.Box,
            Modifier = Modifier.Empty
                .CustomDraw(slot, scope =>
                {
                    var b = scope.SpaceBounds;
                    scope.Fill(new Rect(b.X, b.Y, 1, b.Height), CornerRadius.Zero, ThemeAmbient.Current.ControlStrokeColorDefault);
                })
                .Then(new SizeElement(1, null)),
        };

        var chevron = new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(slot, scope => DrawSplitSegment(scope,
                    slot.Chevron.Source.CaptureState(ThemeAmbient.Current, slot.Enabled), false, slot.FlyoutOpen))
                .Then(new ClickableElement(slot.Toggle!) { Enabled = enabled, InteractionSource = chevronInteraction.Source })
                .Then(new FocusableElement(existingNode: chevronInteraction.Focusable))
                .Then(new SemanticsElement(chevronSemantics))
                .Then(new KeyActivateElement(slot.Toggle!) { Enabled = enabled, Holder = slot })
                .Then(new SizeElement(SplitButtonSecondaryWidth, null))
                .Then(new MinSizeElement(null, ButtonMinHeight))
                .Then(new PaddingElement(new Thickness(0, 0, 12, 0))),
            Children = new Element[]
            {
                ChevronBox(open, enabled, chevronInteraction.Source, HorizontalAlignment.Right, VerticalAlignment.Center),
            },
        };

        var row = new Container
        {
            Layout = LayoutKind.Row,
            VerticalAlignment = VerticalAlignment.Stretch,
            Children = new Element[] { primary, divider, chevron },
        };

        var scrollState = ctx.UseMemo(() => new ScrollState());
        if (content is null)
            return row;

        return AttachSelectionPopup(row, scrollState, open, new Element[] { content },
            onDismissRequest: () => setOpen(false), onClosed: null);
    }
}
