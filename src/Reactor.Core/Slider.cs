using System;

namespace Reactor.Core;

/// <summary>
/// 滑杆状态持有者（纯状态对象，对应 WinUI3 <c>Slider</c> 的受控模型，样式按 WinUI 资源：轨道高 4、拇指直径 22）：
/// 持有当前值/范围/档位/启用态、悬停按下与拇指自身状态、内点动画，并提供指针/键盘处理与绘制方法；
/// 绘制执行由通用 <see cref="CustomDrawModifierNode"/> 委托承载，指针走通用处理器转发，键盘走通用键盘处理器。
/// 值由外部持有（<see cref="OnValueChange"/> 回写，状态对象不自改值本体）；
/// 轨道按下即跳到该位置并开始拖动（松手触发 <see cref="OnValueChangeFinished"/>），
/// 档位吸附、焦点后方向键小步/Page 大步/Home/End 到端点；语义范围与 SetProgress 同步同旧口径。
/// </summary>
internal sealed class SliderState
{
    // 拇指外圈视觉直径 22（模板 Thumb 18 + Border Margin -2），内点直径按状态缩放（12 基准×0.86/1.167/0.71）。
    private const double ThumbDiameter = 22;
    private const double TrackHeight = 4;

    private readonly Focusable _focusable;
    private readonly Semantics _semantics;
    private readonly MonotonicFrameClock? _clock;

    // 内点直径动画值（模板 SliderInnerThumb 基准 12：常态×0.86、悬停×1.167、按下×0.71、禁用×1.167）。
    private readonly Animatable<float, AnimationVector1D> _innerAnim = new(12 * 0.86f, TwoWayConverters.Float);

    private float _value;
    private float _min;
    private float _max = 1f;
    private int _steps;
    private bool _enabled = true;

    private bool _dragging;
    private long _trackedId;

    internal SliderState(
        float value = 0f,
        Action<float>? onValueChange = null,
        float min = 0f,
        float max = 1f,
        int steps = 0,
        Action? onValueChangeFinished = null,
        bool enabled = true,
        MonotonicFrameClock? clock = null,
        Focusable? focusable = null,
        Semantics? semantics = null)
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
        _focusable = focusable ?? new Focusable();
        _semantics = semantics ?? new Semantics();
        _value = Resolve(value);

