using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Reactor.Core;

namespace Reactor.Core;

/// <summary>
/// Date/Time 双钮飞层面板节点（对应 WinUI <c>DatePickerFlyoutPresenter</c>/<c>TimePickerFlyoutPresenter</c>）：
/// 三列 LoopingSelector（回绕滚动 + 强制吸附）+ 底部 Accept/Dismiss 双钮行（高 41）。
/// 滚动只改待选值——Accept 才经回调提交（调用方通常同时关闭），Dismiss 只关闭；
/// 横向页缘回绕、纵向连续切换不误关（旧箭头面板「点一下即关」的根因即在此）。
/// 规格：Date 宽 296（Day 78*/Month 132*/Year 78*）、Time 宽 242（三等分），项高 40，
/// 视图高 240（HighlightRect 高 40、Margin 4,2,4,2），列间 1px 分隔线；吸附动画 decay 飞行 + 167ms 补间，
/// 上/下 RepeatButton（高 34、字形 8px、按下缩放 0.875）在悬停列时浮现。
/// </summary>
internal sealed class DateTimeFlyoutPanelNode : Node
{
    internal const float ItemHeight = 40;
    private const float ViewportHeight = 240;
    private const float AcceptRowHeight = 41;
    private const float BorderInset = 1;
    private const float PanelHeight = ViewportHeight + AcceptRowHeight + BorderInset * 2;
    private const float UpDownButtonHeight = 34;
    private const double DatePanelWidth = 296;
    private const double TimePanelWidth = 242;

    private static readonly TweenSpec<float> SnapSpec = new(167, easing: EasingFunctions.WinUiFastOutSlowIn);
    private static readonly ExponentialDecayAnimationSpec DecaySpec = new();

    /// <summary>高亮带中心距面板顶（放置重叠计算用：BorderInset + 视口高/2）。</summary>
    internal static float BandCenterFromPanelTop => BorderInset + ViewportHeight / 2;

    /// <summary>打开展开动画进度（0→1，250ms PopupThemeTransition 口径）：项按距带中心距离压缩、
    /// 裁剪窗由带向外展开，选中项恒在带中心（与头本体对齐的 ComboBox 式展开）。</summary>
    private Animatable<float, AnimationVector1D> _openAnim;
    private bool _openStarted;

    private sealed class Column
    {
        public required string[] Texts;
        public required int[] Values;
        public required float Weight;
        public required Animatable<float, AnimationVector1D> Offset;
        public CancellationTokenSource? SnapCts;

        /// <summary>不回绕列（TimePicker 的 AM/PM 列）：只画 0..len-1 两项、步进/吸附钳制在区间内、
        /// 无上下箭头钮（WinUI 样式：周期列上下空白，不重复 AM/PM）。</summary>
        public bool NoWrap;

        /// <summary>当前选中下标（Offset 四舍五入后回绕）。</summary>
        public int SelectedIndex
        {
            get
            {
                if (Values.Length == 0)
                    return 0;
                var raw = (int)Math.Round(Offset.Value / ItemHeight);
                var mod = raw % Values.Length;
                return mod < 0 ? mod + Values.Length : mod;
            }
        }
    }

    private readonly TextMeasurer _measurer;
    private readonly MonotonicFrameClock? _clock;
    private readonly List<Column> _columns = [];
    private readonly Semantics _semantics = new();
    private readonly Focusable _focusable = new();

    private bool _isDate;
    private double _panelWidth = DatePanelWidth;
    private double _acceptLeftMargin = 4;
    private int _minuteStep = 1;
    private bool _enabled = true;
    private TextStyle _style = TextStyle.Default;
    private string _configSignature = "";

    /// <summary>待选日期（Date 模式，列滚动时随选中项变化）。</summary>
    private DateOnly _pendingDate;

    /// <summary>待选时间（Time 模式：小时 0..23、分钟按步进对齐）。</summary>
    private TimeOnly _pendingTime;

    private int _focusedColumn;
    private int _hoverColumn = -1;
    private int _hoverZone; // 0 无 1 Accept 2 Dismiss（底色状态用）
    private int _pressZone; // 0 无 1 Accept 2 Dismiss
    private int _pressColumn = -1;
    private int _pressButtonDir; // -1 上钮 +1 下钮（0 无）
    private bool _dragging;
    private long _dragId;
    private float _lastY;
    private float _pressY;
    private bool _dragMoved;
    private long _lastSampleTime;
    private float _lastSampleY;
    private float _velocityPxPerSec;
    private CancellationTokenSource? _repeatCts;

    public Action<DateOnly>? OnDateAccepted { get; set; }
    public Action<TimeOnly>? OnTimeAccepted { get; set; }
    public Action? OnDismissed { get; set; }

    /// <summary>开浮层落焦（面板单焦点，首列为默认聚焦列 _focusedColumn=0）。</summary>
    internal bool TryFocus() => _focusable.RequestFocus();

