using System;
using System.Collections.Generic;
using System.Globalization;

namespace Reactor.Core;

/// <summary>
/// 月历网格节点（对应 WinUI <c>CalendarView</c> 的单月视图 / Compose Material3 DatePicker 的日期网格）：
/// 7 列（周一起）、上下月补位格灰显、今天圆点标记、选中填充；‹ › 翻月按钮；
/// 每格为独立子节点（焦点与语义各自持有），方向键在格间移动（跨月自动翻页并选中）。
/// 本节点不持有「已选日期」真值——选中态经 <see cref="SelectedDate"/> 受控注入，
/// 点击/键盘选定经 <see cref="OnDateSelected"/> 上报（调用方回写 SelectedDate，通常同时关闭浮层）。
/// </summary>
public sealed class CalendarGridNode : Node
{
    private const double CellSize = 36;
    private const double HeaderHeight = 28;
    private const double NavButtonWidth = 32;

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
    private ITextLayout? _weekdayLayout;
    private ITextLayout? _prevLayout;
    private ITextLayout? _nextLayout;

    public CalendarGridNode(
        ITextShaper shaper,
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
        Modifiers.AddPinned(new CalendarNavPointerNode(this));
        Modifiers.AddPinned(new CalendarNavKeyNode(this));
    }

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

    string TitleText => string.Create(CultureInfo.InvariantCulture, $"{_displayYear}年{_displayMonth}月");

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        if (_cells.Count == 0)
            SyncCellStates();

        _titleLayout = _measurer.Measure(
            new AnnotatedString(TitleText), Style, double.PositiveInfinity, scope.LayoutDirection).Layout;
        _weekdayLayout = _measurer.Measure(
            new AnnotatedString(string.Join(" ", WeekdayNames)), Style, double.PositiveInfinity, scope.LayoutDirection).Layout;
        _prevLayout = _measurer.Measure(
            new AnnotatedString("‹"), Style, double.PositiveInfinity, scope.LayoutDirection).Layout;
        _nextLayout = _measurer.Measure(
            new AnnotatedString("›"), Style, double.PositiveInfinity, scope.LayoutDirection).Layout;

        var gridWidth = CellSize * 7;
        var width = gridWidth;
        var height = HeaderHeight * 2 + CellSize * 6;
        var size = constraints.Constrain(new Size(width, height));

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
                s.Place(
                    placeables[i],
                    col * CellSize,
                    HeaderHeight * 2 + row * CellSize);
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

    protected override void DrawCore(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;

        // 标题行：左翻月钮 + 标题 + 右翻月钮。
        var textColor = _enabled ? theme.TextColorFor(Style) : theme.TextFillColorDisabled;
        if (_titleLayout is not null)
        {
            var titleOrigin = new Point(
                bounds.X + NavButtonWidth,
                bounds.Y + (HeaderHeight - _titleLayout.Size.Height) / 2);
            scope.Text(_titleLayout, titleOrigin, textColor);
        }

        DrawNavGlyph(scope, bounds, _prevLayout, isPrev: true);
        DrawNavGlyph(scope, bounds, _nextLayout, isPrev: false);

        // 星期行。
        if (_weekdayLayout is not null)
        {
            var weekdayOrigin = new Point(
                bounds.X,
                bounds.Y + HeaderHeight + (HeaderHeight - _weekdayLayout.Size.Height) / 2);
            // 七个星期名按格宽均布：逐字绘制以对齐列中心。
            for (var i = 0; i < 7; i++)
            {
                var cellCenterX = bounds.X + CellSize * i + CellSize / 2;
                var ch = WeekdayNames[i];
                var layout = _measurer.Measure(
                    new AnnotatedString(ch), Style, double.PositiveInfinity, LayoutDirection.Ltr).Layout;
                scope.Text(
                    layout,
                    new Point(cellCenterX - layout.Size.Width / 2, weekdayOrigin.Y),
                    _enabled ? theme.TextFillColorSecondary : theme.TextFillColorDisabled);
            }
        }
    }

    void DrawNavGlyph(DrawScope scope, Rect bounds, ITextLayout? glyph, bool isPrev)
    {
        if (glyph is null)
            return;

        var theme = ThemeAmbient.Peek;
        var x = isPrev ? bounds.X : bounds.Right - NavButtonWidth;
        var origin = new Point(
            x + (NavButtonWidth - glyph.Size.Width) / 2,
            bounds.Y + (HeaderHeight - glyph.Size.Height) / 2);
        scope.Text(glyph, origin, _enabled ? theme.TextColorFor(Style) : theme.TextFillColorDisabled);
    }

