using System;
using System.Globalization;

namespace Reactor.Core;

/// <summary>
/// 时间步进面板节点（对应 WinUI <c>TimePicker</c> 的展开面板）：
/// 时、分两列，每列上下箭头（▴/▾）与当前值显示；分钟按 <see cref="MinuteStep"/>
/// 对齐（步进时取整到步长倍数），小时 0..23、分钟 0..59 回绕。
/// 值受控：步进经 <see cref="OnValueChange"/> 上报（调用方回写 <see cref="Value"/>，
/// 通常同时关闭浮层）；每列独立可聚焦，↑/↓ 按当前列步进，←/→ 在列间移动焦点，
/// Space/Enter 确认当前值。
/// </summary>
public sealed class TimePickerPanelNode : Node
{
    private const double ColumnWidth = 64;
    private const double ColumnGap = 12;
    private const double ArrowHeight = 24;
    private const double ValueHeight = 36;
    private const double Padding = 12;

    private readonly TextMeasurer _measurer;
    private readonly TimeColumnNode _hourColumn;
    private readonly TimeColumnNode _minuteColumn;

    private TimeOnly _value;
    private int _minuteStep = 1;
    private bool _enabled = true;

    public TimePickerPanelNode(
        ITextShaper shaper,
        TimeOnly value,
        Action<TimeOnly>? onValueChange = null,
        int minuteStep = 1,
        bool enabled = true,
        TextStyle style = default)
        : base(NodeKind.Custom)
    {
        ArgumentNullException.ThrowIfNull(shaper);
        if (minuteStep <= 0 || 60 % minuteStep != 0)
            throw new ArgumentOutOfRangeException(nameof(minuteStep), "MinuteStep 必须为正且能整除 60。");

        _measurer = new TextMeasurer(shaper);
        _minuteStep = minuteStep;
        _enabled = enabled;
        OnValueChange = onValueChange;
        Style = style.Equals(default(TextStyle)) ? TextStyle.Default : style;
        _value = Snap(value);

        _hourColumn = new TimeColumnNode(this, isHour: true);
        _minuteColumn = new TimeColumnNode(this, isHour: false);
        Add(_hourColumn);
        Add(_minuteColumn);
        RefreshColumnSemantics();
    }

    /// <summary>当前值（受控：赋值时分钟按步长对齐）。</summary>
    public TimeOnly Value
    {
        get => _value;
        set
        {
            var snapped = Snap(value);
            if (_value == snapped)
                return;
            _value = snapped;
            RefreshColumnSemantics();
            InvalidateMeasure();
            InvalidateDraw();
        }
    }

    /// <summary>分钟步长（必须为正且整除 60）。</summary>
    public int MinuteStep
    {
        get => _minuteStep;
        set
        {
            if (value <= 0 || 60 % value != 0)
                throw new ArgumentOutOfRangeException(nameof(value), "MinuteStep 必须为正且能整除 60。");
            if (_minuteStep == value)
                return;
            _minuteStep = value;
            _value = Snap(_value);
            RefreshColumnSemantics();
            InvalidateMeasure();
            InvalidateDraw();
        }
    }

    /// <summary>值变化回调（步进/确认时触发；调用方据此更新 <see cref="Value"/> 并通常关闭浮层）。</summary>
    public Action<TimeOnly>? OnValueChange { get; set; }