    public DateTimeFlyoutPanelNode(AvaloniaTextShaper shaper, MonotonicFrameClock? clock = null)
        : base(NodeKind.Custom)
    {
        ArgumentNullException.ThrowIfNull(shaper);
        _measurer = new TextMeasurer(shaper);
        _clock = clock;
        _openAnim = new Animatable<float, AnimationVector1D>(0f, TwoWayConverters.Float, clock);
        _pendingDate = DateOnly.FromDateTime(DateTime.Today);

        Modifiers.AddPinned(_focusable);
        Modifiers.AddPinned(_semantics);
        Modifiers.AddPinned(new PointerHandlerModifierNode
        {
            Handler = OnPointer,
            Cancelled = OnPointerCancelled,
        });
        Modifiers.AddPinned(new KeyHandlerModifierNode { Handler = OnKey });

        _focusable.FocusStateChanged += _ => InvalidateDraw();
        RefreshSemanticsText();
    }

    /// <summary>按模式与受控值配置（签名不变时不重建列、不打断正在进行的滚动；Date 模式待选值
    /// 只在签名变化——即外部受控值变更——时重置回受控值，进行中的滚动不被父级重渲染复位）。</summary>
    internal void ApplyConfig(
        bool isDate,
        DateOnly? dateValue,
        DateOnly today,
        TimeOnly timeValue,
        int minuteStep,
        bool enabled,
        TextStyle style,
        Action<DateOnly>? onDateAccepted,
        Action<TimeOnly>? onTimeAccepted,
        Action? onDismissed,
        int openTick = 0,
        double panelWidth = 0,
        Animatable<float, AnimationVector1D>? openAnimation = null)
    {
        // 展开进度可由声明层共享（飞层呈现器外层动画裁剪与面板内裁剪共用同一进度）。
        if (openAnimation is not null && !ReferenceEquals(_openAnim, openAnimation))
            _openAnim = openAnimation;
        _style = style.Equals(default(TextStyle)) ? TextStyle.Default : style;
        OnDateAccepted = onDateAccepted;
        OnTimeAccepted = onTimeAccepted;
        OnDismissed = onDismissed;
        if (enabled != _enabled)
        {
            _enabled = enabled;
            InvalidateDraw();
        }

        // 面板宽跟随本体实际宽（WinUI DatePickerFlyout 代码：presenter Width/MinWidth = FlyoutButton ActualWidth）：
        // 钳制在模板 Min/Max 区（Date 296..456 / Time 242..456）；0 表示未知、回落模板默认宽。
        var desiredWidth = panelWidth > 0
            ? Math.Clamp(panelWidth, isDate ? DatePanelWidth : TimePanelWidth, 456)
            : isDate ? DatePanelWidth : TimePanelWidth;
        if (desiredWidth != _panelWidth)
        {
            _panelWidth = desiredWidth;
            InvalidateMeasure();
            InvalidateDraw();
        }

        var signature = string.Create(CultureInfo.InvariantCulture,
            $"{(isDate ? 'D' : 'T')}|{minuteStep}|{dateValue:yyyy-MM-dd}|{timeValue:HH:mm}|{openTick}");
        if (signature == _configSignature && _columns.Count > 0)
            return;

        _configSignature = signature;
        _openAnim.SnapTo(0f);
        _openStarted = false;
        _isDate = isDate;
        _minuteStep = minuteStep;
        _panelWidth = desiredWidth;
        _acceptLeftMargin = isDate ? 4 : 2;
        _focusedColumn = 0;
        _hoverColumn = -1;
        CancelColumnAnimations();

        if (isDate)
        {
            _pendingDate = dateValue ?? today;
            BuildDateColumns(_pendingDate);
        }
        else
        {
            _pendingTime = SnapTime(timeValue);
            BuildTimeColumns(_pendingTime);
        }

        RefreshSemanticsText();
        InvalidateMeasure();
        InvalidateDraw();
    }

    TimeOnly SnapTime(TimeOnly value)
    {
        var minute = _minuteStep > 0 ? (value.Minute / _minuteStep) * _minuteStep : value.Minute;
        return new TimeOnly(value.Hour, minute);
    }

    Animatable<float, AnimationVector1D> NewOffsetAnim(float initial) =>
        new(initial, TwoWayConverters.Float, _clock);

    Column MakeDateColumn(string[] texts, int[] values, float weight, int selectedValue)
    {
        var idx = Array.IndexOf(values, selectedValue);
        if (idx < 0)
            idx = 0;
        return new Column
        {
            Texts = texts,
            Values = values,
            Weight = weight,
            Offset = NewOffsetAnim(idx * ItemHeight),
        };
    }

