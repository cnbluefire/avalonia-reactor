using System;
using System.Collections.Generic;
using System.Globalization;

namespace Reactor.Core;

/// <summary>
/// 月历网格节点（对应 WinUI <c>CalendarView</c> 的 Month 视图，perf2026 口径）：
/// 7 列（周一起）、40px 日格、标题钮 + 右端翻月钮、1px 分隔线、星期行（SemiBold 12px）；
/// 选中为强调边框、今日为强调填充；每格为独立子节点（焦点与语义各自持有），
/// 方向键在格间移动（跨月自动翻页并选中）。年/十年视图（CalendarView DisplayMode）不在本节点范围。
/// 本节点不持有「已选日期」真值——选中态经 <see cref="SelectedDate"/> 受控注入，
/// 点击/键盘选定经 <see cref="OnDateSelected"/> 上报（调用方回写 SelectedDate，通常同时关闭浮层）。
/// </summary>
internal sealed class CalendarGridNode : Node
{
    // CalendarView（Month 模式）模板口径：日格 40×40（Item Margin 1 + DayItemMargin 上 3），
    // 标题行 48（HeaderButton Margin 7,6,3,7 + Padding 8,7,8,8 + 14px 文本）+ 1px 分隔线，
    // 星期行 42（WeekDay Margin 1 + Padding 12 + 12px 行高），内容区四周 Margin 2。
    private const double CellSize = 40;
    private const double HeaderRowHeight = 48;
    private const double DividerHeight = 1;
    private const double WeekdayRowHeight = 42;
    private const double ContentMargin = 2;
    private const double GridTop = HeaderRowHeight + DividerHeight + ContentMargin + WeekdayRowHeight + ContentMargin;
    private const double ViewWidth = ContentMargin * 2 + CellSize * 7;
    private const double ViewHeight = GridTop + CellSize * 6 + ContentMargin;

    // 翻月钮（模板 NavigationButton：Padding 12,11.5、字形 8px）：Prev 槽宽 38（Margin 3,6,3,7）、
    // Next 槽宽 42（Margin 3,6,7,7），视觉矩形高 35（行高 48 − 上下 Margin 6+7）。
    private const double PrevButtonSlotWidth = 38;
    private const double NextButtonSlotWidth = 42;
    private const double NavButtonTop = 6;
    private const double NavButtonHeight = HeaderRowHeight - 6 - 7;

    // 配色全部走 ThemeAmbient 语义色（见 CalendarDayCellNode.DrawCore 与本类 DrawCore）。

    private static readonly string[] WeekdayNames = { "一", "二", "三", "四", "五", "六", "日" };

    private readonly TextMeasurer _measurer;
    private readonly Semantics _semantics = new();
    private readonly List<CalendarDayCellNode> _cells = new();

    private int _displayYear;
    private int _displayMonth;
    private DateOnly? _selectedDate;
    private DateOnly _today;
    private bool _enabled = true;

    /// <summary>跨月导航待落位日期：键盘事件分发期间重建格子会与旧焦点路径冲突，故延迟到量测后请求。</summary>
    private DateOnly? _pendingFocusDate;

    /// <summary>跨月前持有焦点的旧格：其 Owner 是后续请求新格焦点的唯一已绑定发起者。</summary>
    private Focusable? _pendingFocusOwnerSource;

    private ITextLayout? _titleLayout;
    private ITextLayout?[] _weekdayLayouts = Array.Empty<ITextLayout?>();

