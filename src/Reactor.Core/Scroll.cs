using System;
using System.Threading;
using System.Threading.Tasks;

namespace Reactor.Core;

/// <summary>滚动方向。对应 Compose 的 <c>verticalScroll</c> / <c>horizontalScroll</c>。</summary>
public enum ScrollOrientation
{
    Vertical,
    Horizontal,
}

/// <summary>
/// 滚动偏移状态（对应 Compose 的 <c>ScrollState</c>）。
///
/// 偏移背靠一只快照动画值：拖动时逐事件写入（普通写入自动失效摆放阶段），
/// 松手后按速度转入惯性动画，动画期间仍可读当前偏移（按需时钟逐帧推进，停稳即停）。
/// 须由组件长期持有（经钩子保存），不要每次渲染新建。
/// </summary>
public sealed class ScrollState
{
    private readonly Animatable<float, AnimationVector1D> _animatable = new(0f, TwoWayConverters.Float);

    /// <summary>当前偏移（像素）。在跟踪上下文（组合/测量/摆放/绘制）读取会建立观察关系。</summary>
    public float Offset => _animatable.Value;

    /// <summary>是否还有滚动动画在跑（惯性飞行中）。</summary>
    public bool IsScrollInProgress => _animatable.IsRunning;

    /// <summary>最大偏移（内容超出视口的量），由所属滚动节点在测量时更新。</summary>
    public float MaxValue { get; internal set; }

    /// <summary>立即跳到指定偏移（钳制到 [0, <see cref="MaxValue"/>]，并停止当前惯性动画）。</summary>
    public void ScrollTo(float value) =>
        _animatable.SnapTo(Math.Clamp(value, 0f, MaxValue));

    /// <summary>相对滚动（钳制到 [0, <see cref="MaxValue"/>]，并停止当前惯性动画）。</summary>
    public void ScrollBy(float delta) => ScrollTo(_animatable.Value + delta);

    internal Animatable<float, AnimationVector1D> Animatable => _animatable;

    internal void ClampOffset()
    {
        var value = _animatable.Value;
        var clamped = Math.Clamp(value, 0f, MaxValue);
        if (clamped != value)
            _animatable.SnapTo(clamped);
    }
}

/// <summary>
/// 单子节点滚动容器（对应 Compose 的 <c>Modifier.verticalScroll</c>/<c>horizontalScroll</c>）：
/// 内容在滚动方向上以无限约束测量，自身尺寸钳制到父约束（视口），内容按负偏移摆放并裁剪到视口。
/// 偏移变化只失效摆放阶段（不重测内容）；拖动跟手，松手后按速度进入惯性飞行（帧时钟由宿主注入，
/// 未注入时惯性退化为直接落到预测位置）。
/// </summary>
public sealed class ScrollNode : Node
{
    private readonly MonotonicFrameClock? _clock;
    private CancellationTokenSource? _flingStop;

    public ScrollNode(ScrollState state, ScrollOrientation orientation = ScrollOrientation.Vertical, MonotonicFrameClock? clock = null)
        : base(NodeKind.Custom)
    {
        State = state ?? throw new ArgumentNullException(nameof(state));
        Orientation = orientation;
        _clock = clock;

        Modifiers.AddPinned(new Clip());
        Modifiers.AddPinned(new ScrollDragNode(this));
    }

    public ScrollState State { get; internal set; }

    public ScrollOrientation Orientation { get; internal set; }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        if (Children.Count != 1)
        {
            throw new InvalidOperationException(
                $"ScrollNode 需要恰好一个子节点（当前 {Children.Count} 个）。");
        }

        var content = Children[0];
        var contentConstraints = Orientation == ScrollOrientation.Vertical
            ? constraints with { MaxHeight = double.PositiveInfinity }
            : constraints with { MaxWidth = double.PositiveInfinity };

        var placeable = scope.Measure(content, contentConstraints);
        var viewport = constraints.Constrain(placeable.MeasuredSize);

        State.MaxValue = Math.Max(0f, AxisOf(placeable.MeasuredSize) - AxisOf(viewport));
        State.ClampOffset();

