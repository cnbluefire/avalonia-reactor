using System;
using System.Collections.Generic;
using System.Globalization;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>日期/时间选择器（函数组件）：只读选择头 + 模态浮层面板，组装自通用元素与纯输入件，
/// 无专属节点。选择头与面板组装自原协调器合成路径平移（交互对与面板滚动状态改槽位持有）。</summary>
public static partial class Controls
{
    [Composable]
    public static Element DatePicker_Render(
        RenderContext ctx, DateOnly? selectedDate, bool expanded,
        Action onToggleExpand, Action<DateOnly> onDateSelected,
        Action? onDismissRequest = null, Action? onClosed = null,
        DateOnly? today = null, string placeholder = "", double width = 200,
        bool enabled = true, TextStyle style = default)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new SelectionHeaderSlot(interaction));
        slot.Enabled = enabled;
        slot.Expanded = expanded;
        slot.OnToggle = onToggleExpand;

        var headerText = selectedDate is { } date
            ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : placeholder;

        var header = SelectionHeader(slot, headerText, expanded, enabled, width, 296, style, FocusSelectedCell);
        var items = new Element[]
        {
            new CalendarGrid
            {
                SelectedDate = selectedDate,
                Today = today,
                OnDateSelected = onDateSelected,
                Enabled = enabled,
                Style = style,
            },
        };
        var scrollState = ctx.UseMemo(() => new ScrollState());
        return AttachSelectionPopup(header, scrollState, expanded, items, onDismissRequest, onClosed);
    }

    [Composable]
    public static Element TimePicker_Render(
        RenderContext ctx, TimeOnly value, bool expanded,
        Action onToggleExpand, Action<TimeOnly> onValueChange,
        Action? onDismissRequest = null, Action? onClosed = null,
        int minuteStep = 1, double width = 200,
        bool enabled = true, TextStyle style = default)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new SelectionHeaderSlot(interaction));
        slot.Enabled = enabled;
        slot.Expanded = expanded;
        slot.OnToggle = onToggleExpand;

        var headerText = value.ToString("HH:mm", CultureInfo.InvariantCulture);

        var header = SelectionHeader(slot, headerText, expanded, enabled, width, 242, style, FocusFirstColumn);
        var items = new Element[]
        {
            new TimePickerPanel
            {
                Value = value,
                OnValueChange = onValueChange,
                MinuteStep = minuteStep,
                Enabled = enabled,
                Style = style,
            },
        };
        var scrollState = ctx.UseMemo(() => new ScrollState());
        return AttachSelectionPopup(header, scrollState, expanded, items, onDismissRequest, onClosed);
    }

    /// <summary>日历日期选择器（函数组件，对应 WinUI <c>CalendarDatePicker</c>）：选择头 + 月历浮层面板；
    /// 选中默认收起（WinUI 语义，closeOnSelect 可关）。与 DatePicker 的差别只在头占位与选中收起。</summary>
    [Composable]
    public static Element CalendarDatePicker_Render(
        RenderContext ctx, DateOnly? date, bool expanded,
        Action onToggleExpand, Action<DateOnly> onDateSelected,
        Action? onDismissRequest = null, Action? onClosed = null,
        DateOnly? today = null, string placeholder = "", double width = 200,
        bool enabled = true, bool closeOnSelect = true, TextStyle style = default)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new SelectionHeaderSlot(interaction));
        slot.Enabled = enabled;
        slot.Expanded = expanded;
        slot.OnToggle = onToggleExpand;

        var headerText = date is { } selected
            ? selected.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : placeholder;

        var header = SelectionHeader(slot, headerText, expanded, enabled, width, null, style, FocusSelectedCell);
        var items = new Element[]
        {
            new CalendarGrid
            {
                SelectedDate = date,
                Today = today,
                OnDateSelected = picked =>
                {
                    onDateSelected(picked);
                    if (closeOnSelect && expanded)
                        onToggleExpand();
                },
                Enabled = enabled,
                Style = style,
            },
        };
        var scrollState = ctx.UseMemo(() => new ScrollState());
        return AttachSelectionPopup(header, scrollState, expanded, items, onDismissRequest, onClosed);
    }

    /// <summary>选择头合成（与 ComboBox 只读头同形）：文本+箭头行 + 点击/聚焦/键盘/语义件 +
    /// 开焦桥接（排在浮层修饰器之前）。头样式按 WinUI 选择头口径（SolidBackground 按钮样底、
    /// 聚焦下边框 Accent、箭头字形居中距右 16）。</summary>
    static Element SelectionHeader(
        SelectionHeaderSlot slot, string text, bool expanded, bool enabled, double width, double? minWidth, TextStyle style,
        Func<Node, bool> focusOnOpen)
    {
        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.DropDownList);
        semantics.Set(SemanticsProperties.Expanded, expanded);
        semantics.Set(SemanticsProperties.Text, text);
        semantics.Set(SemanticsProperties.OnExpand, (Action)(() =>
        {
            if (!expanded)
                slot.OnToggle?.Invoke();
        }));
        semantics.Set(SemanticsProperties.OnCollapse, (Action)(() =>
        {
            if (expanded)
                slot.OnToggle?.Invoke();
        }));

        var chevron = new Box {
            Modifier = new CustomDrawElement(slot, slot.DrawChevron)
                .Then(new SizeElement(12, 12))};
        var spacer = new Spacer();
        var row = new Row {
            VerticalContentAlignment = VerticalAlignment.Center,
            Children = new Element[]
            {
                new Text { Value = text, Style = style },
                spacer,
                chevron,
            }};

        // 宽度口径（对齐 WinUI FlyoutButton：Stretch + MinWidth/MaxWidth 钳制，WinUI 无 Width 定值）：
        // 本框架以 width 参数作期望宽（Size 定宽量测）+ 模板 MinWidth 作下限（MinSize 排在 Size 外层，
        // 下限超过期望宽时按模板下限量测；布局更窄时按布局宽收缩）+ Align Stretch 拉满槽位。
        Modifier headerModifier = new ClickableElement(slot.OnToggle!) { Enabled = enabled, InteractionSource = slot.Interaction.Source }
            .Then(new FocusableElement(interactionSource: slot.Interaction.Source, existingNode: slot.Interaction.Focusable))
            .Then(new KeyHandlerElement(slot.OnKey))
            .Then(new SemanticsElement(semantics))
            .Then(new PopupFocusBridgeElement(focusOnOpen))
            .Then(new MinSizeElement(minWidth, 32))
            .Then(new SizeElement(width > 0 ? width : 200, null))
            .Then(new CustomDrawElement(slot, slot.DrawHeader))
            .Then(new PaddingElement(new Thickness(12, 8, 10, 8)));

        return new Box {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Modifier = headerModifier,
            Children = new Element[] { row }}.Align(HorizontalAlignment.Stretch);
    }

    /// <summary>浮层组装：锚点 + 模态浮层面板（竖排、阴影/圆角裁剪、装饰边距归内容），
    /// 面板本体实色底（独立弹窗窗背后是桌面，半透明会透出底色发灰）。</summary>
    static Element AttachSelectionPopup(
        Element anchor, ScrollState scrollState, bool expanded, IReadOnlyList<Element> items,
        Action? onDismissRequest, Action? onClosed,
        double maxPopupHeight = double.PositiveInfinity, double minPopupWidth = 0,
        FlyoutPlacementMode placementMode = FlyoutPlacementMode.Top, bool matchAnchorWidth = false,
        bool anchorWidthExact = false, bool squareTopCorners = false)
    {
        var theme = ThemeAmbient.Current;

        // 与锚点拼成整块（AutoSuggestBox 展开）：面板顶角直角，与输入框底角直角以同一接缝相接。
        var panelCorner = squareTopCorners
            ? new CornerRadius(0, 0, 8, 8)
            : CornerRadius.All(8);
        Modifier panelModifier = Modifier.Empty;
        panelModifier = panelModifier.Then(new DropShadowElement(
            panelCorner, ThemeShadow.Medium(theme.Variant == ThemeVariant.Dark)));
        panelModifier = panelModifier
            .Then(new ClipElement(radius: panelCorner))
            .Then(new BackgroundElement(theme.SolidBackgroundFillColorQuarternary, panelCorner))
            .Then(new BorderElement(theme.CardStrokeColorDefault, 1, panelCorner));
        if (minPopupWidth > 0)
            panelModifier = panelModifier.Then(new MinSizeElement(minPopupWidth, null));

        var panelBody = new Box {
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Modifier = panelModifier,
            Children = new Element[]
            {
                new Scroll
                {
                    State = scrollState,
                    FillCrossAxis = false,
                    Children = new Element[]
                    {
                        new Column {
                            HorizontalContentAlignment = HorizontalAlignment.Stretch,
                            Children = items}.Padding(new Thickness(4, 4, 4, 4)),
                    },
                },
                // 覆盖式竖滚动条（Auto 空时折叠）：压在内容右缘之上，不占面板宽（WinUI ScrollView 浮条口径）。
                new Controls.Scrollbar(scrollState, ScrollOrientation.Vertical, 12, null, null, ScrollbarVisibility.Auto)
                    .AlignRight(),
            }};
        // Stretch：精确锚宽（AutoSuggest）时面板须按装饰层排列宽收口（短项不缩窄、长项不溢出）；
        // 其余形态装饰层量测宽即面板固有宽，Stretch 与固有宽同值、无行为变化。
        var decorated = new Box {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Modifier = Modifier.Empty,
            Children = new Element[] { panelBody }}.Padding(ThemeShadow.MediumExtent);

        return anchor with
        {
            Modifier = anchor.Modifier.Then(new PopupAnchorElement
            {
                Content = decorated,
                IsOpen = expanded,
                IsLightDismissEnabled = true,
                OnDismissRequest = onDismissRequest,
                OnClosed = onClosed,
                PlacementMode = placementMode,
                CenterItemIndex = -1,
                MaxPopupHeight = maxPopupHeight,
                DecorationInsets = ThemeShadow.MediumExtent,
                MatchAnchorWidth = matchAnchorWidth || anchorWidthExact,
                AnchorWidthExact = anchorWidthExact,
            }),
        };
    }

    /// <summary>开浮层落焦：选中日格优先，其次今天格，其次首格。</summary>
    static bool FocusSelectedCell(Node subtree)
    {
        CalendarGridNode.CalendarDayCellNode? first = null;
        CalendarGridNode.CalendarDayCellNode? todayCell = null;
        CalendarGridNode.CalendarDayCellNode? selectedCell = null;
        CollectCells(subtree);

        void CollectCells(Node node)
        {
            foreach (var child in node.Children)
            {
                if (child is CalendarGridNode.CalendarDayCellNode cell)
                {
                    first ??= cell;
                    if (cell.IsToday)
                        todayCell = cell;
                    if (cell.Selected)
                        selectedCell = cell;
                }

                CollectCells(child);
            }
        }

        var target = selectedCell ?? todayCell ?? first;
        return target is not null && target.Focusable.RequestFocus();
    }

    /// <summary>开浮层落焦：首列。</summary>
    static bool FocusFirstColumn(Node subtree)
    {
        foreach (var child in subtree.Children)
        {
            if (child is TimePickerPanelNode.TimeColumnNode column)
                return column.Focusable.RequestFocus();

            if (FocusFirstColumn(child))
                return true;
        }

        return false;
    }

    /// <summary>选择头槽位：交互对跨渲染稳定；开关回调/展开态/启用态每渲染刷新，绘制与键盘委托稳定。</summary>
    internal sealed class SelectionHeaderSlot
    {
        internal SelectionHeaderSlot(InteractionState interaction) => Interaction = interaction;

        internal InteractionState Interaction { get; }

        internal bool Enabled { get; set; } = true;

        internal bool Expanded { get; set; }

        internal Action? OnToggle { get; set; }

        internal bool OnKey(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (!Enabled || pass != KeyEventPass.Main || keyEvent.Type != KeyEventType.KeyDown)
                return false;

            switch (keyEvent.Key)
            {
                case Key.Space:
                case Key.Enter:
                    OnToggle?.Invoke();
                    return true;
                case Key.Down when !Expanded:
                    OnToggle?.Invoke();
                    return true;
                default:
                    return false;
            }
        }

        internal void DrawHeader(DrawScope scope)
        {
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var radius = CornerRadius.All(UiTheme.ControlCornerRadius);
            var state = Interaction.Source.CaptureState(theme, Enabled);
            var fill = !Enabled ? theme.ControlFillColorDisabled
                : state.Pressed ? theme.SolidBackgroundFillColorSecondary
                : state.Hovered ? theme.SolidBackgroundFillColorTertiary
                : theme.SolidBackgroundFillColorBase;
            scope.Fill(bounds, radius, fill);
            scope.Stroke(
                bounds,
                radius,
                Enabled ? theme.ControlStrokeColorDefault : theme.ControlFillColorDisabled,
                1);
            if (Enabled && state.KeyboardFocused)
            {
                // 聚焦底边随圆角弧收尾（同 TextField 壳：裁底条描内缩圆角路径）。
                var accentRadius = new CornerRadius(
                    Math.Max(0, radius.TopLeft - 1),
                    Math.Max(0, radius.TopRight - 1),
                    Math.Max(0, radius.BottomRight - 1),
                    Math.Max(0, radius.BottomLeft - 1));
                scope.PushClip(new Rect(bounds.X, bounds.Bottom - 2, bounds.Width, 2), CornerRadius.Zero);
                try
                {
                    scope.Stroke(bounds.Inflate(Thickness.All(-1)), accentRadius, theme.AccentFillColorDefault, 2);
                }
                finally
                {
                    scope.Pop();
                }
            }
        }

        internal void DrawChevron(DrawScope scope)
        {
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            scope.FillGlyph(
                Expanded ? IconGlyphs.ChevronUp12 : IconGlyphs.ChevronDown12,
                new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2),
                Enabled ? theme.TextFillColorSecondary : theme.TextFillColorDisabled);
        }
    }
}