    /// <summary>是否可操作（禁用时不响应箭头与键盘）。</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;
            _enabled = value;
            _hourColumn.Enabled = value;
            _minuteColumn.Enabled = value;
            InvalidateDraw();
        }
    }

    /// <summary>文本样式。</summary>
    public TextStyle Style { get; set; }

    /// <summary>宿主测量器（列子节点共用）。</summary>
    internal TextMeasurer Measurer => _measurer;

    /// <summary>两列语义同步（构造/值/步长变化时调用，不依赖量测时机）。</summary>
    void RefreshColumnSemantics()
    {
        _hourColumn.RefreshSemanticsPublic();
        _minuteColumn.RefreshSemanticsPublic();
    }

    /// <summary>分钟对齐到步长倍数（向下取整）。</summary>
    TimeOnly Snap(TimeOnly value)
    {
        var minute = value.Minute / _minuteStep * _minuteStep;
        return new TimeOnly(value.Hour, minute);
    }

    /// <summary>按列步进：小时列 ±1 小时回绕 0..23；分钟列 ±MinuteStep 回绕 0..59 并进位小时。</summary>
    internal void StepBy(bool isHour, int direction)
    {
        if (!_enabled)
            return;

        TimeOnly next;
        if (isHour)
        {
            var hour = (int)((_value.Hour + direction) % 24);
            if (hour < 0)
                hour += 24;
            next = new TimeOnly(hour, _value.Minute);
        }
        else
        {
            var totalMinutes = _value.Hour * 60 + _value.Minute + direction * _minuteStep;
            totalMinutes %= 24 * 60;
            if (totalMinutes < 0)
                totalMinutes += 24 * 60;
            next = new TimeOnly(totalMinutes / 60, totalMinutes % 60);
        }

        if (next == _value)
            return;

        OnValueChange?.Invoke(next);
    }

    /// <summary>确认当前值（Space/Enter）：直接上报当前值。</summary>
    internal void Confirm()
    {
        if (!_enabled)
            return;
        OnValueChange?.Invoke(_value);
    }

    /// <summary>面板宽度（两列 + 间距 + 边距）。</summary>
    internal static double PanelWidth => Padding * 2 + ColumnWidth * 2 + ColumnGap;

    /// <summary>面板高度（箭头 + 数值 + 箭头 + 边距）。</summary>
    internal static double PanelHeight => Padding * 2 + ArrowHeight * 2 + ValueHeight;

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        var hourPlaceable = scope.Measure(_hourColumn, Constraints.Tight(ColumnWidth, PanelHeight - Padding * 2));
        var minutePlaceable = scope.Measure(_minuteColumn, Constraints.Tight(ColumnWidth, PanelHeight - Padding * 2));

        var size = constraints.Constrain(new Size(PanelWidth, PanelHeight));
        return scope.Layout(size.Width, size.Height, s =>
        {
            s.Place(hourPlaceable, Padding, Padding);
            s.Place(minutePlaceable, Padding + ColumnWidth + ColumnGap, Padding);
        });
    }

    /// <summary>单列步进子节点：上下箭头 + 当前值，下：悬停/按下反馈与聚焦描边。</summary>
    internal sealed class TimeColumnNode : Node
    {
        private readonly TimePickerPanelNode _owner;
        private readonly bool _isHour;
        private readonly Focusable _focusable = new();
        private readonly Semantics _semantics = new();
        private bool _enabled = true;

        private ITextLayout? _valueLayout;
        private ITextLayout? _upLayout;
        private ITextLayout? _downLayout;

        private int _hoverPart = -1; // -1 无、0 上箭头、1 数值区、2 下箭头
        private int _pressedPart = -1;

        internal TimeColumnNode(TimePickerPanelNode owner, bool isHour)
            : base(NodeKind.Custom)
        {
            _owner = owner;
            _isHour = isHour;
            _enabled = owner._enabled;

            _semantics.Role = SemanticsRole.Slider;
            _focusable.FocusStateChanged += _ => InvalidateDraw();

            Modifiers.AddPinned(_focusable);
            Modifiers.AddPinned(new ColumnPointerNode(this));
            Modifiers.AddPinned(new ColumnKeyNode(this));
            Modifiers.AddPinned(_semantics);
        }

        internal Focusable Focusable => _focusable;

        internal bool Enabled
        {
            get => _enabled;
            set
            {
                if (_enabled == value)
                    return;
                _enabled = value;
                _semantics.Configuration.Set(SemanticsProperties.Enabled, value);
                InvalidateDraw();
            }
        }

        /// <summary>按横/纵位置判定区域：0 上箭头、1 数值区、2 下箭头。</summary>
        static int PartAt(Point pos, Size size)
        {
            if (pos.X < 0 || pos.X > size.Width || pos.Y < 0 || pos.Y > size.Height)
                return -1;

            if (pos.Y < ArrowHeight)
                return 0;
            if (pos.Y >= ArrowHeight + ValueHeight)
                return 2;
            return 1;
        }

        int CurrentValue => _isHour ? _owner._value.Hour : _owner._value.Minute;

        void RefreshSemantics()
        {
            var range = _isHour
                ? new ProgressBarRangeInfo(_owner._value.Hour, 0, 23)
                : new ProgressBarRangeInfo(_owner._value.Minute, 0, 59, SmallStep: _owner._minuteStep);
            _semantics.ProgressBarRangeInfo = range;
            _semantics.SetProgress = _enabled ? SetProgressFromSemantics : null;
        }

        internal void RefreshSemanticsPublic() => RefreshSemantics();

        bool SetProgressFromSemantics(float target)
        {
            if (!_enabled)
                return false;

            var clamped = Math.Clamp(target, rangeMin, rangeMax);
            var snapped = _isHour
                ? (int)Math.Round(clamped)
                : (int)Math.Round(clamped / _owner._minuteStep) * _owner._minuteStep;
            snapped = Math.Clamp(snapped, rangeMin, rangeMax);
            if (snapped == CurrentValue)
                return false;

            _owner.StepBy(_isHour, snapped > CurrentValue ? 1 : -1);
            // 单次步进不够时循环补足（SetProgress 语义要求一次落到目标值）。
            var guard = 0;
            while (CurrentValue != snapped && guard++ < 100)
                _owner.StepBy(_isHour, snapped > CurrentValue ? 1 : -1);

            return true;
        }

        int rangeMin => 0;
        int rangeMax => _isHour ? 23 : 59;

        protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
        {
            RefreshSemantics();

            var valueText = _isHour
                ? _owner._value.Hour.ToString("00", CultureInfo.InvariantCulture)
                : _owner._value.Minute.ToString("00", CultureInfo.InvariantCulture);
            _valueLayout = _owner._measurer.Measure(
                new AnnotatedString(valueText), _owner.Style, double.PositiveInfinity, scope.LayoutDirection).Layout;
            _upLayout = _owner._measurer.Measure(
                new AnnotatedString("▴"), _owner.Style, double.PositiveInfinity, scope.LayoutDirection).Layout;
            _downLayout = _owner._measurer.Measure(
                new AnnotatedString("▾"), _owner.Style, double.PositiveInfinity, scope.LayoutDirection).Layout;

            var size = constraints.Constrain(new Size(ColumnWidth, ArrowHeight * 2 + ValueHeight));
            return scope.Layout(size.Width, size.Height, _ => { });
        }

        protected override void DrawCore(DrawScope scope)
        {
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;

            DrawPart(scope, theme, bounds, 0, _upLayout);
            DrawPart(scope, theme, bounds, 1, _valueLayout);
            DrawPart(scope, theme, bounds, 2, _downLayout);

            if (_focusable.IsFocused)
            {
                // WinUI 焦点视觉：外圈 FocusStrokeColorOuter + 内圈 FocusStrokeColorInner。
                scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(UiTheme.ControlCornerRadius + 1), theme.FocusStrokeColorOuter, 1);
                scope.Stroke(bounds, CornerRadius.All(UiTheme.ControlCornerRadius), theme.FocusStrokeColorInner, 1);
            }
        }

        void DrawPart(DrawScope scope, UiTheme theme, Rect bounds, int part, ITextLayout? glyph)
        {
            var top = part switch
            {
                0 => bounds.Y,
                1 => bounds.Y + ArrowHeight,
                _ => bounds.Y + ArrowHeight + ValueHeight,
            };
            var height = part == 1 ? ValueHeight : ArrowHeight;
            var rect = new Rect(bounds.X, top, bounds.Width, height);

            if (_enabled && _pressedPart == part)
                scope.Fill(rect, CornerRadius.All(UiTheme.ControlCornerRadius), theme.SubtleFillColorTertiary);
            else if (_enabled && _hoverPart == part)
                scope.Fill(rect, CornerRadius.All(UiTheme.ControlCornerRadius), theme.SubtleFillColorSecondary);

            if (glyph is null)
                return;

            var origin = new Point(
                rect.X + (rect.Width - glyph.Size.Width) / 2,
                rect.Y + (rect.Height - glyph.Size.Height) / 2);
            scope.Text(
                glyph,
                origin,
                _enabled ? theme.TextColorFor(_owner.Style) : theme.TextFillColorDisabled);
        }

        internal void SetHoverPart(int part)
        {
            if (_hoverPart == part)
                return;
            _hoverPart = part;
            InvalidateDraw();
        }

        internal void SetPressedPart(int part)
        {
            if (_pressedPart == part)
                return;
            _pressedPart = part;
            InvalidateDraw();
        }

        /// <summary>列内指针拦截：箭头区按下/抬起步进，数值区点击仅聚焦。</summary>
        private sealed class ColumnPointerNode(TimeColumnNode owner) : PointerInputModifierNode
        {
            private int _pressed = -1;
            private long _trackedId;
            private bool _fired;

            public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size)
            {
                if (!owner._enabled || pass != PointerEventPass.Initial || pointerEvent.Changes.Count == 0)
                    return;

                var change = pointerEvent.Changes[0];
                var part = PartAt(change.Position, size);

                switch (pointerEvent.Type)
                {
                    case PointerEventType.Enter:
                    case PointerEventType.Move:
                        owner.SetHoverPart(part);
                        break;

                    case PointerEventType.Exit:
                        owner.SetHoverPart(-1);
                        break;

                    case PointerEventType.Press:
                        if (part < 0 || change.IsConsumed)
                            break;

                        owner._focusable.RequestFocus();
                        _pressed = part;
                        _trackedId = change.Id;
                        _fired = false;
                        owner.SetPressedPart(part);
                        change.Consume();
                        break;

                    case PointerEventType.Release:
                        if (_pressed < 0 || change.Id != _trackedId || _fired)
                            break;

                        _fired = true;
                        owner.SetPressedPart(-1);
                        if (part == _pressed)
                        {
                            if (_pressed == 0)
                                owner._owner.StepBy(owner._isHour, +1);
                            else if (_pressed == 2)
                                owner._owner.StepBy(owner._isHour, -1);
                        }

                        _pressed = -1;
                        break;

                    case PointerEventType.Cancel:
                        _pressed = -1;
                        owner.SetPressedPart(-1);
                        break;
                }
            }

            public override void OnCancelPointerInput()
            {
                _pressed = -1;
                owner.SetPressedPart(-1);
            }
        }

        /// <summary>列键盘节点：↑/↓ 按当前列步进，←/→ 在列间移动，Space/Enter 确认。</summary>
        private sealed class ColumnKeyNode(TimeColumnNode owner) : KeyInputModifierNode
        {
            public override bool OnKeyEvent(KeyEvent keyEvent, KeyEventPass pass)
            {
                if (!owner._enabled ||
                    pass != KeyEventPass.Main ||
                    keyEvent.Type != KeyEventType.KeyDown)
                {
                    return false;
                }

                switch (keyEvent.Key)
                {
                    case Key.Up:
                        owner._owner.StepBy(owner._isHour, +1);
                        return true;
                    case Key.Down:
                        owner._owner.StepBy(owner._isHour, -1);
                        return true;
                    case Key.Left:
                    case Key.Right:
                        // 列间移动交给默认焦点搜索（相邻列几何相邻）。
                        return false;
                    case Key.Space:
                    case Key.Enter:
                        owner._owner.Confirm();
                        return true;
                    default:
                        return false;
                }
            }
        }
    }
}

/// <summary>
/// 时间选择器节点（对应 WinUI <c>TimePicker</c> 的只读选择形）：
/// 子节点约定为 [选择头锚点, 可选 PopupNode 步进面板]；本体只占选择头尺寸，
/// 面板浮层从选择头下方溢出展开；打开沿聚焦小时列。
/// 外点/Escape 关闭由 PopupNode 既有机制负责并经其 OnDismissRequest 上报。
/// </summary>
public sealed class TimePickerNode : Node
{
    private bool _wasOpen;

    public TimePickerNode()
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
                FocusFirstColumn(menu);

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

    static void FocusFirstColumn(Node subtree)
    {
        foreach (var child in subtree.Children)
        {
            if (child is TimePickerPanelNode.TimeColumnNode column)
            {
                column.Focusable.RequestFocus();
                return;
            }

            FocusFirstColumn(child);
        }
    }
}
