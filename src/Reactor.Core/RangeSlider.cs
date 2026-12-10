using System;

namespace Reactor.Core;

/// <summary>
/// 双端滑杆状态持有者（纯状态对象，对应 WinUI3 <c>Slider</c> 双拇指形的受控模型，样式按 WinUI 资源：轨道高 4、拇指直径 22）：
/// 持有区间两端/范围/档位/启用态、双拇指悬停按下状态与双内点动画，并提供指针/单拇指键盘处理与绘制方法；
/// 绘制与量测（拇指定位）由通用 <see cref="CustomDrawModifierNode"/> 的委托承载，指针走通用处理器转发。
/// 区间变化经回调上报（状态对象不自改值本体）；每拇指焦点/语义挂各自子容器，范围信息经引用同步。
/// </summary>
internal sealed class RangeSliderState
{
    private const double ThumbDiameter = 22;
    private const double TrackHeight = 4;

    // 双拇指内点直径动画值（同 Slider 模板：基准12，常态×0.86、悬停×1.167、按下×0.71）。
    private readonly Animatable<float, AnimationVector1D> _startInnerAnim = new(12 * 0.86f, TwoWayConverters.Float);
    private readonly Animatable<float, AnimationVector1D> _endInnerAnim = new(12 * 0.86f, TwoWayConverters.Float);

    private readonly MonotonicFrameClock? _clock;
    private float _start;
    private float _end;
    private float _min;
    private float _max = 1f;
    private int _steps;
    private bool _enabled = true;

    private bool _dragging;
    private bool _activeIsEnd;
    private long _trackedId;

    internal RangeSliderState(
        float startValue = 0f,
        float endValue = 1f,
        Action<float, float>? onValueChange = null,
        float min = 0f,
        float max = 1f,
        int steps = 0,
        Action? onValueChangeFinished = null,
        bool enabled = true,
        MonotonicFrameClock? clock = null,
        Focusable? startFocusable = null,
        Focusable? endFocusable = null,
        Semantics? startSemantics = null,
        Semantics? endSemantics = null)
    {
        if (steps < 0)
            throw new ArgumentOutOfRangeException(nameof(steps), "Steps 不能为负。");

        if (max <= min)
            throw new ArgumentOutOfRangeException(nameof(max), "Max 必须大于 Min。");

        _min = min;
        _max = max;
        _steps = steps;
        _enabled = enabled;
        _clock = clock;
        OnValueChange = onValueChange;
        OnValueChangeFinished = onValueChangeFinished;
        StartFocusable = startFocusable ?? new Focusable();
        EndFocusable = endFocusable ?? new Focusable();
        StartSemantics = startSemantics ?? new Semantics();
        EndSemantics = endSemantics ?? new Semantics();

        var resolvedStart = SliderState.ResolveValue(startValue, min, max, steps);
        var resolvedEnd = SliderState.ResolveValue(endValue, min, max, steps);
        if (resolvedStart > resolvedEnd)
            (resolvedStart, resolvedEnd) = (resolvedEnd, resolvedStart);

        _start = resolvedStart;
        _end = resolvedEnd;

        StartSemantics.Role = SemanticsRole.Slider;
        EndSemantics.Role = SemanticsRole.Slider;
        StartSemantics.SetProgress = enabled ? v => ReportThumb(false, v, fireFinished: true) : null;
        EndSemantics.SetProgress = enabled ? v => ReportThumb(true, v, fireFinished: true) : null;
        RefreshRangeInfos();

        StartFocusable.FocusStateChanged += _ => InvalidateDraw?.Invoke();
        EndFocusable.FocusStateChanged += _ => InvalidateDraw?.Invoke();
    }

    /// <summary>宿主绘制失效回调（工厂在挂载后接线）。</summary>
    internal Action? InvalidateDraw { get; set; }

    /// <summary>起始/结束拇指子容器的焦点目标。</summary>
    internal Focusable StartFocusable { get; }

    internal Focusable EndFocusable { get; }

    /// <summary>起始/结束拇指子容器的语义节点（范围信息同步用）。</summary>
    internal Semantics StartSemantics { get; }

    internal Semantics EndSemantics { get; }