    /// <summary>翻月钮命中（标题行两端）。</summary>
    internal bool TryNavAt(Point local, out int delta)
    {
        delta = 0;
        if (local.Y < 0 || local.Y >= HeaderHeight * 2)
            return false;

        if (local.X < NavButtonWidth)
        {
            delta = -1;
            return true;
        }

        var right = Size.Width - NavButtonWidth;
        if (local.X >= right)
        {
            delta = 1;
            return true;
        }

        return false;
    }

    /// <summary>单日格节点：独立焦点/语义，绘制日期数字、选中填充、今天圆点与聚焦描边。</summary>
    internal sealed class CalendarDayCellNode : Node
    {
        private readonly CalendarGridNode _owner;
        private readonly TextMeasurer _measurer;
        private readonly Semantics _semantics = new();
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

            Focusable = new Focusable();
            var clickable = new Clickable { Enabled = enabled, OnClick = Activate };
            _semantics.Configuration.Set(SemanticsProperties.Selected, selected);
            _semantics.Configuration.Set(SemanticsProperties.Text, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            _semantics.Configuration.Set(SemanticsProperties.CollectionItemInfo,
                new CollectionItemInfo(row, 1, column, 1));

            Focusable.FocusStateChanged += _ => InvalidateDraw();
            Modifiers.AddPinned(Focusable);
            Modifiers.AddPinned(clickable);
            Modifiers.AddPinned(new CalendarCellObserveNode(this));
            Modifiers.AddPinned(new CalendarCellKeyNode(this));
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
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
            var radius = CornerRadius.All(UiTheme.ControlCornerRadius);

            if (_selected)
            {
                scope.Fill(
                    bounds,
                    radius,
                    _enabled ? theme.AccentFillColorDefault : theme.AccentFillColorDisabled);
            }
            else if (Focusable.IsFocused)
            {
                // WinUI 焦点视觉：外圈 FocusStrokeColorOuter + 内圈 FocusStrokeColorInner。
                scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(UiTheme.ControlCornerRadius + 1), theme.FocusStrokeColorOuter, 1);
                scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
            }

            if (_dayLayout is not null)
            {
                Color textColor;
                if (_selected)
                    textColor = _enabled ? theme.TextOnAccentFillColorPrimary : theme.TextOnAccentFillColorDisabled;
                else if (!_enabled)
                    textColor = theme.TextFillColorDisabled;
                else if (!IsInMonth)
                    textColor = theme.TextFillColorTertiary;
                else if (IsToday)
                    textColor = theme.AccentTextFillColorPrimary;
                else
                    textColor = theme.TextColorFor(_owner.Style);

                var origin = new Point(
                    center.X - _dayLayout.Size.Width / 2,
                    center.Y - _dayLayout.Size.Height / 2);
                scope.Text(_dayLayout, origin, textColor);
            }

