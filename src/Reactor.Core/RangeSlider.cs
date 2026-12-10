using System;

namespace Reactor.Core;

/// <summary>
/// 双端滑杆节点（对应 WinUI3 <c>Slider</c> 的双拇指形，样式按 WinUI 资源：轨道高 4、拇指直径 20）：区间两端
///（<see cref="StartValue"/> ≤ <see cref="EndValue"/>）由外部持有，变化经
/// <see cref="OnValueChange"/> 回写（(start, end) 元组）；按下即按落点就近选中拇指并拖动，
/// 拖拽不得越过另一拇指（停在其处），<see cref="Steps"/> 大于 0 时吸附等分档位，
/// 松手触发 <see cref="OnValueChangeFinished"/>；每拇指独立可聚焦，方向键/Page/Home/End
/// 步进当前拇指（到界消费但不再触发回调）。语义上每拇指一份 RangeInfo 与 SetProgress
///（起始拇指范围 (Min..End)、结束拇指范围 (Start..Max)），同 Compose 的双拇指拆分；
/// 两拇指各自为一个内部子节点（同一节点的两份语义配置会在语义树构建时键冲突）。
/// </summary>
public sealed class RangeSliderNode : Node
{
    private const double ThumbDiameter = 20;
    private const double TrackHeight = 4;

    private readonly RangeThumbNode _startThumb;
    private readonly RangeThumbNode _endThumb;

    private float _start;
    private float _end;
    private float _min;
    private float _max = 1f;
    private int _steps;
    private bool _enabled = true;
    private int _pressedThumb = -1; // -1 无、0 起始拇指、1 结束拇指（绘制内点按下色）

    public RangeSliderNode(
        float startValue = 0f,
        float endValue = 1f,
        Action<float, float>? onValueChange = null,
        float min = 0f,
        float max = 1f,
        int steps = 0,
        Action? onValueChangeFinished = null,
        bool enabled = true)
        : base(NodeKind.Custom)
    {
        if (steps < 0)
            throw new ArgumentOutOfRangeException(nameof(steps), "Steps 不能为负。");

        if (max <= min)
            throw new ArgumentOutOfRangeException(nameof(max), "Max 必须大于 Min。");

        _min = min;
        _max = max;
        _steps = steps;
        _enabled = enabled;
        OnValueChange = onValueChange;
        OnValueChangeFinished = onValueChangeFinished;

        var resolvedStart = SliderNode.ResolveValue(startValue, min, max, steps);
        var resolvedEnd = SliderNode.ResolveValue(endValue, min, max, steps);
        if (resolvedStart > resolvedEnd)
            (resolvedStart, resolvedEnd) = (resolvedEnd, resolvedStart);

        _start = resolvedStart;
        _end = resolvedEnd;

        _startThumb = new RangeThumbNode(this, isEnd: false);
        _endThumb = new RangeThumbNode(this, isEnd: true);
        RefreshRangeInfos();

        Modifiers.AddPinned(new RangeSliderPointerNode(this));
        Add(_startThumb);
        Add(_endThumb);
    }

    /// <summary>区间起始值（受控：赋值时钳到 [Min, End] 并吸附档位）。</summary>
    public float StartValue
    {
        get => _start;
        set
        {
            var resolved = ClampToRange(SliderNode.ResolveValue(value, _min, _max, _steps), _min, _end);
            if (_start == resolved)
                return;

            _start = resolved;
            RefreshRangeInfos();
            InvalidateDraw();
        }
    }

    /// <summary>区间结束值（受控：赋值时钳到 [Start, Max] 并吸附档位）。</summary>
    public float EndValue
    {
        get => _end;
        set
        {
            var resolved = ClampToRange(SliderNode.ResolveValue(value, _min, _max, _steps), _start, _max);
            if (_end == resolved)
                return;

            _end = resolved;
            RefreshRangeInfos();
            InvalidateDraw();
        }
    }

    /// <summary>最小值（默认 0；须小于 <see cref="Max"/>）。</summary>
    public float Min
    {
        get => _min;
        set
        {
            if (value >= _max)
                throw new ArgumentOutOfRangeException(nameof(value), "Min 必须小于 Max。");

            if (_min == value)
                return;

            _min = value;
            Renormalize();
        }
    }