    internal int PressedThumb { get; private set; } = -1; // -1 无、0 起始拇指、1 结束拇指（拖动中的拇指，驱动其内点按下缩放）

    internal int HoverThumb { get; private set; } = -1; // -1 无、0 起始拇指、1 结束拇指（指针位于其拇指外圈上时，驱动其内点放大）

    internal bool PointerHovered { get; private set; } // 整控件悬停（根状态，只驱动内点/轨道填充颜色）

    /// <summary>内点直径动画值（绘制读取；测试断言终点）。</summary>
    internal float StartInnerAnimValue => _startInnerAnim.Value;

    internal float EndInnerAnimValue => _endInnerAnim.Value;

    /// <summary>按悬停/按下/禁用刷新双拇指内点目标直径（时长口径同 Slider 模板）。</summary>
    internal void RefreshInnerState()
    {
        RefreshInner(_startInnerAnim, isPressed: PressedThumb == 0, isHovered: HoverThumb == 0);
        RefreshInner(_endInnerAnim, isPressed: PressedThumb == 1, isHovered: HoverThumb == 1);
    }

    void RefreshInner(Animatable<float, AnimationVector1D> anim, bool isPressed, bool isHovered)
    {
        var target = !_enabled ? 14f : isPressed ? 12 * 0.71f : isHovered ? 14f : 12 * 0.86f;
        if (anim.Value == target)
            return;

        if (_clock is null)
        {
            anim.SnapTo(target);
            return;
        }

        var duration = _enabled && (isPressed || isHovered) ? 250 : 167;
        _ = AnimateInnerAsync(anim, target, duration);
    }

    async System.Threading.Tasks.Task AnimateInnerAsync(Animatable<float, AnimationVector1D> anim, float target, int durationMs)
    {
        try
        {
            await anim.AnimateTo(
                target, new TweenSpec<float>(durationMs, easing: EasingFunctions.FastOutSlowIn), _clock!);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>区间起始值（受控：赋值时钳到 [Min, End] 并吸附档位）。</summary>
    internal float StartValue
    {
        get => _start;
        set
        {
            var resolved = ClampToRange(SliderState.ResolveValue(value, _min, _max, _steps), _min, _end);
            if (_start == resolved)
                return;

            _start = resolved;
            RefreshRangeInfos();
            InvalidateDraw?.Invoke();
        }
    }

    /// <summary>区间结束值（受控：赋值时钳到 [Start, Max] 并吸附档位）。</summary>
    internal float EndValue
    {
        get => _end;
        set
        {
            var resolved = ClampToRange(SliderState.ResolveValue(value, _min, _max, _steps), _start, _max);
            if (_end == resolved)
                return;

            _end = resolved;
            RefreshRangeInfos();
            InvalidateDraw?.Invoke();
        }
    }

    /// <summary>最小值（默认 0；须小于 <see cref="Max"/>）。</summary>
    internal float Min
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
    internal float Max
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
    internal int Steps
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
    internal Action<float, float>? OnValueChange { get; set; }

    /// <summary>拖动结束/步进后的完成回调。</summary>
    internal Action? OnValueChangeFinished { get; set; }

    /// <summary>是否可操作（禁用时不响应指针/键盘、双 SetProgress 摘除、整体灰显）。</summary>
    internal bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;

            _enabled = value;
            StartSemantics.SetProgress = value ? v => ReportThumb(false, v, fireFinished: true) : null;
            EndSemantics.SetProgress = value ? v => ReportThumb(true, v, fireFinished: true) : null;
            if (value)
            {
                StartSemantics.Configuration.Remove(SemanticsProperties.Enabled);
                EndSemantics.Configuration.Remove(SemanticsProperties.Enabled);
            }
            else
            {
                StartSemantics.Configuration.Set(SemanticsProperties.Enabled, false);
                EndSemantics.Configuration.Set(SemanticsProperties.Enabled, false);
            }

            RefreshInnerState();
            InvalidateDraw?.Invoke();
        }
    }

    internal float SmallStep => _steps > 0 ? Range / (_steps + 1) : Range / 100f;

    internal float LargeStep => Range / 10f;

    float Range => _max - _min;