        return scope.Layout(viewport.Width, viewport.Height, s =>
        {
            var offset = State.Offset;
            if (Orientation == ScrollOrientation.Vertical)
                s.Place(placeable, 0, -offset);
            else
                s.Place(placeable, -offset, 0);
        });
    }

    float AxisOf(Size size) => Orientation == ScrollOrientation.Vertical ? (float)size.Height : (float)size.Width;

    internal void ScrollBy(float delta) => State.ScrollBy(delta);

    internal void CancelFling()
    {
        _flingStop?.Cancel();
        _flingStop?.Dispose();
        _flingStop = null;
    }

    /// <summary>按偏移速度（像素/秒）启动惯性飞行：距离按衰减时间常数投影，时长按平均速度换算并钳制。</summary>
    internal void BeginFling(float offsetVelocityPxPerSec)
    {
        CancelFling();

        var start = State.Offset;
        var target = Math.Clamp(start + offsetVelocityPxPerSec * 0.25f, 0f, State.MaxValue);
        var distance = Math.Abs(target - start);
        if (distance < 1f)
            return;

        if (_clock is null)
        {
            State.ScrollTo(target);
            return;
        }

        var durationMs = (int)Math.Clamp(
            distance / Math.Abs(offsetVelocityPxPerSec) * 2000f,
            150f,
            900f);

        var stop = new CancellationTokenSource();
        _flingStop = stop;
        _ = FlingAsync(target, durationMs, stop.Token);
    }

    async Task FlingAsync(float target, int durationMs, CancellationToken cancellationToken)
    {
        try
        {
            await State.Animatable.AnimateTo(
                target,
                new TweenSpec<float>(durationMs, easing: EasingFunctions.EaseOut),
                _clock!,
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // 新拖动或新飞行取代，正常结束。
        }
    }

    /// <summary>拖动跟随手势：按下记录起点，移动按轴向增量滚动并估速，松手按速度交接惯性飞行。</summary>
    private sealed class ScrollDragNode(ScrollNode owner) : PointerInputModifierNode
    {
        private bool _dragging;
        private long _trackedId;
        private float _lastAxisPos;
        private long _lastTimestamp;
        private float _fingerVelocity;

        public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size)
        {
            if (pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0)
                return;

            var change = pointerEvent.Changes[0];
            var axisPos = owner.Orientation == ScrollOrientation.Vertical
                ? (float)change.Position.Y
                : (float)change.Position.X;

            switch (pointerEvent.Type)
            {
                case PointerEventType.Press:
                    _dragging = true;
                    _trackedId = change.Id;
                    _lastAxisPos = axisPos;
                    _lastTimestamp = change.TimestampNanos;
                    _fingerVelocity = 0;
                    owner.CancelFling();
                    change.Consume();
                    break;

                case PointerEventType.Move:
                    if (!_dragging || change.Id != _trackedId)
                        break;

                    var delta = axisPos - _lastAxisPos;
                    _lastAxisPos = axisPos;
                    owner.ScrollBy(-delta);
                    UpdateVelocity(delta, change.TimestampNanos);
                    change.Consume();
                    break;

                case PointerEventType.Release:
                    if (_dragging && change.Id == _trackedId)
                    {
                        _dragging = false;
                        owner.BeginFling(-_fingerVelocity);
                    }

                    break;

                case PointerEventType.Cancel:
                    _dragging = false;
                    break;
            }
        }

        public override void OnCancelPointerInput() => _dragging = false;

        void UpdateVelocity(float delta, long timestampNanos)
        {
            if (timestampNanos <= 0 || timestampNanos <= _lastTimestamp)
                return;

            if (_lastTimestamp > 0)
            {
                var dtSeconds = (timestampNanos - _lastTimestamp) / 1_000_000_000f;
                if (dtSeconds > 0)
                {
                    var instant = delta / dtSeconds;
                    _fingerVelocity = _fingerVelocity == 0 ? instant : (_fingerVelocity + instant) * 0.5f;
                }
            }

            _lastTimestamp = timestampNanos;
        }
    }
}