            if (IsToday && !_selected)
            {
                var dotRadius = 2.5;
                scope.Fill(
                    new Rect(center.X - dotRadius, bounds.Bottom - 7, dotRadius * 2, dotRadius * 2),
                    CornerRadius.All(dotRadius),
                    _enabled ? theme.AccentTextFillColorPrimary : theme.TextFillColorDisabled);
            }
        }
    }

    /// <summary>格悬停/按下状态变化时让格重绘（不消费事件）。</summary>
    private sealed class CalendarCellObserveNode(CalendarDayCellNode owner) : PointerInputModifierNode
    {
        public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size)
        {
            if (pass != PointerEventPass.Main)
                return;

            if (pointerEvent.Type is
                PointerEventType.Enter or PointerEventType.Exit or
                PointerEventType.Press or PointerEventType.Release or PointerEventType.Move)
            {
                owner.InvalidateDraw();
            }
        }
    }

    /// <summary>格键盘节点：方向键格间移动（跨月自动翻页），Space/Enter 选定当前格。</summary>
    private sealed class CalendarCellKeyNode(CalendarDayCellNode cell) : KeyInputModifierNode
    {
        public override bool OnKeyEvent(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (pass != KeyEventPass.Main ||
                keyEvent.Type != KeyEventType.KeyDown ||
                !cell.Enabled)
            {
                return false;
            }

            switch (keyEvent.Key)
            {
                case Key.Space:
                case Key.Enter:
                    cell.Activate();
                    return true;
                case Key.Left:
                    cell.Owner.NavigateTo(cell.Date.AddDays(-1));
                    return true;
                case Key.Right:
                    cell.Owner.NavigateTo(cell.Date.AddDays(1));
                    return true;
                case Key.Up:
                    cell.Owner.NavigateTo(cell.Date.AddDays(-7));
                    return true;
                case Key.Down:
                    cell.Owner.NavigateTo(cell.Date.AddDays(7));
                    return true;
                case Key.Home:
                    cell.Owner.NavigateTo(new DateOnly(cell.Date.Year, cell.Date.Month, 1));
                    return true;
                case Key.End:
                    cell.Owner.NavigateTo(new DateOnly(cell.Date.Year, cell.Date.Month,
                        DateTime.DaysInMonth(cell.Date.Year, cell.Date.Month)));
                    return true;
                default:
                    return false;
            }
        }
    }

    /// <summary>翻月指针节点：标题行两端按钮区按下/抬起翻月（Initial 趟消费，避免落到下层）。</summary>
    private sealed class CalendarNavPointerNode(CalendarGridNode owner) : PointerInputModifierNode
    {
        private int _pressedDelta;
        private long _trackedId;
        private bool _fired;

        public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size)
        {
            if (!owner.Enabled || pass != PointerEventPass.Initial || pointerEvent.Changes.Count == 0)
                return;

            var change = pointerEvent.Changes[0];
            var inNav = owner.TryNavAt(change.Position, out var delta);

            switch (pointerEvent.Type)
            {
                case PointerEventType.Press:
                    if (!inNav || change.IsConsumed)
                        break;

                    _pressedDelta = delta;
                    _trackedId = change.Id;
                    _fired = false;
                    change.Consume();
                    break;

                case PointerEventType.Release:
                    if (_pressedDelta == 0 || change.Id != _trackedId || _fired)
                        break;

                    _fired = true;
                    if (inNav && delta == _pressedDelta)
                        owner.ShiftMonth(_pressedDelta);

                    _pressedDelta = 0;
                    break;

                case PointerEventType.Cancel:
                    _pressedDelta = 0;
                    break;
            }
        }

        public override void OnCancelPointerInput() => _pressedDelta = 0;
    }

    /// <summary>翻月键节点占位：方向键由格节点处理，本节点不拦截。</summary>
    private sealed class CalendarNavKeyNode(CalendarGridNode owner) : KeyInputModifierNode
    {
        public override bool OnKeyEvent(KeyEvent keyEvent, KeyEventPass pass)
        {
            _ = owner;
            _ = pass;
            _ = keyEvent;
            return false;
        }
    }
}

/// <summary>
/// 日期选择器节点（对应 WinUI <c>CalendarDatePicker</c> 的只读选择形）：
/// 子节点约定为 [选择头锚点, 可选 PopupNode 月历]，本体只占选择头尺寸，
/// 月历浮层从选择头下方溢出展开；打开沿自动聚焦到选中日格（无选中时聚焦今天格）。
/// 外点/Escape 关闭由 PopupNode 负责并经其 OnDismissRequest 上报。
/// </summary>
public sealed class DatePickerNode : Node
{
    private bool _wasOpen;

    public DatePickerNode()
        : base(NodeKind.Custom)
    {
    }

    /// <summary>当前浮层（无浮层子节点时为 null）。</summary>
    internal PopupNode? MenuPopup =>
        Children.Count > 1 ? Children[1] as PopupNode : null;

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        if (Children.Count == 0)
        {
            var empty = constraints.Constrain(Size.Zero);
            return scope.Layout(empty.Width, empty.Height, _ => { });
        }

        var anchor = scope.Measure(Children[0], constraints);
        var size = constraints.Constrain(anchor.MeasuredSize);

        Placeable? popup = null;
        var menu = MenuPopup;
        if (menu is not null)
        {
            menu.Placement = PopupPlacement.TopLeft;
            menu.OffsetX = 0;
            menu.OffsetY = anchor.MeasuredSize.Height;
            popup = scope.Measure(
                menu,
                constraints with { MinWidth = 0, MinHeight = 0 });

            var open = menu.HasContent;
            if (open && !_wasOpen)
                FocusSelectedCell(menu);

            _wasOpen = open;
        }
        else
        {
            _wasOpen = false;
        }

        return scope.Layout(size.Width, size.Height, s =>
        {
            s.Place(anchor, 0, 0);
            if (popup is not null)
                s.Place(popup, 0, 0);
        });
    }

    static void FocusSelectedCell(Node subtree)
    {
        // 优先选中格，其次今天格，其次首格。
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

        (selectedCell ?? todayCell ?? first)?.Focusable.RequestFocus();
    }
}
