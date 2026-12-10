using System;
using System.Threading;
using System.Threading.Tasks;

namespace Reactor.Core;

/// <summary>
/// 滚动条可见性（对应 WinUI ScrollView 的 <c>ScrollingScrollBarVisibility</c>）：
/// Auto 时仅在滚动/悬停期间显示并在停后 2 秒淡出，Hidden 永不显示且占位折叠为零。
/// </summary>
public enum ScrollbarVisibility
{
    /// <summary>需要时显示（可滚动且滚动中/悬停时），停后淡出。</summary>
    Auto,

    /// <summary>始终显示（即使内容装得下）。</summary>
    Visible,

    /// <summary>始终隐藏且不占位。</summary>
    Hidden,
}

/// <summary>
/// 滚动条节点（对应 Compose Desktop 的 `VerticalScrollbar`/`HorizontalScrollbar`，样式取 WinUI ScrollBar）：
/// 与滚动容器并排放置、共享同一份 <see cref="ScrollState"/>（适配器模式同 Compose 的 ScrollbarAdapter），
/// 布局约定：滚动条的轴向长度等于容器视口长度（同高/同宽），滑块几何据此换算：
/// 总量 = 轴长 + MaxValue，滑块长 = max(30, 轴长²/总量)，滑块起点 = 偏移/总量×轴长。
/// 交互：拖滑块按比例改偏移（无飞行尾巴）、点轨道向该方向翻一页（动画补间）、悬停高亮。
/// 滚轮事件不在此消费（穿过落到下方容器）。默认尺寸/配色取 WinUI ScrollBar 主题资源：
/// 轴宽 12、滑块最小长 30、圆角 3、轨道半透明、滑块中灰（ControlStrongFillColorDefault 近似）。
/// </summary>
public sealed class ScrollbarNode : Node
{
    private const double DefaultThickness = 12;
    private const double MinThumbLength = 30;
    private const double ThumbInset = 2;

    // 未显式传色时走主题语义色（滑块 ControlStrongFillColorDefault、悬停 TextFillColorSecondary、
    // 轨道 DividerStrokeColorDefault）；显式传色优先且不随主题变。

    private static readonly TweenSpec<float> PageTween = new(200, easing: EasingFunctions.EaseOut);

    /// <summary>Auto 模式停滚/离hover 后保持显示的时长（纳秒，对应 WinUI 的 2000ms 无指示倒计时）。</summary>
    private const long HideDelayNanos = 2_000_000_000L;

    private static readonly TweenSpec<float> FadeSpec = new(120, easing: EasingFunctions.EaseOut);

    private readonly MonotonicFrameClock? _clock;
    private readonly Animatable<float, AnimationVector1D> _opacity;
    private CancellationTokenSource? _hideStop;
    private int _hideGeneration;
    private bool _hideCountdownPending;
    private bool _withinHideWindow;
    private float _opacityTarget;

    public ScrollbarNode(
        ScrollState state,
        ScrollOrientation orientation = ScrollOrientation.Vertical,
        MonotonicFrameClock? clock = null,
        double thickness = DefaultThickness,
        Color? thumbColor = null,
        Color? trackColor = null,
        ScrollbarVisibility visibility = ScrollbarVisibility.Visible)
        : base(NodeKind.Custom)
    {
        State = state ?? throw new ArgumentNullException(nameof(state));
        Orientation = orientation;
        _clock = clock;
        Visibility = visibility;
        _opacity = new Animatable<float, AnimationVector1D>(
            visibility == ScrollbarVisibility.Visible ? 1f : 0f, TwoWayConverters.Float);
        _opacityTarget = _opacity.Value;
        Thickness = thickness > 0 ? thickness : DefaultThickness;
        _thumbColorOverride = thumbColor;
        _trackColorOverride = trackColor;

        Modifiers.AddPinned(new ScrollbarDrawNode(this));
        Modifiers.AddPinned(new ScrollbarPointerNode(this));
    }

    public ScrollState State { get; internal set; }