    static float ClampToRange(float value, float lo, float hi) => Math.Clamp(value, lo, hi);

    void Renormalize()
    {
        _start = ClampToRange(SliderState.ResolveValue(_start, _min, _max, _steps), _min, _end);
        _end = ClampToRange(SliderState.ResolveValue(_end, _min, _max, _steps), _start, _max);
        RefreshRangeInfos();
        InvalidateDraw?.Invoke();
    }

    void RefreshRangeInfos()
    {
        StartSemantics.ProgressBarRangeInfo = new ProgressBarRangeInfo(_start, _min, _end, _steps);
        EndSemantics.ProgressBarRangeInfo = new ProgressBarRangeInfo(_end, _start, _max, _steps);
    }

    /// <summary>上报一端拇指的期望值（钳到不越另一端并吸附）；无变化不触发任何回调。</summary>
    internal bool ReportThumb(bool isEnd, float target, bool fireFinished)
    {
        var resolved = SliderState.ResolveValue(target, _min, _max, _steps);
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

    /// <summary>指针处理：按下按像素距离就近选拇指并跳到该值，移动拖动该拇指，松手触发完成回调。</summary>
    internal void OnPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (!_enabled || pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0)
            return;

        var change = pointerEvent.Changes[0];
        switch (pointerEvent.Type)
        {
            case PointerEventType.Enter:
                PointerHovered = true;
                HoverThumb = ThumbAt(change.Position, size);
                RefreshInnerState();
                InvalidateDraw?.Invoke();
                break;

            case PointerEventType.Exit:
                if (!_dragging)
                {
                    PointerHovered = false;
                    HoverThumb = -1;
                    RefreshInnerState();
                    InvalidateDraw?.Invoke();
                }

                break;

            case PointerEventType.Press:
            {
                if (change.IsConsumed)
                    break;

                var x = change.Position.X;
                var startX = ThumbCenterX(_start, 0, size.Width);
                var endX = ThumbCenterX(_end, 0, size.Width);
                _activeIsEnd = Math.Abs(x - endX) < Math.Abs(x - startX);
                _dragging = true;
                PressedThumb = _activeIsEnd ? 1 : 0;
                HoverThumb = PressedThumb;
                RefreshInnerState();
                InvalidateDraw?.Invoke();
                _trackedId = change.Id;

                if (_activeIsEnd)
                    EndFocusable.RequestFocus();
                else
                    StartFocusable.RequestFocus();

                ReportThumb(_activeIsEnd, ValueFromPosition(x, 0, size.Width), fireFinished: false);
                change.Consume();
                break;
            }

            case PointerEventType.Move:
            {
                if (!_dragging || change.Id != _trackedId)
                {
                    if (!_dragging)
                    {
                        HoverThumb = ThumbAt(change.Position, size);
                        RefreshInnerState();
                        InvalidateDraw?.Invoke();
                    }

                    break;
                }

                ReportThumb(_activeIsEnd, ValueFromPosition(change.Position.X, 0, size.Width), fireFinished: false);
                change.Consume();
                break;
            }

            case PointerEventType.Release:
            {
                if (!_dragging || change.Id != _trackedId)
                    break;

                _dragging = false;
                PressedThumb = -1;
                HoverThumb = ThumbAt(change.Position, size);
                RefreshInnerState();
                InvalidateDraw?.Invoke();
                OnValueChangeFinished?.Invoke();
                change.Consume();
                break;
            }

            case PointerEventType.Cancel:
                _dragging = false;
                PressedThumb = -1;
                HoverThumb = -1;
                PointerHovered = false;
                RefreshInnerState();
                InvalidateDraw?.Invoke();
                break;
        }
    }

    // 指针位于哪个拇指外圈（直径 22 的圆）上；都不在返回 -1。
    // 内点放大只由拇指自身悬停驱动，轨道悬停不放大（同 Slider 模板行为）。
    int ThumbAt(Point position, Size size)
    {
        var startX = ThumbCenterX(_start, 0, size.Width);
        var endX = ThumbCenterX(_end, 0, size.Width);
        var centerY = size.Height / 2;
        const double r = ThumbDiameter / 2;
        var ds = ((position.X - startX) * (position.X - startX)) + ((position.Y - centerY) * (position.Y - centerY));
        var de = ((position.X - endX) * (position.X - endX)) + ((position.Y - centerY) * (position.Y - centerY));
        var insideStart = ds <= r * r;
        var insideEnd = de <= r * r;
        if (insideStart && insideEnd)
            return ds <= de ? 0 : 1;
        return insideStart ? 0 : insideEnd ? 1 : -1;
    }