    void BuildDateColumns(DateOnly date)
    {
        _columns.Clear();

        var dayCount = DateTime.DaysInMonth(date.Year, date.Month);
        var dayTexts = new string[dayCount];
        var dayValues = new int[dayCount];
        for (var d = 1; d <= dayCount; d++)
        {
            dayTexts[d - 1] = d.ToString(CultureInfo.InvariantCulture);
            dayValues[d - 1] = d;
        }

        _columns.Add(MakeDateColumn(dayTexts, dayValues, 78, date.Day));

        var monthTexts = new string[12];
        var monthValues = new int[12];
        for (var m = 1; m <= 12; m++)
        {
            monthTexts[m - 1] = new DateOnly(2000, m, 1).ToString("MMMM", CultureInfo.InvariantCulture);
            monthValues[m - 1] = m;
        }

        _columns.Add(MakeDateColumn(monthTexts, monthValues, 132, date.Month));

        // 年份回绕范围同 WinUI DatePicker 默认 MinYear/MaxYear（1600..9999），量测绘制按视窗取项、不预排全部布局。
        var yearTexts = new string[9999 - 1600 + 1];
        var yearValues = new int[yearTexts.Length];
        for (var y = 1600; y <= 9999; y++)
        {
            yearTexts[y - 1600] = y.ToString(CultureInfo.InvariantCulture);
            yearValues[y - 1600] = y;
        }

        _columns.Add(MakeDateColumn(yearTexts, yearValues, 78, date.Year));
    }

    void BuildTimeColumns(TimeOnly time)
    {
        _columns.Clear();

        var hourTexts = new string[12];
        var hourValues = new int[12];
        for (var h = 1; h <= 12; h++)
        {
            hourTexts[h - 1] = h.ToString(CultureInfo.InvariantCulture);
            hourValues[h - 1] = h;
        }

        _columns.Add(MakeDateColumn(hourTexts, hourValues, 1, Hour12Of(time.Hour)));

        var minuteCount = 60 / _minuteStep;
        var minuteTexts = new string[minuteCount];
        var minuteValues = new int[minuteCount];
        for (var i = 0; i < minuteCount; i++)
        {
            minuteTexts[i] = (i * _minuteStep).ToString("00", CultureInfo.InvariantCulture);
            minuteValues[i] = i * _minuteStep;
        }

        _columns.Add(MakeDateColumn(minuteTexts, minuteValues, 1, time.Minute));

        var periodColumn = MakeDateColumn(
            new[] { "AM", "PM" }, new[] { 0, 1 }, 1, time.Hour < 12 ? 0 : 1);
        periodColumn.NoWrap = true;
        _columns.Add(periodColumn);
    }

    static int Hour12Of(int hour24) => hour24 % 12 == 0 ? 12 : hour24 % 12;

    void RefreshSemanticsText()
    {
        var text = _isDate
            ? ComposePendingDate().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : ComposePendingTime().ToString("HH:mm", CultureInfo.InvariantCulture);
        _semantics.Configuration.Set(SemanticsProperties.Text, text);
    }

    DateOnly ComposePendingDate()
    {
        if (_columns.Count < 3)
            return _pendingDate;
        var year = _columns[2].Values[_columns[2].SelectedIndex];
        var month = _columns[1].Values[_columns[1].SelectedIndex];
        var day = _columns[0].Values[_columns[0].SelectedIndex];
        var days = DateTime.DaysInMonth(year, month);
        return new DateOnly(year, month, Math.Min(day, days));
    }

    TimeOnly ComposePendingTime()
    {
        if (_columns.Count < 3)
            return _pendingTime;
        var hour12 = _columns[0].Values[_columns[0].SelectedIndex];
        var minute = _columns[1].Values[_columns[1].SelectedIndex];
        var pm = _columns[2].Values[_columns[2].SelectedIndex] == 1;
        var hour24 = (hour12 % 12) + (pm ? 12 : 0);
        return new TimeOnly(hour24, minute);
    }

    /// <summary>月/年列落位后重建日列（天数按新年月）并钳待选日到当月末。</summary>
    void RefreshDayColumn()
    {
        if (!_isDate || _columns.Count < 3)
            return;

        var pending = ComposePendingDate();
        var dayCount = DateTime.DaysInMonth(pending.Year, pending.Month);
        var dayColumn = _columns[0];
        if (dayColumn.Values.Length == dayCount)
            return;

        var keepDay = Math.Min(_pendingDate.Day, dayCount);
        dayColumn.SnapCts?.Cancel();
        dayColumn.Texts = BuildRangeTexts(1, dayCount);
        dayColumn.Values = BuildRangeValues(1, dayCount);
        dayColumn.Offset.SnapTo(DayIndexOf(keepDay) * ItemHeight);
    }

    static int DayIndexOf(int day) => Math.Max(0, day - 1);

    static string[] BuildRangeTexts(int first, int count)
    {
        var texts = new string[count];
        for (var i = 0; i < count; i++)
            texts[i] = (first + i).ToString(CultureInfo.InvariantCulture);
        return texts;
    }