    /// <summary>最大值（默认 1；须大于 <see cref="Min"/>）。</summary>
    public float Max
    {
        get => _max;
        set
        {
            if (value <= _min)
                throw new ArgumentOutOfRangeException(nameof(value), "Max 必须大于 Min。");

            if (_max == value)
                return;

            _max = value;
            Renormalize();
        }
    }

    /// <summary>内部离散档位数（0=连续）。</summary>
    public int Steps
    {
        get => _steps;
        set
        {
            if (value < 0)
                throw new ArgumentOutOfRangeException(nameof(value), "Steps 不能为负。");

            if (_steps == value)
                return;

            _steps = value;
            Renormalize();
        }
    }

    /// <summary>区间变化回调（参数为期望的 (start, end)；调用方据此更新两端值）。</summary>
    public Action<float, float>? OnValueChange { get; set; }

    /// <summary>拖动结束/步进后的完成回调。</summary>
    public Action? OnValueChangeFinished { get; set; }

    /// <summary>是否可操作（禁用时不响应指针/键盘、双 SetProgress 摘除、整体灰显）。</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;

            _enabled = value;
            _startThumb.Semantics.SetProgress = value ? v => ReportThumb(false, v, fireFinished: true) : null;
            _endThumb.Semantics.SetProgress = value ? v => ReportThumb(true, v, fireFinished: true) : null;
            if (value)
            {
                _startThumb.Semantics.Configuration.Remove(SemanticsProperties.Enabled);
                _endThumb.Semantics.Configuration.Remove(SemanticsProperties.Enabled);
            }
            else
            {
                _startThumb.Semantics.Configuration.Set(SemanticsProperties.Enabled, false);
                _endThumb.Semantics.Configuration.Set(SemanticsProperties.Enabled, false);
            }