    internal void OnPointerCancelled()
    {
        _dragging = false;
        PressedThumb = -1;
        HoverThumb = -1;
        PointerHovered = false;
        RefreshInnerState();
        InvalidateDraw?.Invoke();
    }

    /// <summary>单拇指键盘处理：方向键小步、PageUp/PageDown 大步、Home/End 到该端可用端点。</summary>
    internal bool OnThumbKey(bool isEnd, KeyEvent keyEvent, KeyEventPass pass)
    {
        // 挂在各自拇指子容器上：只有活动路径上的那份能收到事件，焦点归属天然分流。
        if (pass != KeyEventPass.Main ||
            keyEvent.Type != KeyEventType.KeyDown ||
            !_enabled)
        {
            return false;
        }

        var current = isEnd ? _end : _start;
        float? target = keyEvent.Key switch
        {
            Key.Right or Key.Up => current + SmallStep,
            Key.Left or Key.Down => current - SmallStep,
            Key.PageUp => current + LargeStep,
            Key.PageDown => current - LargeStep,
            Key.Home => isEnd ? _start : _min,
            Key.End => isEnd ? _max : _end,
            _ => null,
        };
        if (target is null)
            return false;

        ReportThumb(isEnd, target.Value, fireFinished: true);
        return true;
    }

    internal void Draw(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var centerY = bounds.Y + bounds.Height / 2;
        var trackLeft = bounds.X + ThumbDiameter / 2;
        var trackRight = bounds.Right - ThumbDiameter / 2;
        var trackTop = centerY - TrackHeight / 2;
        var trackRadius = CornerRadius.All(TrackHeight / 2);

        var trackOff = _enabled ? theme.ControlStrongFillColorDefault : theme.ControlStrongFillColorDisabled;
        // 已填充段与双内点颜色走根状态（整控件悬停/按下变色，同 Slider 模板）。
        var trackOn = !_enabled ? theme.AccentFillColorDisabled
            : PressedThumb >= 0 ? theme.AccentFillColorTertiary
            : PointerHovered ? theme.AccentFillColorSecondary
            : theme.AccentFillColorDefault;
        var dotColor = trackOn;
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

        DrawThumb(scope, theme, startX, centerY, dotColor, _startInnerAnim.Value);
        DrawThumb(scope, theme, endX, centerY, dotColor, _endInnerAnim.Value);
        // 焦点双环由通用 FocusRing 节点负责（探针 = 任一拇指聚焦）。
    }

    void DrawThumb(DrawScope scope, UiTheme theme, double centerX, double centerY, Color dotColor, float innerDiameter)
    {
        var thumbRect = new Rect(
            centerX - ThumbDiameter / 2,
            centerY - ThumbDiameter / 2,
            ThumbDiameter,
            ThumbDiameter);
        var radius = CornerRadius.All(ThumbDiameter / 2);
        // 外圈 ControlSolidFill + 1px ElevationBorder 近似 + 内圈 Accent 点（直径按各拇指自身状态动画，颜色按根状态）。
        scope.Fill(thumbRect, radius, theme.ControlSolidFillColorDefault);
        scope.Stroke(thumbRect, radius, theme.ControlStrokeColorDefault, 1);
        var dotRect = new Rect(
            centerX - innerDiameter / 2,
            centerY - innerDiameter / 2,
            innerDiameter,
            innerDiameter);
        scope.Fill(dotRect, CornerRadius.All(innerDiameter / 2), dotColor);
    }
}

/// <summary>
/// 组合式双端滑杆组装工厂（供声明层工厂与测试共用同一套接线）：
/// 通用容器节点（种类 RangeSlider）+ 通用绘制/指针处理器 + 焦点环（探针）；
/// 两拇指各为通用子容器（种类 RangeThumb），分别钉 Focusable/通用键盘处理器/Semantics（RangeInfo 与 SetProgress 各一份），
/// 由绘制节点的量测委托按紧约束量测并放到各自拇指中心处（小且透明、不绘制）。
/// </summary>
internal static class RangeSliderControl
{
    private const double ThumbDiameter = 22;