    static int[] BuildRangeValues(int first, int count)
    {
        var values = new int[count];
        for (var i = 0; i < count; i++)
            values[i] = first + i;
        return values;
    }

    /// <summary>列落位后同步待选值（月/年变化时重建日列）与语义文本。</summary>
    void OnColumnSettled(int columnIndex)
    {
        if (_isDate)
        {
            _pendingDate = ComposePendingDate();
            if (columnIndex == 1 || columnIndex == 2)
                RefreshDayColumn();
        }
        else
        {
            _pendingTime = ComposePendingTime();
        }

        RefreshSemanticsText();
        InvalidateDraw();
    }

    // ---- 几何 ----

    /// <summary>列宽（权重分配，扣除列间 1px 分隔线后的内容宽）。</summary>
    float[] ColumnWidths()
    {
        var contentW = _panelWidth - BorderInset * 2;
        var spacers = Math.Max(0, _columns.Count - 1) * 1.0;
        var totalWeight = 0f;
        foreach (var c in _columns)
            totalWeight += c.Weight;
        if (totalWeight <= 0 || _columns.Count == 0)
            return [];

        var widths = new float[_columns.Count];
        var avail = contentW - spacers;
        for (var i = 0; i < _columns.Count; i++)
            widths[i] = (float)(avail * _columns[i].Weight / totalWeight);
        return widths;
    }

    Rect ColumnRect(int index, float[] widths)
    {
        var x = BorderInset;
        for (var i = 0; i < index; i++)
            x += widths[i] + 1;
        return new Rect(x, BorderInset, widths[index], ViewportHeight);
    }

    Rect AcceptRect() => new(
        _acceptLeftMargin, BorderInset + ViewportHeight + 4,
        _panelWidth / 2 - _acceptLeftMargin - 2, AcceptRowHeight - 8);

    Rect DismissRect()
    {
        var x = _panelWidth / 2 + 2;
        return new Rect(x, BorderInset + ViewportHeight + 4,
            _panelWidth - x - 4, AcceptRowHeight - 8);
    }

    int ColumnAt(float localX, float[] widths)
    {
        var x = BorderInset;
        for (var i = 0; i < widths.Length; i++)
        {
            if (localX < x + widths[i])
                return i;
            x += widths[i] + 1;
        }

        return widths.Length - 1;
    }

    // ---- 动画 ----

    void CancelColumnAnimations()
    {
        foreach (var column in _columns)
        {
            column.SnapCts?.Cancel();
            column.SnapCts?.Dispose();
            column.SnapCts = null;
            column.Offset.Stop();
        }
    }

    void CancelColumnAnimation(Column column)
    {
        column.SnapCts?.Cancel();
        column.SnapCts?.Dispose();
        column.SnapCts = null;
        column.Offset.Stop();
    }

    /// <summary>吸附到最近项：decay 飞行到投影点再 167ms 补间到整项；完成后归一化回绕偏移并结算待选值。</summary>
    void SnapColumn(int columnIndex, float initialVelocityPxPerSec)
    {
        if (columnIndex < 0 || columnIndex >= _columns.Count)
            return;

        var column = _columns[columnIndex];
        CancelColumnAnimation(column);
        var cts = new CancellationTokenSource();
        column.SnapCts = cts;
        _ = SnapColumnAsync(columnIndex, column, initialVelocityPxPerSec, cts.Token);
    }

    async Task SnapColumnAsync(int columnIndex, Column column, float velocity, CancellationToken token)
    {
        try
        {
            var start = column.Offset.Value;
            if (_clock is not null && velocity != 0f)
            {
                var projected = start + velocity * 0.25f;
                if (column.NoWrap)
                    projected = Math.Clamp(projected, 0, (column.Values.Length - 1) * ItemHeight);
                await column.Offset.AnimateTo(projected, DecaySpec, cancellationToken: token, initialVelocity: velocity);
            }

            var current = column.Offset.Value;
            var target = (float)Math.Round(current / ItemHeight) * ItemHeight;
            if (column.NoWrap)
                target = Math.Clamp(target, 0, (column.Values.Length - 1) * ItemHeight);
            if (_clock is not null)
                await column.Offset.AnimateTo(target, SnapSpec, cancellationToken: token);
            else
                column.Offset.SnapTo(target);

            token.ThrowIfCancellationRequested();
            NormalizeOffset(column);
            OnColumnSettled(columnIndex);
        }
        catch (OperationCanceledException)
        {
        }
    }

    void StepColumn(int columnIndex, int direction)
    {
        if (columnIndex < 0 || columnIndex >= _columns.Count || direction == 0)
            return;

        var column = _columns[columnIndex];
        var current = column.Offset.Value;
        var snapped = (float)Math.Round(current / ItemHeight) * ItemHeight;
        var target = snapped + direction * ItemHeight;
        if (column.NoWrap)
            target = Math.Clamp(target, 0, (column.Values.Length - 1) * ItemHeight);
        CancelColumnAnimation(column);
        var cts = new CancellationTokenSource();
        column.SnapCts = cts;
        _ = StepColumnAsync(columnIndex, column, target, cts.Token);
    }