    public ScrollOrientation Orientation { get; internal set; }

    /// <summary>可见性模式（Auto/Visible/Hidden；默认 Visible 保持既有常显行为）。</summary>
    public ScrollbarVisibility Visibility { get; internal set; }

    /// <summary>当前显示不透明度（Auto 淡入淡出中；Visible 恒 1）。</summary>
    internal float IndicatorOpacity => _opacity.Value;

    internal bool DraggingThumb { get; private set; }

    internal double Thickness { get; private set; }

    private Color? _thumbColorOverride;
    private Color? _trackColorOverride;

    /// <summary>滑块色（显式传色优先，否则主题 ControlStrongFillColorDefault）。</summary>
    internal Color ThumbColor => _thumbColorOverride ?? ThemeAmbient.Peek.ControlStrongFillColorDefault;

    /// <summary>轨道色（显式传色优先，否则主题 DividerStrokeColorDefault）。</summary>
    internal Color TrackColor => _trackColorOverride ?? ThemeAmbient.Peek.DividerStrokeColorDefault;

    internal bool Hovered { get; private set; }

    /// <summary>滑块几何（沿滚动轴的起点与长度）。无可滚量时滑块铺满轨道。</summary>
    internal (double Start, double Length) GetThumbGeometry(double axisLength)
    {
        if (axisLength <= 0)
            return (0, 0);

        var max = State.MaxValue;
        if (max <= 0f)
            return (0, axisLength);

        var total = axisLength + max;
        var length = Math.Min(axisLength, Math.Max(MinThumbLength, axisLength * axisLength / total));
        var start = Math.Clamp(axisLength * (State.Offset / total), 0, axisLength - length);
        return (start, length);
    }

    /// <summary>声明层更新配置时调用：换状态/朝向/尺寸/配色/可见性。</summary>
    internal void ApplyConfig(
        ScrollState state,
        ScrollOrientation orientation,
        double thickness,
        Color? thumbColor,
        Color? trackColor,
        ScrollbarVisibility visibility = ScrollbarVisibility.Visible)
    {
        ArgumentNullException.ThrowIfNull(state);
        var changed = !ReferenceEquals(State, state) || Orientation != orientation || Visibility != visibility;
        State = state;
        Orientation = orientation;
        Visibility = visibility;
        Thickness = thickness > 0 ? thickness : DefaultThickness;
        _thumbColorOverride = thumbColor;
        _trackColorOverride = trackColor;
        if (changed)
        {
            _hideGeneration++;
            _hideStop?.Cancel();
            _hideStop = null;
            _hideCountdownPending = false;
            _withinHideWindow = false;
            _opacity.SnapTo(visibility == ScrollbarVisibility.Visible ? 1f : 0f);
            _opacityTarget = _opacity.Value;
            InvalidateMeasure();
        }

        InvalidateDraw();
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        // Hidden 与 Auto-不可滚动折叠为零尺寸（WinUI ComputedVisibility Collapsed 口径；紧约束的下限除外）。
        if (Visibility == ScrollbarVisibility.Hidden ||
            (Visibility == ScrollbarVisibility.Auto && State.MaxValue <= 0f))
        {
            var collapsed = constraints.Constrain(Size.Zero);
            return scope.Layout(collapsed.Width, collapsed.Height, _ => { });
        }

        UpdateAutoVisibility();

        var vertical = Orientation == ScrollOrientation.Vertical;
        var axisMax = vertical ? constraints.MaxHeight : constraints.MaxWidth;
        var axis = double.IsInfinity(axisMax) ? 0 : axisMax;
        var size = constraints.Constrain(vertical
            ? new Size(Thickness, axis)
            : new Size(axis, Thickness));
        return scope.Layout(size.Width, size.Height, _ => { });
    }