    public CalendarGridNode(
        AvaloniaTextShaper shaper,
        DateOnly? selectedDate,
        DateOnly today,
        Action<DateOnly>? onDateSelected = null,
        bool enabled = true,
        TextStyle style = default)
        : base(NodeKind.Custom)
    {
        ArgumentNullException.ThrowIfNull(shaper);
        _measurer = new TextMeasurer(shaper);
        _selectedDate = selectedDate;
        _today = today;
        OnDateSelected = onDateSelected;
        _enabled = enabled;
        Style = style.Equals(default(TextStyle)) ? TextStyle.Default : style;

        var anchor = selectedDate ?? today;
        _displayYear = anchor.Year;
        _displayMonth = anchor.Month;

        _semantics.SelectableGroup = true;
        _semantics.SelectionMode = SelectionMode.Single;
        _semantics.Configuration.Set(SemanticsProperties.CollectionInfo,
            new CollectionInfo(6, 7));

        Modifiers.AddPinned(_semantics);
        Modifiers.AddPinned(new PointerHandlerModifierNode
        {
            Handler = OnNavPointer,
            Cancelled = OnNavCancelled,
        });
    }

    // 翻月指针跟踪状态（原 CalendarNavPointerNode 字段，逻辑搬回宿主、经通用指针处理器转发）。
    private int _navPressedDelta;
    private long _navTrackedId;
    private bool _navFired;

    // 标题行悬停态（翻月钮/标题钮底色）：-1/0/+1 翻月方向与标题钮悬停，指针本地坐标供按下态绘制。
    private int _navHoverDelta;
    private bool _navHoverHeader;
    private Point _navPointerLocal;

    /// <summary>翻月指针处理（Initial 趟消费）：标题行两端按钮区按下/抬起翻月，避免落到下层。</summary>
    internal void OnNavPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (!Enabled || pass != PointerEventPass.Initial || pointerEvent.Changes.Count == 0)
            return;

        var change = pointerEvent.Changes[0];
        var inNav = TryNavAt(change.Position, out var delta);

        // 悬停跟踪（标题行底色）：移动时刷新悬停区，变化即重绘。
        if (pointerEvent.Type is PointerEventType.Move or PointerEventType.Press or PointerEventType.Release or PointerEventType.Exit)
        {
            _navPointerLocal = change.Position;
            var headerRect = HeaderButtonRect(new Rect(0, 0, Size.Width, Size.Height));
            var newHoverHeader = Enabled && headerRect.Contains(change.Position);
            var newHoverDelta = Enabled && inNav ? delta : 0;
            if (newHoverHeader != _navHoverHeader || newHoverDelta != _navHoverDelta)
            {
                _navHoverHeader = newHoverHeader;
                _navHoverDelta = newHoverDelta;
                InvalidateDraw();
            }
        }