            InvalidateDraw();
        }
    }

    internal float SmallStep => _steps > 0 ? Range / (_steps + 1) : Range / 100f;

    internal float LargeStep => Range / 10f;

    float Range => _max - _min;

    static float ClampToRange(float value, float lo, float hi) => Math.Clamp(value, lo, hi);

    void Renormalize()
    {
        _start = ClampToRange(SliderNode.ResolveValue(_start, _min, _max, _steps), _min, _end);
        _end = ClampToRange(SliderNode.ResolveValue(_end, _min, _max, _steps), _start, _max);
        RefreshRangeInfos();
        InvalidateDraw();
    }

    void RefreshRangeInfos()
    {
        _startThumb.Semantics.ProgressBarRangeInfo = new ProgressBarRangeInfo(_start, _min, _end, _steps);
        _endThumb.Semantics.ProgressBarRangeInfo = new ProgressBarRangeInfo(_end, _start, _max, _steps);
    }

    /// <summary>上报一端拇指的期望值（钳到不越另一端并吸附）；无变化不触发任何回调。</summary>
    internal bool ReportThumb(bool isEnd, float target, bool fireFinished)
    {
        var resolved = SliderNode.ResolveValue(target, _min, _max, _steps);
        float newStart = _start;
        float newEnd = _end;
        if (isEnd)
            newEnd = ClampToRange(resolved, _start, _max);
        else
            newStart = ClampToRange(resolved, _min, _end);

        if (newStart == _start && newEnd == _end)
            return false;

        OnValueChange?.Invoke(newStart, newEnd);
        if (fireFinished)
            OnValueChangeFinished?.Invoke();

        return true;
    }

    /// <summary>把指针横坐标换算成区间内分数值（轨道两端内缩半个拇指直径）。</summary>
    internal float ValueFromPosition(double x, double spaceLeft, double spaceWidth)
    {
        var trackLeft = spaceLeft + ThumbDiameter / 2;
        var trackLength = Math.Max(0, spaceWidth - ThumbDiameter);
        var fraction = trackLength <= 0 ? 0 : Math.Clamp((x - trackLeft) / trackLength, 0, 1);
        return (float)(_min + Range * fraction);
    }

    /// <summary>把值换算成拇指中心横坐标（落点就近选拇指用）。</summary>
    internal double ThumbCenterX(float value, double spaceLeft, double spaceWidth)
    {
        var trackLeft = spaceLeft + ThumbDiameter / 2;
        var trackLength = Math.Max(0, spaceWidth - ThumbDiameter);
        var fraction = Range > 0 ? (value - _min) / Range : 0;
        return trackLeft + trackLength * fraction;
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        var childConstraints = Constraints.Tight(ThumbDiameter, ThumbDiameter);
        var startPlaceable = scope.Measure(_startThumb, childConstraints);
        var endPlaceable = scope.Measure(_endThumb, childConstraints);

        var size = constraints.Constrain(new Size(200, 24));
        return scope.Layout(size.Width, size.Height, s =>
        {
            // 拇指子节点只为语义/焦点定位，放置在其拇指中心处（小且透明，不绘制）。
            s.Place(startPlaceable, ThumbCenterX(_start, 0, size.Width) - ThumbDiameter / 2, (size.Height - ThumbDiameter) / 2);
            s.Place(endPlaceable, ThumbCenterX(_end, 0, size.Width) - ThumbDiameter / 2, (size.Height - ThumbDiameter) / 2);
        });
    }

    protected override void DrawCore(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var centerY = bounds.Y + bounds.Height / 2;
        var trackLeft = bounds.X + ThumbDiameter / 2;
        var trackRight = bounds.Right - ThumbDiameter / 2;
        var trackTop = centerY - TrackHeight / 2;
        var trackRadius = CornerRadius.All(TrackHeight / 2);

        var trackOff = _enabled ? theme.ControlStrongFillColorDefault : theme.ControlStrongFillColorDisabled;
        var trackOn = _enabled ? theme.AccentFillColorDefault : theme.AccentFillColorDisabled;
        scope.Fill(
            new Rect(trackLeft, trackTop, Math.Max(0, trackRight - trackLeft), TrackHeight),
            trackRadius,
            trackOff);

        var startX = ThumbCenterX(_start, bounds.X, bounds.Width);
        var endX = ThumbCenterX(_end, bounds.X, bounds.Width);
        if (endX > startX)
        {
            scope.Fill(
                new Rect(startX, trackTop, endX - startX, TrackHeight),
                trackRadius,
                trackOn);
        }

        if (_steps > 0)
        {
            // 轨道外刻度竖条（同 Slider）。
            var tickColor = _enabled ? theme.ControlStrongFillColorDefault : theme.ControlStrongFillColorDisabled;
            for (var i = 1; i <= _steps; i++)
            {
                var tickFraction = (double)i / (_steps + 1);
                var tickX = trackLeft + (trackRight - trackLeft) * tickFraction;
                scope.Fill(
                    new Rect(tickX - 0.5, trackTop + TrackHeight + 1, 1, 4),
                    CornerRadius.Zero,
                    tickColor);
            }
        }

        DrawThumb(scope, theme, startX, centerY, _startThumb.Focusable.IsFocused, pressed: _pressedThumb == 0);
        DrawThumb(scope, theme, endX, centerY, _endThumb.Focusable.IsFocused, pressed: _pressedThumb == 1);
    }

    void DrawThumb(DrawScope scope, UiTheme theme, double centerX, double centerY, bool focused, bool pressed)
    {
        var thumbRect = new Rect(
            centerX - ThumbDiameter / 2,
            centerY - ThumbDiameter / 2,
            ThumbDiameter,
            ThumbDiameter);
        var radius = CornerRadius.All(ThumbDiameter / 2);
        // 外圈 ControlSolidFill + 内圈 8px Accent 点（同 Slider 双层拇指）。
        scope.Fill(thumbRect, radius, _enabled ? theme.ControlSolidFillColorDefault : theme.ControlStrongFillColorDisabled);
        var dotColor = !_enabled ? theme.AccentFillColorDisabled
            : pressed ? theme.AccentFillColorTertiary
            : theme.AccentFillColorDefault;
        scope.Fill(new Rect(centerX - 4, centerY - 4, 8, 8), CornerRadius.All(4), dotColor);
        if (focused)
        {
            // WinUI 焦点视觉：外圈 FocusStrokeColorOuter + 内圈 FocusStrokeColorInner。
            scope.Stroke(
                thumbRect.Inflate(Thickness.All(1)),
                CornerRadius.All(ThumbDiameter / 2 + 1),
                theme.FocusStrokeColorOuter,
                1);
            scope.Stroke(thumbRect, radius, theme.FocusStrokeColorInner, 1);
        }
        else
        {
            scope.Stroke(thumbRect, radius, theme.ControlStrokeColorDefault, 1);
        }
    }

    /// <summary>指针节点：按下按像素距离就近选拇指并跳到该值，移动拖动该拇指，松手触发完成回调。</summary>
    private sealed class RangeSliderPointerNode(RangeSliderNode owner) : PointerInputModifierNode
    {
        private bool _dragging;
        private bool _activeIsEnd;
        private long _trackedId;

        public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size)
        {
            if (!owner.Enabled || pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0)
                return;

            var change = pointerEvent.Changes[0];
            switch (pointerEvent.Type)
            {
                case PointerEventType.Press:
                {
                    if (change.IsConsumed)
                        break;

                    var x = change.Position.X;
                    var startX = owner.ThumbCenterX(owner.StartValue, 0, size.Width);
                    var endX = owner.ThumbCenterX(owner.EndValue, 0, size.Width);
                    _activeIsEnd = Math.Abs(x - endX) < Math.Abs(x - startX);
                    _dragging = true;
                    owner._pressedThumb = _activeIsEnd ? 1 : 0;
                    owner.InvalidateDraw();
                    _trackedId = change.Id;

                    if (_activeIsEnd)
                        owner._endThumb.Focusable.RequestFocus();
                    else
                        owner._startThumb.Focusable.RequestFocus();

                    owner.ReportThumb(_activeIsEnd, owner.ValueFromPosition(x, 0, size.Width), fireFinished: false);
                    change.Consume();
                    break;
                }

                case PointerEventType.Move:
                {
                    if (!_dragging || change.Id != _trackedId)
                        break;

                    owner.ReportThumb(_activeIsEnd, owner.ValueFromPosition(change.Position.X, 0, size.Width), fireFinished: false);
                    change.Consume();
                    break;
                }

                case PointerEventType.Release:
                {
                    if (!_dragging || change.Id != _trackedId)
                        break;

                    _dragging = false;
                    owner._pressedThumb = -1;
                    owner.InvalidateDraw();
                    owner.OnValueChangeFinished?.Invoke();
                    change.Consume();
                    break;
                }

                case PointerEventType.Cancel:
                    _dragging = false;
                    owner._pressedThumb = -1;
                    owner.InvalidateDraw();
                    break;
            }
        }

        public override void OnCancelPointerInput()
        {
            _dragging = false;
            owner._pressedThumb = -1;
            owner.InvalidateDraw();
        }
    }

    /// <summary>单拇指的内部子节点：独立持有可聚焦目标与语义（RangeInfo 与 SetProgress）。</summary>
    private sealed class RangeThumbNode : Node
    {
        internal Focusable Focusable { get; } = new();

        internal Semantics Semantics { get; } = new();

        internal RangeThumbNode(RangeSliderNode owner, bool isEnd)
            : base(NodeKind.Custom)
        {
            Semantics.Role = SemanticsRole.Slider;
            Semantics.SetProgress = owner.Enabled
                ? v => owner.ReportThumb(isEnd, v, fireFinished: true)
                : null;
            Modifiers.AddPinned(Focusable);
            Modifiers.AddPinned(new RangeThumbKeyNode(owner, isEnd));
            Modifiers.AddPinned(Semantics);
        }

        protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
        {
            var size = constraints.Constrain(new Size(ThumbDiameter, ThumbDiameter));
            return scope.Layout(size.Width, size.Height, _ => { });
        }
    }

    /// <summary>单拇指键盘节点：方向键小步、PageUp/PageDown 大步、Home/End 到该端可用端点。</summary>
    private sealed class RangeThumbKeyNode(RangeSliderNode owner, bool isEnd) : KeyInputModifierNode
    {
        public override bool OnKeyEvent(KeyEvent keyEvent, KeyEventPass pass)
        {
            // 挂在各自拇指子节点上：只有活动路径上的那份能收到事件，焦点归属天然分流。
            if (pass != KeyEventPass.Main ||
                keyEvent.Type != KeyEventType.KeyDown ||
                !owner.Enabled)
            {
                return false;
            }

            var current = isEnd ? owner.EndValue : owner.StartValue;
            float? target = keyEvent.Key switch
            {
                Key.Right or Key.Up => current + owner.SmallStep,
                Key.Left or Key.Down => current - owner.SmallStep,
                Key.PageUp => current + owner.LargeStep,
                Key.PageDown => current - owner.LargeStep,
                Key.Home => isEnd ? owner.StartValue : owner.Min,
                Key.End => isEnd ? owner.Max : owner.EndValue,
                _ => null,
            };
            if (target is null)
                return false;

            owner.ReportThumb(isEnd, target.Value, fireFinished: true);
            return true;
        }
    }
}