    async Task StepColumnAsync(int columnIndex, Column column, float target, CancellationToken token)
    {
        try
        {
            if (_clock is not null)
                await column.Offset.AnimateTo(target, SnapSpec, cancellationToken: token);
            else
                column.Offset.SnapTo(target);

            token.ThrowIfCancellationRequested();
            NormalizeOffset(column);
            OnColumnSettled(columnIndex);
        }
        catch (OperationCanceledException)
        {
        }
    }

    static void NormalizeOffset(Column column)
    {
        if (column.Values.Length == 0 || column.NoWrap)
            return;
        var total = column.Values.Length * ItemHeight;
        var wrapped = column.Offset.Value % total;
        if (wrapped < 0)
            wrapped += total;
        // 已吸附在整项上时归一化无视觉跳变（回绕绘制等价）。
        var snapped = (float)Math.Round(wrapped / ItemHeight) * ItemHeight;
        if (snapped >= total)
            snapped -= total;
        column.Offset.SnapTo(snapped);
    }

    // ---- 指针 ----

    void OnPointerCancelled()
    {
        _dragging = false;
        _pressColumn = -1;
        _pressZone = 0;
        _pressButtonDir = 0;
        _repeatCts?.Cancel();
        _repeatCts?.Dispose();
        _repeatCts = null;
    }