        switch (pointerEvent.Type)
        {
            case PointerEventType.Press:
                if (!inNav || change.IsConsumed)
                    break;

                _navPressedDelta = delta;
                _navTrackedId = change.Id;
                _navFired = false;
                change.Consume();
                break;

            case PointerEventType.Release:
                if (_navPressedDelta == 0 || change.Id != _navTrackedId || _navFired)
                    break;

                _navFired = true;
                if (inNav && delta == _navPressedDelta)
                    ShiftMonth(_navPressedDelta);

                _navPressedDelta = 0;
                break;

            case PointerEventType.Cancel:
                _navPressedDelta = 0;
                break;
        }
    }

    internal void OnNavCancelled() => _navPressedDelta = 0;

    /// <summary>当前选中日期（受控：由调用方赋值；赋值时同步语义与绘制）。</summary>
    public DateOnly? SelectedDate
    {
        get => _selectedDate;
        set
        {
            if (_selectedDate == value)
                return;

            _selectedDate = value;
            if (value is { } date)
            {
                _displayYear = date.Year;
                _displayMonth = date.Month;
            }

            SyncCellStates();
            InvalidateMeasure();
            InvalidateDraw();
        }
    }

    /// <summary>今天（绘制圆点标记与键盘/Home 定位的参照）。</summary>
    public DateOnly Today
    {
        get => _today;
        set
        {
            if (_today == value)
                return;
            _today = value;
            InvalidateDraw();
        }
    }

    /// <summary>选定回调（点击格 / Space / Enter 触发）。</summary>
    public Action<DateOnly>? OnDateSelected { get; set; }

    /// <summary>是否可操作（禁用时不响应点击与键盘）。</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;
            _enabled = value;
            foreach (var cell in _cells)
                cell.Enabled = value;
            InvalidateDraw();
        }
    }

    /// <summary>文本样式。</summary>
    public TextStyle Style { get; set; }

    /// <summary>当前显示年。</summary>
    internal int DisplayYear => _displayYear;

    /// <summary>当前显示月（1..12）。</summary>
    internal int DisplayMonth => _displayMonth;

    /// <summary>翻月（delta 为月数增量），并重建格子语义/选中态。</summary>
    internal void ShiftMonth(int delta)
    {
        var total = _displayYear * 12 + (_displayMonth - 1) + delta;
        _displayYear = total / 12;
        _displayMonth = total % 12 + 1;
        SyncCellStates();
        InvalidateMeasure();
        InvalidateDraw();
    }

    /// <summary>选定某日：上报回调（不自改 SelectedDate，受控回写由调用方负责）。</summary>
    internal void SelectDate(DateOnly date)
    {
        if (!_enabled)
            return;
        OnDateSelected?.Invoke(date);
    }

    /// <summary>键盘导航到的日期（格焦点）。跨月时先翻月再落位。</summary>
    internal void NavigateTo(DateOnly target)
    {
        if (target.Year != _displayYear || target.Month != _displayMonth)
        {
            // 先保存旧格焦点目标：重建后新格尚未绑定 Owner，必须借旧 Owner 发起请求触发目标表重建。
            _pendingFocusOwnerSource = _cells.FirstOrDefault(c => c.Focusable.IsFocused)?.Focusable;

            _displayYear = target.Year;
            _displayMonth = target.Month;
            SyncCellStates();
            InvalidateMeasure();

            // 键盘事件仍在分发中：旧格焦点尚未失效，立即请求新格会被旧路径覆盖。
            // 只记录目标日期，待本次量测完成后再经旧 Owner 落位。
            _pendingFocusDate = target;
            return;
        }

        foreach (var cell in _cells)
        {
            if (cell.Date == target)
            {
                cell.Focusable.RequestFocus();
                break;
            }
        }
    }

    /// <summary>重建 42 格（6 行 × 7）：首格为显示月第一个周一之前最近的周一，补位格指向相邻月。</summary>
    void SyncCellStates()
    {
        _cells.Clear();
        foreach (var child in Children.ToArray())
            Children.Remove(child);

        var firstOfMonth = new DateOnly(_displayYear, _displayMonth, 1);
        // 周一起：DayOfWeek 枚举周日=0，偏移 = (int)DayOfWeek 转为周一起算。
        var offset = ((int)firstOfMonth.DayOfWeek + 6) % 7;
        var firstCell = firstOfMonth.AddDays(-offset);

        for (var i = 0; i < 42; i++)
        {
            var date = firstCell.AddDays(i);
            var row = i / 7;
            var col = i % 7;
            var cell = new CalendarDayCellNode(this, date, _today,
                date == _selectedDate, col, row, _enabled);
            _cells.Add(cell);
            Add(cell);
        }
    }

    // 模板 HeaderText（Month 模式）：MMMM yyyy（不变量文化，与既有 yyyy-MM-dd 头文本同文化基线）。
    string TitleText => new DateOnly(_displayYear, _displayMonth, 1)
        .ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>星期行样式（WeekDayNameStyle：Caption 12px + SemiBold，在当前 Style 上覆盖）。</summary>
    TextStyle WeekdayStyle => Style with { FontSize = 12, Weight = FontWeight.SemiBold };

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        if (_cells.Count == 0)
            SyncCellStates();

        // HeaderNavigationButton：14px SemiBold（HeaderNavigationFontWeight）。
        _titleLayout = _measurer.Measure(
            new AnnotatedString(TitleText), Style with { Weight = FontWeight.SemiBold },
            double.PositiveInfinity, scope.LayoutDirection).Layout;
        _weekdayLayouts = new ITextLayout?[WeekdayNames.Length];
        for (var i = 0; i < WeekdayNames.Length; i++)
        {
            _weekdayLayouts[i] = _measurer.Measure(
                new AnnotatedString(WeekdayNames[i]), WeekdayStyle,
                double.PositiveInfinity, scope.LayoutDirection).Layout;
        }

        var size = constraints.Constrain(new Size(ViewWidth, ViewHeight));

        var placeables = new List<Placeable>(_cells.Count);
        foreach (var cell in _cells)
            placeables.Add(scope.Measure(cell, Constraints.Tight(CellSize, CellSize)));

        // 格子已量测：摆放闭包执行后完成本节点摆放，再在此落位跨月焦点（此时新格已 placed）。
        return scope.Layout(size.Width, size.Height, s =>
        {
            for (var i = 0; i < placeables.Count; i++)
            {
                var row = i / 7;
                var col = i % 7;
                s.Arrange(
                    placeables[i],
                    ContentMargin + col * CellSize,
                    GridTop + row * CellSize,
                    placeables[i].MeasuredSize);
            }

            ApplyPendingFocus();
        });
    }

    /// <summary>
    /// 量测完成后的跨月焦点落位（由 <see cref="Node.Measure"/> 调用链在布局闭包返回后触发）：
    /// 闭包内新格尚未登记进 FocusOwner，故不在其中请求；此处借旧格 Owner 发起请求，
    /// 其入口会先重建目标表再找到新格。
    /// </summary>
    void ApplyPendingFocus()
    {
        if (_pendingFocusDate is not { } pending)
            return;

        _pendingFocusDate = null;
        var source = _pendingFocusOwnerSource;
        _pendingFocusOwnerSource = null;

        CalendarDayCellNode? target = null;
        foreach (var cell in _cells)
        {
            if (cell.Date == pending)
            {
                target = cell;
                break;
            }
        }

        if (target is null)
            return;

        if (source?.Owner is { } owner)
            owner.RequestFocus(target.Focusable);
        else
            target.Focusable.RequestFocus();
    }

    /// <summary>标题行视觉矩形（HeaderButton：Margin 7,6,3,7，宽至翻月钮槽前）。</summary>
    Rect HeaderButtonRect(Rect bounds) => new(
        bounds.X + 7, bounds.Y + 6,
        Math.Max(0, bounds.Width - PrevButtonSlotWidth - NextButtonSlotWidth - 7 - 3),
        NavButtonHeight);

    /// <summary>翻月钮视觉矩形：Prev 槽宽 38（Margin 3,6,3,7）、Next 槽宽 42（Margin 3,6,7,7），
    /// 视觉高 35（行高 48 − 上下 Margin 6+7），字形 8px 居中（EDDB 上箭头=上一月、EDDC 下箭头=下一月，
    /// CalendarView 月份纵向滚动口径）。</summary>
    Rect NavButtonRect(Rect bounds, bool isPrev)
    {
        var slotX = isPrev
            ? bounds.Right - PrevButtonSlotWidth - NextButtonSlotWidth
            : bounds.Right - NextButtonSlotWidth;
        return new Rect(slotX + 3, bounds.Y + NavButtonTop, 32, NavButtonHeight);
    }

    protected override void DrawCore(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;

        // 标题行（模板）：HeaderButton（MonthYear 文本左对齐，悬停/按下态底）+ 右端 Prev/Next 翻月钮。
        var headerRect = HeaderButtonRect(bounds);
        var headerHovered = _navHoverHeader;
        var headerPressed = _navPressedDelta == 0 && headerRect.Contains(_navPointerLocal);
        if (_enabled && (headerHovered || headerPressed))
        {
            scope.Fill(headerRect, CornerRadius.All(UiTheme.ControlCornerRadius),
                headerPressed ? theme.SubtleFillColorTertiary : theme.SubtleFillColorSecondary);
        }

        var textColor = _enabled ? theme.TextColorFor(Style) : theme.TextFillColorDisabled;
        if (_titleLayout is not null)
        {
            // HeaderButton Margin 7 + Padding 8 → 文本左缘 15；垂直居中于行高。
            var titleOrigin = new Point(
                bounds.X + 15,
                bounds.Y + (HeaderRowHeight - _titleLayout.Size.Height) / 2);
            var titleColor = !_enabled ? theme.TextFillColorDisabled
                : headerPressed ? theme.TextFillColorSecondary
                : textColor;
            scope.Text(_titleLayout, titleOrigin, titleColor);
        }

        DrawNavButton(scope, bounds, isPrev: true);
        DrawNavButton(scope, bounds, isPrev: false);

        // 分隔线（模板 Border 1px，BorderBrush = ControlStrokeColorDefault）。
        scope.Fill(
            new Rect(bounds.X, bounds.Y + HeaderRowHeight, bounds.Width, DividerHeight),
            CornerRadius.Zero,
            theme.ControlStrokeColorDefault);

        // 星期行（WeekDayNames：SemiBold 12px、CalendarItemForeground 主色、列中心对齐）。
        var weekdayTop = bounds.Y + HeaderRowHeight + DividerHeight + ContentMargin;
        var weekdayColor = _enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled;
        for (var i = 0; i < 7; i++)
        {
            var layout = _weekdayLayouts.Length > i ? _weekdayLayouts[i] : null;
            if (layout is null)
                continue;

            var cellCenterX = bounds.X + ContentMargin + CellSize * i + CellSize / 2;
            scope.Text(
                layout,
                new Point(
                    cellCenterX - layout.Size.Width / 2,
                    weekdayTop + (WeekdayRowHeight - layout.Size.Height) / 2),
                weekdayColor);
        }
    }

    void DrawNavButton(DrawScope scope, Rect bounds, bool isPrev)
    {
        var theme = ThemeAmbient.Peek;
        var rect = NavButtonRect(bounds, isPrev);
        var delta = isPrev ? -1 : 1;
        var hovered = _navHoverDelta == delta;
        var pressed = _navPressedDelta == delta;
        if (_enabled && (hovered || pressed))
        {
            scope.Fill(rect, CornerRadius.All(UiTheme.ControlCornerRadius),
                pressed ? theme.SubtleFillColorTertiary : theme.SubtleFillColorSecondary);
        }

        var center = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        scope.FillGlyph(
            isPrev ? IconGlyphs.ChevronUp8 : IconGlyphs.ChevronDown8,
            center,
            _enabled ? theme.ControlStrongFillColorDefault : theme.ControlStrongFillColorDisabled);
    }

    /// <summary>翻月钮命中（标题行右端两槽）。</summary>
    internal bool TryNavAt(Point local, out int delta)
    {
        delta = 0;
        if (local.Y < 0 || local.Y >= HeaderRowHeight)
            return false;

        var prevRect = NavButtonRect(new Rect(0, 0, Size.Width, Size.Height), isPrev: true);
        if (prevRect.Contains(local))
        {
            delta = -1;
            return true;
        }

        var nextRect = NavButtonRect(new Rect(0, 0, Size.Width, Size.Height), isPrev: false);
        if (nextRect.Contains(local))
        {
            delta = 1;
            return true;
        }

        return false;
    }

    /// <summary>单日格节点（CalendarViewDayItem）：独立焦点/语义；选中为强调边框、今日为强调填充
    /// （同为时填充+内白边），悬停/按下子态底色，焦点外扩环（FocusVisualMargin −3）。</summary>
    internal sealed class CalendarDayCellNode : Node
    {
        private readonly CalendarGridNode _owner;
        private readonly TextMeasurer _measurer;
        private readonly Semantics _semantics = new();
        private readonly InteractionSource _interaction = new();
        private bool _selected;
        private bool _enabled = true;

        private ITextLayout? _dayLayout;

        internal CalendarDayCellNode(
            CalendarGridNode owner,
            DateOnly date,
            DateOnly today,
            bool selected,
            int column,
            int row,
            bool enabled)
            : base(NodeKind.Custom)
        {
            _owner = owner;
            _measurer = owner._measurer;
            Date = date;
            IsToday = date == today;
            IsInMonth = date.Month == owner._displayMonth;
            _selected = selected;
            _enabled = enabled;
            Column = column;
            Row = row;

            Focusable = new Focusable { InteractionSource = _interaction };
            var clickable = new Clickable { Enabled = enabled, OnClick = Activate, InteractionSource = _interaction };
            _semantics.Configuration.Set(SemanticsProperties.Selected, selected);
            _semantics.Configuration.Set(SemanticsProperties.Text, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            _semantics.Configuration.Set(SemanticsProperties.CollectionItemInfo,
                new CollectionItemInfo(row, 1, column, 1));

            Focusable.FocusStateChanged += _ => InvalidateDraw();
            Modifiers.AddPinned(Focusable);
            Modifiers.AddPinned(clickable);
            Modifiers.AddPinned(new KeyHandlerModifierNode { Handler = OnCellKey });
            Modifiers.AddPinned(_semantics);
            _clickable = clickable;
        }

        private readonly Clickable _clickable;

        internal CalendarGridNode Owner => _owner;

        internal Focusable Focusable { get; }

        internal DateOnly Date { get; }

        internal bool IsToday { get; }

        internal bool IsInMonth { get; }

        internal int Column { get; }

        internal int Row { get; }

        internal bool Selected
        {
            get => _selected;
            set
            {
                if (_selected == value)
                    return;
                _selected = value;
                _semantics.Configuration.Set(SemanticsProperties.Selected, value);
                InvalidateDraw();
            }
        }

        internal bool Enabled
        {
            get => _enabled;
            set
            {
                if (_enabled == value)
                    return;
                _enabled = value;
                _clickable.Enabled = value;
                InvalidateDraw();
            }
        }

        internal void Activate()
        {
            if (!_enabled)
                return;
            _owner.SelectDate(Date);
        }

        /// <summary>格键盘处理（通用键盘处理器转发至此）：方向键格间移动（跨月自动翻页），Space/Enter 选定当前格。</summary>
        internal bool OnCellKey(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (pass != KeyEventPass.Main ||
                keyEvent.Type != KeyEventType.KeyDown ||
                !_enabled)
            {
                return false;
            }

            switch (keyEvent.Key)
            {
                case Key.Space:
                case Key.Enter:
                    Activate();
                    return true;
                case Key.Left:
                    _owner.NavigateTo(Date.AddDays(-1));
                    return true;
                case Key.Right:
                    _owner.NavigateTo(Date.AddDays(1));
                    return true;
                case Key.Up:
                    _owner.NavigateTo(Date.AddDays(-7));
                    return true;
                case Key.Down:
                    _owner.NavigateTo(Date.AddDays(7));
                    return true;
                case Key.Home:
                    _owner.NavigateTo(new DateOnly(Date.Year, Date.Month, 1));
                    return true;
                case Key.End:
                    _owner.NavigateTo(new DateOnly(Date.Year, Date.Month,
                        DateTime.DaysInMonth(Date.Year, Date.Month)));
                    return true;
                default:
                    return false;
            }
        }

        protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
        {
            _dayLayout = _measurer.Measure(
                new AnnotatedString(Date.Day.ToString(CultureInfo.InvariantCulture)),
                _owner.Style,
                double.PositiveInfinity,
                scope.LayoutDirection).Layout;
            var size = constraints.Constrain(new Size(CellSize, CellSize));
            return scope.Layout(size.Width, size.Height, _ => { });
        }

        protected override void DrawCore(DrawScope scope)
        {
            // CalendarViewDayItem 口径（perf2026）：视觉矩形 = 格 bounds 内缩 Margin 1 + DayItemMargin 上 3；
            // 今日 AccentFill 填充（Hover Secondary/Pressed Tertiary/Disabled Disabled）；
            // 选中非今日只描 1px Accent 边（Hover AccentSecondary 边、Pressed Tertiary 边）；
            // 今日+选中在填充内再描 1px 白内边（TodaySelectedInnerBorder）；
            // 文本：今日白、选中强调字、越界次级（Hover 主色/Pressed 次次级）、常态主色、禁用灰。
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var visual = new Rect(bounds.X + 1, bounds.Y + 4, Math.Max(0, bounds.Width - 2), Math.Max(0, bounds.Height - 5));
            var radius = CornerRadius.All(UiTheme.ControlCornerRadius);
            var state = _interaction.CaptureState(theme, _enabled);

            Color textColor;
            if (IsToday)
            {
                var fill = !_enabled ? theme.AccentFillColorDisabled
                    : state.Pressed ? theme.AccentFillColorTertiary
                    : state.Hovered ? theme.AccentFillColorSecondary
                    : theme.AccentFillColorDefault;
                scope.Fill(visual, radius, fill);
                if (_selected)
                    scope.Stroke(visual.Inflate(Thickness.All(-1)), CornerRadius.All(Math.Max(0, UiTheme.ControlCornerRadius - 1)), theme.TextOnAccentFillColorPrimary, 1);
                textColor = _enabled ? theme.TextOnAccentFillColorPrimary : theme.TextFillColorDisabled;
            }
            else if (_selected)
            {
                var border = !_enabled ? theme.AccentFillColorDisabled
                    : state.Pressed ? theme.SubtleFillColorTertiary
                    : state.Hovered ? theme.AccentFillColorSecondary
                    : theme.AccentFillColorDefault;
                scope.Stroke(visual, radius, border, 1);
                textColor = !_enabled ? theme.AccentTextFillColorDisabled
                    : state.Pressed ? theme.AccentTextFillColorTertiary
                    : theme.AccentTextFillColorPrimary;
            }
            else
            {
                if (_enabled && state.Pressed)
                    scope.Fill(visual, radius, theme.SubtleFillColorTertiary);
                else if (_enabled && state.Hovered)
                    scope.Fill(visual, radius, theme.SubtleFillColorSecondary);

                textColor = !_enabled ? theme.TextFillColorDisabled
                    : !IsInMonth
                        ? state.Pressed ? theme.AccentTextFillColorTertiary
                        : state.Hovered ? theme.TextFillColorPrimary
                        : theme.TextFillColorSecondary
                    : state.Pressed ? theme.TextFillColorSecondary
                    : theme.TextColorFor(_owner.Style);
            }

            if (_dayLayout is not null)
            {
                // DayItem Padding 0,0,0,4：文本在视觉矩形内上移 2。
                var origin = new Point(
                    bounds.X + bounds.Width / 2 - _dayLayout.Size.Width / 2,
                    visual.Y + visual.Height / 2 - _dayLayout.Size.Height / 2 - 2);
                scope.Text(_dayLayout, origin, textColor);
            }

            if (Focusable.IsKeyboardFocused)
            {
                // FocusVisualMargin=-3：外环外扩 3 描 2px 主刷、内环贴视觉边 1px 次刷。
                scope.Stroke(visual.Inflate(Thickness.All(3)), CornerRadius.All(UiTheme.ControlCornerRadius + 3), theme.FocusStrokeColorOuter, 2);
                scope.Stroke(visual, radius, theme.FocusStrokeColorInner, 1);
            }
        }
    }
}