    internal static ContainerNode Create(
        float startValue = 0f,
        float endValue = 1f,
        Action<float, float>? onValueChange = null,
        float min = 0f,
        float max = 1f,
        int steps = 0,
        Action? onValueChangeFinished = null,
        bool enabled = true,
        MonotonicFrameClock? clock = null)
    {
        var container = new ContainerNode(null, NodeKind.RangeSlider);

        var startFocusable = new Focusable();
        var endFocusable = new Focusable();
        var startSemantics = new Semantics();
        var endSemantics = new Semantics();
        var state = new RangeSliderState(
            startValue, endValue, onValueChange, min, max, steps, onValueChangeFinished,
            enabled, clock, startFocusable, endFocusable, startSemantics, endSemantics);

        var startThumb = CreateThumb(state, isEnd: false, startFocusable, startSemantics);
        var endThumb = CreateThumb(state, isEnd: true, endFocusable, endSemantics);

        var custom = new CustomDrawModifierNode
        {
            Holder = state,
            DrawAction = state.Draw,
            MeasureAction = (scope, content, constraints) =>
            {
                var childConstraints = Constraints.Tight(ThumbDiameter, ThumbDiameter);
                var startPlaceable = scope.Measure(startThumb, childConstraints);
                var endPlaceable = scope.Measure(endThumb, childConstraints);
                var size = constraints.Constrain(new Size(200, 24));
                return scope.Layout(size.Width, size.Height, s =>
                {
                    // 拇指子容器只为语义/焦点定位，放置在其拇指中心处（小且透明，不绘制）。
                    s.Place(startPlaceable, state.ThumbCenterX(state.StartValue, 0, size.Width) - ThumbDiameter / 2, (size.Height - ThumbDiameter) / 2);
                    s.Place(endPlaceable, state.ThumbCenterX(state.EndValue, 0, size.Width) - ThumbDiameter / 2, (size.Height - ThumbDiameter) / 2);
                });
            },
        };
        state.InvalidateDraw = () => custom.Host?.InvalidateDraw();

        container.Modifiers.AddPinned(new PointerHandlerModifierNode
        {
            Handler = state.OnPointer,
            Cancelled = state.OnPointerCancelled,
        });
        container.Modifiers.AddPinned(custom);
        container.Modifiers.AddPinned(new FocusRingModifierNode
        {
            FocusedProbe = () => startFocusable.IsFocused || endFocusable.IsFocused,
        });
        container.Add(startThumb, endThumb);
        return container;
    }

    static ContainerNode CreateThumb(
        RangeSliderState state, bool isEnd, Focusable focusable, Semantics semantics)
    {
        var thumb = new ContainerNode(null, NodeKind.RangeThumb);
        thumb.Modifiers.AddPinned(focusable);
        thumb.Modifiers.AddPinned(new KeyHandlerModifierNode
        {
            Handler = (keyEvent, pass) => state.OnThumbKey(isEnd, keyEvent, pass),
        });
        thumb.Modifiers.AddPinned(semantics);
        return thumb;
    }

    /// <summary>声明层更新路径：依次写入范围/档位/回调/启用/两端值（次序同旧更新路径）。</summary>
    internal static void Update(
        ContainerNode container,
        float startValue,
        float endValue,
        Action<float, float>? onValueChange,
        float min,
        float max,
        int steps,
        Action? onValueChangeFinished,
        bool enabled)
    {
        var state = StateOf(container);
        state.Min = min;
        state.Max = max;
        state.Steps = steps;
        state.OnValueChange = onValueChange;
        state.OnValueChangeFinished = onValueChangeFinished;
        state.Enabled = enabled;
        state.StartValue = startValue;
        state.EndValue = endValue;
    }

    internal static RangeSliderState StateOf(ContainerNode container) =>
        (RangeSliderState)container.Modifiers.Find<CustomDrawModifierNode>()!.Holder!;
}