        _semantics.Role = SemanticsRole.Slider;
        _semantics.SetProgress = enabled ? SetProgressFromSemantics : null;
        RefreshRangeInfo();
        _focusable.FocusStateChanged += _ => InvalidateDraw?.Invoke();
    }

    /// <summary>宿主绘制失效回调（工厂在挂载后接线）。</summary>
    internal Action? InvalidateDraw { get; set; }

    /// <summary>内点直径动画值（绘制读取；测试断言状态终点）。</summary>
    internal float InnerAnimValue => _innerAnim.Value;

    internal bool Hovered { get; private set; }

    internal bool Pressed { get; private set; }

    // 拇指自身状态（模板 Thumb 的 PointerOver/Pressed，只在指针位于拇指外圈/拖动时成立，
    // 驱动内点缩放；整控件悬停/按下只驱动根状态的颜色变化）。
    internal bool ThumbHovered { get; private set; }

    internal bool ThumbPressed { get; private set; }

    /// <summary>按拇指自身悬停/按下/禁用态刷新内点目标直径（模板 Thumb 状态：常态 12×0.86 用 Fast 167ms，拇指悬停/按下 ×1.167/×0.71 用 Normal 250ms，禁用 ×1.167 用 Fast）。</summary>
    internal void RefreshInnerState()
    {
        var target = !_enabled ? 14f : ThumbPressed ? 12 * 0.71f : ThumbHovered ? 14f : 12 * 0.86f;
        if (_innerAnim.Value == target)
            return;

        if (_clock is null)
        {
            _innerAnim.SnapTo(target);
            return;
        }

        var duration = _enabled && (ThumbPressed || ThumbHovered) ? 250 : 167;
        _ = AnimateInnerAsync(target, duration);
    }

    /// <summary>
    /// 指针是否位于拇指外圈（直径 22 的圆）上：内点放大只在拇指悬停时发生，
    /// 移动到轨道上不放大（模板中根状态只改颜色、不做缩放）。
    /// </summary>
    internal bool IsOverThumb(Point position, Size size)
    {
        var fraction = Range > 0 ? (_value - _min) / Range : 0f;
        var centerX = (ThumbDiameter / 2) + (Math.Max(0, size.Width - ThumbDiameter) * fraction);
        var centerY = size.Height / 2;
        var dx = position.X - centerX;
        var dy = position.Y - centerY;
        var r = ThumbDiameter / 2;
        return (dx * dx) + (dy * dy) <= r * r;
    }

    async System.Threading.Tasks.Task AnimateInnerAsync(float target, int durationMs)
    {
        try
        {
            await _innerAnim.AnimateTo(
                target, new TweenSpec<float>(durationMs, easing: EasingFunctions.FastOutSlowIn), _clock!);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>当前值（受控：外部赋值回写；赋值时钳到 [Min, Max] 并按档位吸附）。</summary>
    internal float Value
    {
        get => _value;
        set
        {
            var resolved = Resolve(value);
            if (_value == resolved)
                return;

            _value = resolved;
            RefreshRangeInfo();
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

    /// <summary>内部离散档位数（0=连续；大于 0 时值吸附到 Steps+1 等分网格）。</summary>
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

    /// <summary>值变化回调（参数为期望的新值；调用方据此更新 <see cref="Value"/>）。</summary>
    internal Action<float>? OnValueChange { get; set; }

    /// <summary>拖动结束/点击落定/键盘步进后的完成回调（对应 Compose 的 onValueChangeFinished）。</summary>
    internal Action? OnValueChangeFinished { get; set; }

    /// <summary>是否可操作（禁用时不响应指针/键盘、SetProgress 摘除、整体灰显）。</summary>
    internal bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;

            _enabled = value;
            _semantics.SetProgress = value ? SetProgressFromSemantics : null;
            if (value)
                _semantics.Configuration.Remove(SemanticsProperties.Enabled);
            else
                _semantics.Configuration.Set(SemanticsProperties.Enabled, false);

            RefreshInnerState();
            InvalidateDraw?.Invoke();
        }
    }

    /// <summary>小步步长（档位模式为档距，连续模式为范围的 1/100；键盘方向键与 UIA SmallChange 同源）。</summary>
    internal float SmallStep => _steps > 0 ? Range / (_steps + 1) : Range / 100f;

    /// <summary>大步步长（范围的 1/10；PageUp/PageDown 与 UIA LargeChange 同源）。</summary>
    internal float LargeStep => Range / 10f;

    float Range => _max - _min;

    /// <summary>把目标值钳到 [min, max] 并吸附到等分档位网格（Slider 与 RangeSlider 共用，Compose Semantics 同式）。</summary>
    internal static float ResolveValue(float target, float min, float max, int steps)
    {
        var clamped = Math.Clamp(target, min, max);
        if (steps <= 0)
            return clamped;

        var intervals = steps + 1;
        var index = (int)Math.Round((clamped - min) / (max - min) * intervals);
        index = Math.Clamp(index, 0, intervals);
        return min + (max - min) * index / intervals;
    }

    /// <summary>把目标值钳到范围并吸附到档位网格（见 <see cref="ResolveValue"/>）。</summary>
    internal float Resolve(float target) => ResolveValue(target, _min, _max, _steps);

    /// <summary>上报一次期望值变化；值无变化时不触发任何回调并返回 false（同 Compose 语义动作）。</summary>
    internal bool ReportValue(float target, bool fireFinished)
    {
        var resolved = Resolve(target);
        if (resolved == _value)
            return false;

        OnValueChange?.Invoke(resolved);
        if (fireFinished)
            OnValueChangeFinished?.Invoke();

        return true;
    }

    bool SetProgressFromSemantics(float target)
    {
        if (!_enabled)
            return false;

        return ReportValue(target, fireFinished: true);
    }

    internal void RequestFocus() => _focusable.RequestFocus();

    void Renormalize()
    {
        _value = Resolve(_value);
        RefreshRangeInfo();
        InvalidateDraw?.Invoke();
    }

    void RefreshRangeInfo() =>
        _semantics.ProgressBarRangeInfo = new ProgressBarRangeInfo(_value, _min, _max, _steps);

    /// <summary>把指针横坐标换算成期望值（轨道两端内缩半个滑块直径，已含首尾钳制）。</summary>
    internal float ValueFromPosition(double x, double spaceLeft, double spaceWidth)
    {
        var trackLeft = spaceLeft + ThumbDiameter / 2;
        var trackLength = Math.Max(0, spaceWidth - ThumbDiameter);
        var fraction = trackLength <= 0 ? 0 : Math.Clamp((x - trackLeft) / trackLength, 0, 1);
        return (float)(_min + Range * fraction);
    }

    /// <summary>指针处理（通用指针处理器转发至此）：按下跳到该位置并开始拖动，移动更新，松手触发完成回调。</summary>
    internal void OnPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (!_enabled || pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0)
            return;

        var change = pointerEvent.Changes[0];
        switch (pointerEvent.Type)
        {
            case PointerEventType.Enter:
                Hovered = true;
                ThumbHovered = IsOverThumb(change.Position, size);
                RefreshInnerState();
                InvalidateDraw?.Invoke();
                break;

            case PointerEventType.Exit:
                Hovered = false;
                ThumbHovered = false;
                RefreshInnerState();
                InvalidateDraw?.Invoke();
                break;

            case PointerEventType.Press:
            {
                if (change.IsConsumed)
                    break;

                _dragging = true;
                Pressed = true;
                ThumbPressed = true;
                RefreshInnerState();
                InvalidateDraw?.Invoke();
                _trackedId = change.Id;
                RequestFocus();
                ReportValue(ValueFromPosition(change.Position.X, 0, size.Width), fireFinished: false);
                change.Consume();
                break;
            }

            case PointerEventType.Move:
            {
                if (_dragging && change.Id == _trackedId)
                {
                    ReportValue(ValueFromPosition(change.Position.X, 0, size.Width), fireFinished: false);
                    change.Consume();
                }
                else if (!_dragging)
                {
                    // 非拖动时逐位置更新拇指悬停（轨道上移动不放大内点）。
                    var over = IsOverThumb(change.Position, size);
                    if (over != ThumbHovered)
                    {
                        ThumbHovered = over;
                        RefreshInnerState();
                        InvalidateDraw?.Invoke();
                    }
                }

                break;
            }

            case PointerEventType.Release:
            {
                if (!_dragging || change.Id != _trackedId)
                    break;

                _dragging = false;
                Pressed = false;
                ThumbPressed = false;
                ThumbHovered = IsOverThumb(change.Position, size);
                RefreshInnerState();
                InvalidateDraw?.Invoke();
                OnValueChangeFinished?.Invoke();
                change.Consume();
                break;
            }

            case PointerEventType.Cancel:
                _dragging = false;
                Pressed = false;
                ThumbPressed = false;
                ThumbHovered = false;
                RefreshInnerState();
                InvalidateDraw?.Invoke();
                break;
        }
    }

    internal void OnPointerCancelled()
    {
        _dragging = false;
        Pressed = false;
        ThumbPressed = false;
        ThumbHovered = false;
        RefreshInnerState();
        InvalidateDraw?.Invoke();
    }

    /// <summary>键盘处理：方向键小步、PageUp/PageDown 大步、Home/End 到端点。</summary>
    internal bool OnKey(KeyEvent keyEvent, KeyEventPass pass)
    {
        if (pass != KeyEventPass.Main ||
            keyEvent.Type != KeyEventType.KeyDown ||
            !_enabled)
        {
            return false;
        }

        float? target = keyEvent.Key switch
        {
            Key.Right or Key.Up => _value + SmallStep,
            Key.Left or Key.Down => _value - SmallStep,
            Key.PageUp => _value + LargeStep,
            Key.PageDown => _value - LargeStep,
            Key.Home => _min,
            Key.End => _max,
            _ => null,
        };
        if (target is null)
            return false;

        ReportValue(target.Value, fireFinished: true);
        return true;
    }

    internal void Draw(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var fraction = Range > 0 ? (_value - _min) / Range : 0f;
        var centerY = bounds.Y + bounds.Height / 2;
        var trackLeft = bounds.X + ThumbDiameter / 2;
        var trackRight = bounds.Right - ThumbDiameter / 2;
        var trackTop = centerY - TrackHeight / 2;
        var trackRadius = CornerRadius.All(TrackHeight / 2);

        var trackOff = _enabled ? theme.ControlStrongFillColorDefault : theme.ControlStrongFillColorDisabled;
        // 已填充段颜色走根状态（整控件悬停/按下变色，模板 SliderTrackValueFill 三态）。
        var trackOn = !_enabled ? theme.AccentFillColorDisabled
            : Pressed ? theme.AccentFillColorTertiary
            : Hovered ? theme.AccentFillColorSecondary
            : theme.AccentFillColorDefault;
        scope.Fill(
            new Rect(trackLeft, trackTop, Math.Max(0, trackRight - trackLeft), TrackHeight),
            trackRadius,
            trackOff);

        var thumbCenterX = trackLeft + (trackRight - trackLeft) * fraction;
        if (thumbCenterX > trackLeft)
        {
            scope.Fill(
                new Rect(trackLeft, trackTop, thumbCenterX - trackLeft, TrackHeight),
                trackRadius,
                trackOn);
        }

        if (_steps > 0)
        {
            // 轨道外刻度（SliderOutsideTickBarThemeHeight=4）：轨道下方 1px 宽竖条，色同轨道未填充段。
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

        var thumbRect = new Rect(
            thumbCenterX - ThumbDiameter / 2,
            centerY - ThumbDiameter / 2,
            ThumbDiameter,
            ThumbDiameter);
        var thumbRadius = CornerRadius.All(ThumbDiameter / 2);
        // 外圈 ControlSolidFill + 1px ControlElevationBorder（近似 ControlStrokeColorDefault），
        // 内圈 Accent 点直径按模板状态动画（常态 12×0.86、悬停 ×1.167、按下 ×0.71）。
        scope.Fill(thumbRect, thumbRadius, theme.ControlSolidFillColorDefault);
        scope.Stroke(thumbRect, thumbRadius, theme.ControlStrokeColorDefault, 1);
        var dotColor = !_enabled ? theme.AccentFillColorDisabled
            : Pressed ? theme.AccentFillColorTertiary
            : Hovered ? theme.AccentFillColorSecondary
            : theme.AccentFillColorDefault;
        var dotDiameter = _innerAnim.Value;
        var dotRect = new Rect(
            thumbCenterX - dotDiameter / 2,
            centerY - dotDiameter / 2,
            dotDiameter,
            dotDiameter);
        scope.Fill(dotRect, CornerRadius.All(dotDiameter / 2), dotColor);
        if (_focusable.IsFocused)
        {
            // 焦点视觉为整控件外框（模板 FocusBorder），不是拇指圈。
            scope.Stroke(
                bounds.Inflate(Thickness.All(1)),
                CornerRadius.All(UiTheme.ControlCornerRadius + 1),
                theme.FocusStrokeColorOuter,
                1);
            scope.Stroke(bounds, CornerRadius.All(UiTheme.ControlCornerRadius), theme.FocusStrokeColorInner, 1);
        }
    }
}

/// <summary>
/// 组合式滑杆组装工厂（供声明层工厂与测试共用同一套接线）：
/// 通用容器节点（种类 Slider）+ 通用绘制/指针/键盘处理器 + Focusable/Semantics + 固定期望尺寸布局节点（200×24）。
/// </summary>
internal static class SliderControl
{
    internal static ContainerNode Create(
        float value = 0f,
        Action<float>? onValueChange = null,
        float min = 0f,
        float max = 1f,
        int steps = 0,
        Action? onValueChangeFinished = null,
        bool enabled = true,
        MonotonicFrameClock? clock = null)
    {
        var container = new ContainerNode(null, NodeKind.Slider);
        var focusable = new Focusable();
        var semantics = new Semantics();
        var state = new SliderState(
            value, onValueChange, min, max, steps, onValueChangeFinished, enabled, clock, focusable, semantics);
        var custom = new CustomDrawModifierNode
        {
            Holder = state,
            DrawAction = state.Draw,
        };
        state.InvalidateDraw = () => custom.Host?.InvalidateDraw();

        container.Modifiers.AddPinned(custom);
        container.Modifiers.AddPinned(focusable);
        container.Modifiers.AddPinned(new PointerHandlerModifierNode
        {
            Handler = state.OnPointer,
            Cancelled = state.OnPointerCancelled,
        });
        container.Modifiers.AddPinned(new KeyHandlerModifierNode { Handler = state.OnKey });
        container.Modifiers.AddPinned(semantics);
        container.Modifiers.AddPinned(new SizeModifierNode(200, 24));
        return container;
    }

    /// <summary>声明层更新路径：依次写入范围/档位/回调/启用/值（次序同旧更新路径）。</summary>
    internal static void Update(
        ContainerNode container,
        float value,
        Action<float>? onValueChange,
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
        state.Value = value;
    }

    internal static SliderState StateOf(ContainerNode container) =>
        (SliderState)container.Modifiers.Find<CustomDrawModifierNode>()!.Holder!;
}