    /// <summary>轨道翻页（点轨道时）：动画补间一页；无时钟直接落点。</summary>
    internal void PageBy(int direction, double pageSize)
    {
        var target = Math.Clamp(State.Offset + direction * (float)pageSize, 0f, State.MaxValue);
        if (target == State.Offset)
            return;

        if (_clock is null)
        {
            State.ScrollTo(target);
            return;
        }

        _ = PageAsync(target);
    }

    async Task PageAsync(float target)
    {
        try
        {
            await State.Animatable.AnimateTo(target, PageTween, _clock!);
        }
        catch (OperationCanceledException)
        {
        }
    }

    internal void SetHovered(bool hovered)
    {
        if (Hovered == hovered)
            return;

        Hovered = hovered;
        UpdateAutoVisibility();
        InvalidateDraw();
    }

    internal void SetDraggingThumb(bool dragging)
    {
        if (DraggingThumb == dragging)
            return;

        DraggingThumb = dragging;
        UpdateAutoVisibility();
        InvalidateDraw();
    }

    /// <summary>当前是否应保持显示：悬停、拖滑块或关联状态有滚动动画在途。</summary>
    internal bool IsShowActive() => Hovered || DraggingThumb || State.IsScrollInProgress;

    /// <summary>
    /// 按当前模式刷新目标不透明度（在测量/绘制/悬停变化时调用）：
    /// Visible 恒显示；Auto 时活动期间显示并启动 2 秒倒计时，倒计时到期且活动停止后淡出。
    /// </summary>
    internal void UpdateAutoVisibility()
    {
        if (Visibility == ScrollbarVisibility.Visible)
        {
            SetOpacityTarget(1f);
            return;
        }

        if (Visibility == ScrollbarVisibility.Hidden)
        {
            SetOpacityTarget(0f);
            return;
        }

        if (IsShowActive() || _withinHideWindow)
        {
            _withinHideWindow = true;
            SetOpacityTarget(1f);
            ScheduleHideCountdown();
        }
    }

    void ScheduleHideCountdown()
    {
        if (_hideCountdownPending)
            return;

        if (_clock is null)
        {
            // 无时钟无法计时：悬停/拖动解除后下一次刷新直接淡出（UpdateAutoVisibility 活动条件不再成立时）。
            _withinHideWindow = IsShowActive();
            if (!_withinHideWindow)
                SetOpacityTarget(0f);
            return;
        }

        _hideCountdownPending = true;
        var generation = ++_hideGeneration;
        var stop = new CancellationTokenSource();
        _hideStop = stop;
        _ = HideAfterAsync(generation, stop.Token);
    }

    async Task HideAfterAsync(int generation, CancellationToken cancellationToken)
    {
        try
        {
            var start = await _clock!.WithFrameNanos(time => time, cancellationToken);
            while (true)
            {
                var now = await _clock.WithFrameNanos(time => time, cancellationToken);
                if (generation != _hideGeneration)
                    return;

                if (IsShowActive())
                {
                    start = now;
                    continue;
                }

                if (now - start >= HideDelayNanos)
                    break;
            }

            if (generation != _hideGeneration)
                return;

            _hideCountdownPending = false;
            _withinHideWindow = false;
            SetOpacityTarget(0f);
        }
        catch (OperationCanceledException)
        {
        }
    }

    void SetOpacityTarget(float target)
    {
        if (_opacityTarget == target)
            return;

        _opacityTarget = target;
        if (_clock is null)
        {
            _opacity.SnapTo(target);
            return;
        }

        _ = FadeAsync(target);
    }

    async Task FadeAsync(float target)
    {
        try
        {
            await _opacity.AnimateTo(target, FadeSpec, _clock!);
        }
        catch (OperationCanceledException)
        {
        }
    }

    static Color WithOpacity(Color color, float opacity) =>
        Color.FromArgb((byte)Math.Round(color.A * opacity), color.R, color.G, color.B);

    internal Color EffectiveThumbColor(UiTheme theme) =>
        _thumbColorOverride ?? (Hovered ? theme.TextFillColorSecondary : theme.ControlStrongFillColorDefault);