    internal void OnPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0 || _columns.Count == 0)
            return;

        var change = pointerEvent.Changes[0];
        var local = change.Position;
        var widths = ColumnWidths();
        var acceptRowTop = BorderInset + ViewportHeight;

        // 悬停跟踪（列高亮/双钮区底色）统一在事件入口刷新。
        var newHoverColumn = -1;
        var newHoverZone = 0;
        if (local.Y >= acceptRowTop)
        {
            newHoverZone = AcceptRect().Contains(local) ? 1 : DismissRect().Contains(local) ? 2 : 0;
        }
        else if (local.Y >= BorderInset && local.Y < BorderInset + ViewportHeight)
        {
            newHoverColumn = ColumnAt((float)local.X, widths);
        }

        if (newHoverColumn != _hoverColumn || newHoverZone != _hoverZone)
        {
            _hoverColumn = newHoverColumn;
            _hoverZone = newHoverZone;
            InvalidateDraw();
        }

        switch (pointerEvent.Type)
        {
            case PointerEventType.Press:
            {
                if (!_enabled || change.IsConsumed)
                    break;

                if (local.Y >= acceptRowTop)
                {
                    _pressZone = AcceptRect().Contains(local) ? 1 : DismissRect().Contains(local) ? 2 : 0;
                    if (_pressZone != 0)
                    {
                        _dragId = change.Id;
                        change.Consume();
                        InvalidateDraw();
                    }

                    break;
                }

                var col = ColumnAt((float)local.X, widths);
                _focusedColumn = col;
                var colRect = ColumnRect(col, widths);
                var relY = local.Y - colRect.Y;
                var buttonDir = 0;
                if (!_columns[col].NoWrap)
                {
                    if (relY < UpDownButtonHeight)
                        buttonDir = -1;
                    else if (relY >= ViewportHeight - UpDownButtonHeight)
                        buttonDir = 1;
                }

                _pressColumn = col;
                _dragId = change.Id;
                _dragging = true;
                _dragMoved = false;
                _pressY = (float)local.Y;
                _lastY = (float)local.Y;
                _lastSampleY = (float)local.Y;
                _lastSampleTime = change.TimestampNanos;
                _velocityPxPerSec = 0f;
                CancelColumnAnimation(_columns[col]);
                if (buttonDir != 0)
                {
                    // 箭头语义（WinUI LoopingSelector 原生：OnUpButtonClicked→SelectPreviousItem、
                    // OnDownButtonClicked→SelectNextItem）：箭头指向「下一个选中项所在方向」，
                    // 不是滚动方向——顶部▲选上一项、底部▼选下一项。
                    _pressButtonDir = buttonDir;
                    _dragging = false;
                    StepColumn(col, buttonDir);
                    StartRepeat(col, buttonDir);
                }
                else
                {
                    _pressButtonDir = 0;
                }

                change.Consume();
                InvalidateDraw();
                break;
            }

            case PointerEventType.Move:
            {
                if (!_dragging || change.Id != _dragId || _pressColumn < 0)
                    break;

                var y = (float)local.Y;
                var dy = y - _lastY;
                _lastY = y;
                if (Math.Abs(y - _pressY) > 6f)
                    _dragMoved = true;

                var column = _columns[_pressColumn];
                var dragTarget = column.Offset.Value - dy;
                // 不回绕列拖拽硬钳制：偏移不越 [0, (len-1)*40]（否则带内会空出来，如 AM/PM 列拖出界后带内无字）。
                if (column.NoWrap)
                    dragTarget = Math.Clamp(dragTarget, 0, (column.Values.Length - 1) * ItemHeight);
                column.Offset.SnapTo(dragTarget);

                var dt = change.TimestampNanos - _lastSampleTime;
                if (dt > 0)
                {
                    _velocityPxPerSec = -(y - _lastSampleY) / (dt / 1_000_000_000f);
                    _lastSampleY = y;
                    _lastSampleTime = change.TimestampNanos;
                }

                break;
            }

            case PointerEventType.Release:
            {
                StopRepeat();
                if (change.Id != _dragId)
                    break;

                if (_pressZone is 1 or 2)
                {
                    var zone = _pressZone;
                    _pressZone = 0;
                    var still = zone == 1 ? AcceptRect().Contains(local) : DismissRect().Contains(local);
                    InvalidateDraw();
                    if (still && _enabled)
                    {
                        if (zone == 1)
                            Accept();
                        else
                            OnDismissed?.Invoke();
                    }

                    break;
                }

                if (_pressButtonDir != 0)
                {
                    _pressButtonDir = 0;
                    _pressColumn = -1;
                    InvalidateDraw();
                    break;
                }

                if (!_dragging || _pressColumn < 0)
                    break;

                var col = _pressColumn;
                _dragging = false;
                _pressColumn = -1;
                if (_dragMoved)
                {
                    SnapColumn(col, _velocityPxPerSec);
                }
                else
                {
                    // 点击项：吸附到点击处最近项。
                    var column = _columns[col];
                    var centerY = BorderInset + ViewportHeight / 2;
                    var floatIdx = column.Offset.Value / ItemHeight + (local.Y - centerY) / ItemHeight;
                    var target = (float)Math.Round(floatIdx) * ItemHeight;
                    CancelColumnAnimation(column);
                    var cts = new CancellationTokenSource();
                    column.SnapCts = cts;
                    _ = SnapToTargetAsync(col, column, target, cts.Token);
                }

                break;
            }

            case PointerEventType.Scroll:
            {
                if (!_enabled || change.IsConsumed)
                    break;

                var notch = (pointerEvent.KeyboardModifiers & KeyboardModifiers.Shift) != 0
                    ? change.ScrollDelta.X
                    : change.ScrollDelta.Y;
                if (notch == 0 || _hoverColumn < 0)
                    break;

                var steps = (int)Math.Round(-notch);
                if (steps != 0)
                {
                    _focusedColumn = _hoverColumn;
                    StepColumn(_hoverColumn, steps > 0 ? 1 : -1);
                    change.Consume();
                }

                break;
            }

            case PointerEventType.Cancel:
                OnPointerCancelled();
                break;
        }
    }

    async Task SnapToTargetAsync(int columnIndex, Column column, float target, CancellationToken token)
    {
        if (column.NoWrap)
            target = Math.Clamp(target, 0, (column.Values.Length - 1) * ItemHeight);
        try
        {
            if (_clock is not null)
                await column.Offset.AnimateTo(target, SnapSpec, cancellationToken: token);
            else
                column.Offset.SnapTo(target);

            token.ThrowIfCancellationRequested();
            NormalizeOffset(column);
            OnColumnSettled(columnIndex);
        }
        catch (OperationCanceledException)
        {
        }
    }

    void StartRepeat(int columnIndex, int direction)
    {
        StopRepeat();
        var cts = new CancellationTokenSource();
        _repeatCts = cts;
        _ = RepeatLoopAsync(columnIndex, direction, cts.Token);
    }

    void StopRepeat()
    {
        _repeatCts?.Cancel();
        _repeatCts?.Dispose();
        _repeatCts = null;
    }

    async Task RepeatLoopAsync(int columnIndex, int direction, CancellationToken token)
    {
        // RepeatButton 节奏：初按延迟 400ms 后每 80ms 步进一次（时钟推进驱动，手动时钟下同样确定性）。
        try
        {
            await DelayAsync(400, token);
            while (!token.IsCancellationRequested)
            {
                StepColumn(columnIndex, direction);
                await DelayAsync(80, token);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    async Task DelayAsync(int milliseconds, CancellationToken token)
    {
        if (_clock is not null)
        {
            var start = await _clock.WithFrameNanos(t => t, token);
            var target = start + milliseconds * 1_000_000L;
            while (true)
            {
                var now = await _clock.WithFrameNanos(t => t, token);
                if (now >= target)
                    break;
            }
        }
        else
        {
            await Task.Delay(milliseconds, token);
        }
    }

    void Accept()
    {
        if (_isDate)
            OnDateAccepted?.Invoke(ComposePendingDate());
        else
            OnTimeAccepted?.Invoke(ComposePendingTime());
    }

    bool OnKey(KeyEvent keyEvent, KeyEventPass pass)
    {
        if (pass != KeyEventPass.Main || keyEvent.Type != KeyEventType.KeyDown || _columns.Count == 0)
            return false;

        switch (keyEvent.Key)
        {
            case Key.Left:
                _focusedColumn = (_focusedColumn - 1 + _columns.Count) % _columns.Count;
                InvalidateDraw();
                return true;
            case Key.Right:
                _focusedColumn = (_focusedColumn + 1) % _columns.Count;
                InvalidateDraw();
                return true;
            case Key.Up:
                if (_enabled)
                    StepColumn(_focusedColumn, -1);
                return true;
            case Key.Down:
                if (_enabled)
                    StepColumn(_focusedColumn, 1);
                return true;
            case Key.Enter:
            case Key.Space:
                if (_enabled)
                    Accept();
                return true;
            default:
                return false;
        }
    }

    // ---- 测量/绘制 ----

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        var size = constraints.Constrain(new Size(_panelWidth, PanelHeight));
        return scope.Layout(size.Width, size.Height, _ => { });
    }

    protected override void DrawCore(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var widths = ColumnWidths();
        if (_columns.Count == 0 || widths.Length != _columns.Count)
            return;

        var selectorTop = bounds.Y + BorderInset;
        var centerY = selectorTop + ViewportHeight / 2;

        // 打开展开动画（与 ComboBox 同款，纯裁剪式）：元素不位移/不缩放，
        // 裁剪窗以高亮带中心为轴向外生长（起始仅带高、选中项与头本体对齐），播完（p=1）恢复常规绘制。
        if (!_openStarted)
        {
            _openStarted = true;
            _ = _openAnim.AnimateTo(1f, PopupAnimations.EntranceSlideSpec);
        }

        var openP = Math.Clamp(_openAnim.Value, 0f, 1f);
        var expanding = openP < 1f;
        if (expanding)
        {
            var clipHeight = ItemHeight + (bounds.Height - ItemHeight) * openP;
            scope.PushClip(
                new Rect(bounds.X, centerY - clipHeight / 2, bounds.Width, clipHeight),
                CornerRadius.All(UiTheme.ControlCornerRadius));
        }

        // 高亮带（HighlightRect：全宽 Margin 4,2,4,2、高 40、圆角取 presenter CornerRadius=4）。
        var band = new Rect(bounds.X + 4, centerY - ItemHeight / 2, bounds.Width - 8, ItemHeight);
        var bandFill = _enabled ? theme.AccentFillColorDefault : theme.AccentFillColorDisabled;
        scope.Fill(band, CornerRadius.All(UiTheme.ControlCornerRadius), bandFill.WithAlpha(0xAA));

        // 列分隔线（1px，整列高）。
        var splitX = bounds.X + BorderInset;
        for (var i = 0; i < widths.Length; i++)
        {
            splitX += widths[i];
            if (i < widths.Length - 1)
            {
                scope.Fill(
                    new Rect(splitX, selectorTop, 1, ViewportHeight),
                    CornerRadius.Zero,
                    theme.DividerStrokeColorDefault);
                splitX += 1;
            }
        }

        // 列项：选中项（距中心最近）白字压在高亮带上，其余主色字；回绕绘制、列内裁剪。
        var textColor = _enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled;
        var selectedColor = _enabled ? theme.TextOnAccentFillColorPrimary : theme.TextFillColorDisabled;
        for (var c = 0; c < _columns.Count; c++)
        {
            var column = _columns[c];
            if (column.Values.Length == 0)
                continue;

            var rect = ColumnRect(c, widths);
            rect = new Rect(bounds.X + rect.X, selectorTop, rect.Width, ViewportHeight);
            scope.PushClip(rect, CornerRadius.Zero);
            try
            {
                var centerFloat = column.Offset.Value / ItemHeight;
                var startIdx = (int)Math.Floor(centerFloat) - 4;
                for (var raw = startIdx; raw <= startIdx + 9; raw++)
                {
                    // 元素恒在最终位置（不压缩/不位移），展开只靠上面的裁剪窗生长揭示。
                    var itemCenterY = centerY + (raw * ItemHeight - column.Offset.Value);
                    if (itemCenterY < selectorTop - ItemHeight || itemCenterY > selectorTop + ViewportHeight + ItemHeight)
                        continue;

                    // 不回绕列（AM/PM）：只画真实项 0..len-1，区间外空白（不重复 AM/PM）。
                    if (column.NoWrap && (raw < 0 || raw >= column.Values.Length))
                        continue;
                    var wrapped = raw % column.Values.Length;
                    if (wrapped < 0)
                        wrapped += column.Values.Length;
                    var layout = _measurer.Measure(
                        new AnnotatedString(column.Texts[wrapped]), _style,
                        double.PositiveInfinity, LayoutDirection.Ltr).Layout;
                    var isSelected = wrapped == column.SelectedIndex;
                    scope.Text(
                        layout,
                        new Point(
                            rect.X + (rect.Width - layout.Size.Width) / 2,
                            itemCenterY - layout.Size.Height / 2),
                        isSelected ? selectedColor : textColor);
                }
            }
            finally
            {
                scope.Pop();
            }
        }

        // 焦点环（聚焦列）：仅键盘聚焦时画（指针点击落焦不画——WinUI 焦点视觉只随键盘导航出现，
        // 否则点击列后整列黑框常驻，实测误报）。
        if (_focusable.IsKeyboardFocused && _enabled && _focusedColumn >= 0 && _focusedColumn < _columns.Count)
        {
            var rect = ColumnRect(_focusedColumn, widths);
            rect = new Rect(bounds.X + rect.X, selectorTop, rect.Width, ViewportHeight);
            var inset = rect.Inflate(Thickness.All(-2));
            scope.Stroke(inset, CornerRadius.All(Math.Max(0, UiTheme.ControlCornerRadius - 2)), theme.FocusStrokeColorOuter, 1);
        }

        // 上/下 RepeatButton（悬停列浮现，高 34；按下字形缩放 0.875）。不回绕列（AM/PM）无箭头钮。
        var buttonColumn = _pressButtonDir != 0 ? _pressColumn : _hoverColumn;
        if (_enabled && buttonColumn >= 0 && buttonColumn < _columns.Count && !_columns[buttonColumn].NoWrap)
        {
            var rect = ColumnRect(buttonColumn, widths);
            rect = new Rect(bounds.X + rect.X, selectorTop, rect.Width, ViewportHeight);
            DrawUpDownButton(scope, rect, isUp: true, pressed: _pressButtonDir == -1, theme);
            DrawUpDownButton(scope, rect, isUp: false, pressed: _pressButtonDir == 1, theme);
        }

        // Accept/Dismiss 双钮行（顶分隔线 + 两钮）。
        var acceptTop = bounds.Y + BorderInset + ViewportHeight;
        scope.Fill(new Rect(bounds.X, acceptTop, bounds.Width, 1), CornerRadius.Zero, theme.DividerStrokeColorDefault);
        DrawAcceptButton(scope, theme, AcceptRect(), IconGlyphs.Accept16, zone: 1);
        DrawAcceptButton(scope, theme, DismissRect(), IconGlyphs.Cancel16, zone: 2);

        if (expanding)
            scope.Pop();
    }

    void DrawUpDownButton(DrawScope scope, Rect columnRect, bool isUp, bool pressed, UiTheme theme)
    {
        var zone = isUp
            ? new Rect(columnRect.X, columnRect.Y, columnRect.Width, UpDownButtonHeight)
            : new Rect(columnRect.X, columnRect.Bottom - UpDownButtonHeight, columnRect.Width, UpDownButtonHeight);
        var glyphColor = !_enabled ? theme.TextFillColorDisabled
            : pressed ? theme.TextFillColorPrimary
            : theme.TextFillColorSecondary;
        var center = new Point(zone.X + zone.Width / 2, zone.Y + zone.Height / 2);
        if (pressed)
        {
            scope.PushTransform(Matrix3x2.CreateScale(0.875f, 0.875f, new Vector2((float)center.X, (float)center.Y)));
            try
            {
                scope.FillGlyph(isUp ? IconGlyphs.ChevronUp8 : IconGlyphs.ChevronDown8, center, glyphColor);
            }
            finally
            {
                scope.Pop();
            }
        }
        else
        {
            scope.FillGlyph(isUp ? IconGlyphs.ChevronUp8 : IconGlyphs.ChevronDown8, center, glyphColor);
        }
    }

    void DrawAcceptButton(DrawScope scope, UiTheme theme, Rect rect, PathNode[] glyph, int zone)
    {
        var hovered = _enabled && _hoverZone == zone;
        var pressed = _enabled && _pressZone == zone;
        // 双钮坐标在节点本地空间，绘制空间是根坐标：平移节点原点。
        var root = scope.SpaceBounds;
        var drawRect = new Rect(root.X + rect.X, root.Y + rect.Y, rect.Width, rect.Height);
        if (hovered || pressed)
        {
            scope.Fill(drawRect, CornerRadius.All(UiTheme.ControlCornerRadius),
                pressed ? theme.SubtleFillColorTertiary : theme.SubtleFillColorSecondary);
        }

        scope.Stroke(drawRect, CornerRadius.All(UiTheme.ControlCornerRadius), theme.ControlStrokeColorDefault, 1);
        var center = new Point(drawRect.X + drawRect.Width / 2, drawRect.Y + drawRect.Height / 2);
        scope.FillGlyph(
            glyph, center,
            _enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled);
    }
}