    internal Color EffectiveTrackColor(UiTheme theme) =>
        _trackColorOverride ?? theme.DividerStrokeColorDefault;

    /// <summary>滑块绘制（钉住的 DrawModifierNode）：先轨道后滑块，圆角取 WinUI 的 3；Auto 按当前不透明度绘制。</summary>
    private sealed class ScrollbarDrawNode(ScrollbarNode owner) : DrawModifierNode
    {
        public override void Draw(DrawScope scope, DrawNext next)
        {
            if (owner.Visibility == ScrollbarVisibility.Hidden)
            {
                next(scope);
                return;
            }

            owner.UpdateAutoVisibility();
            var opacity = owner.IndicatorOpacity;
            if (opacity <= 0.01f)
            {
                next(scope);
                return;
            }

            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var vertical = owner.Orientation == ScrollOrientation.Vertical;
            var axisLength = vertical ? bounds.Height : bounds.Width;
            var (start, length) = owner.GetThumbGeometry(axisLength);
            var radius = CornerRadius.All(3);

            scope.Fill(bounds, radius, WithOpacity(owner.EffectiveTrackColor(theme), opacity));

            var thumbCross = Math.Max(0, (vertical ? bounds.Width : bounds.Height) - ThumbInset * 2);
            var thumbRect = vertical
                ? new Rect(bounds.X + ThumbInset, bounds.Y + start, thumbCross, length)
                : new Rect(bounds.X + start, bounds.Y + ThumbInset, length, thumbCross);
            scope.Fill(thumbRect, radius, WithOpacity(owner.EffectiveThumbColor(theme), opacity));

            next(scope);
        }
    }

    /// <summary>
    /// 滚动条指针输入：滑块拖动（按 总量/轴长 比例换算像素位移）与轨道翻页；
    /// 按下即停掉状态上的在途动画（飞行/滚轮补间由手指接管）。
    /// </summary>
    private sealed class ScrollbarPointerNode(ScrollbarNode owner) : PointerInputModifierNode
    {
        private bool _draggingThumb;
        private long _trackedId;
        private double _lastAxisPos;

        public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size)
        {
            if (pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0)
                return;

            var change = pointerEvent.Changes[0];
            var vertical = owner.Orientation == ScrollOrientation.Vertical;
            var axisPos = vertical ? change.Position.Y : change.Position.X;
            var axisLength = vertical ? size.Height : size.Width;

            switch (pointerEvent.Type)
            {
                case PointerEventType.Enter:
                    owner.SetHovered(true);
                    break;

                case PointerEventType.Exit:
                    owner.SetHovered(false);
                    break;

                case PointerEventType.Press:
                {
                    if (change.IsConsumed)
                        break;

                    owner.State.Animatable.Stop();
                    var (thumbStart, thumbLength) = owner.GetThumbGeometry(axisLength);
                    if (axisPos >= thumbStart && axisPos <= thumbStart + thumbLength)
                    {
                        _draggingThumb = true;
                        owner.SetDraggingThumb(true);
                        _trackedId = change.Id;
                        _lastAxisPos = axisPos;
                    }
                    else
                    {
                        owner.PageBy(axisPos < thumbStart ? -1 : 1, axisLength);
                    }

                    change.Consume();
                    break;
                }

                case PointerEventType.Move:
                {
                    if (!_draggingThumb || change.Id != _trackedId)
                        break;

                    var delta = axisPos - _lastAxisPos;
                    _lastAxisPos = axisPos;

                    var total = axisLength + owner.State.MaxValue;
                    if (axisLength > 0 && total > 0)
                        owner.State.ScrollBy((float)(delta * total / axisLength));

                    change.Consume();
                    break;
                }

                case PointerEventType.Release:
                case PointerEventType.Cancel:
                    _draggingThumb = false;
                    owner.SetDraggingThumb(false);
                    break;
            }
        }

        public override void OnCancelPointerInput()
        {
            _draggingThumb = false;
            owner.SetDraggingThumb(false);
        }
    }
}
