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
public class ScrollState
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
/// 可滚动视口的最小契约（渲染层据此把组合惯性执行器绑到内容子节点的视觉上）。
/// 普通滚动容器与虚拟列表都组合同一套滚动行为（见 <see cref="ScrollBehavior"/>），
/// 只在“内容怎么来”上不同，故用此接口收口，不用继承。
/// </summary>
internal interface IScrollViewport
{
    ScrollState State { get; }

    ScrollOrientation Orientation { get; }
}

/// <summary>
/// 滚动行为（对应 Compose 的 <c>ScrollableNode</c>）：拖动跟随、滚轮、惯性飞行与钳制共用逻辑。
/// 滚动容器与虚拟列表各持一份实例（组合而非继承——虚拟列表不是滚动容器的子类，
/// 就像 Compose 里 LazyList 是挂了 scrollable 修饰符的懒布局、不是某种滚动列的子类）。
/// 框定的运动规则：实际滚了才消费事件；到顶滚不动不消费，外层容器在同一趟派发里接住；
/// 内层已消费则外层不重复滚（嵌套链，完整 NestedScroll 连接协议后置）。
/// </summary>
internal sealed class ScrollBehavior
{
    /// <summary>滚轮一格对应的像素数：约三行文字高。触控板分数增量按比例折算。</summary>
    private const float WheelPixelsPerNotch = 64f;

    /// <summary>鼠标滚轮动画规格（180ms 减速收尾）：连滚时按目标累计、重定向不跳变。</summary>
    private static readonly TweenSpec<float> WheelSpec = new(180, easing: EasingFunctions.EaseOut);

    private readonly MonotonicFrameClock? _clock;
    private CancellationTokenSource? _flingStop;

    /// <summary>鼠标滚轮动画在途的目标偏移；动画完成或被打断后回落到以当前偏移为基准。</summary>
    private float? _wheelTarget;

    public ScrollBehavior(ScrollState state, ScrollOrientation orientation, MonotonicFrameClock? clock = null)
    {
        State = state ?? throw new ArgumentNullException(nameof(state));
        Orientation = orientation;
        _clock = clock;
    }

    public ScrollState State { get; internal set; }

    public ScrollOrientation Orientation { get; internal set; }

    internal void ScrollBy(float delta) => State.ScrollBy(delta);

    /// <summary>
    /// 滚轮滚动：以“当前动画目标（在途时）或当前偏移”为基准累计并钳制，返回是否实际滚了——
    /// 已在顶/底返回 false 且不消费事件，外层容器在同一趟派发里接上（嵌套链）。
    /// 鼠标整数格走动画补间（animate），触控板分数增量直接落点；无时钟时动画退化为直接落点。
    /// </summary>
    internal bool ScrollByWheel(float deltaPixels, bool animate)
    {
        var destination = _wheelTarget ?? State.Offset;
        var clamped = Math.Clamp(destination + deltaPixels, 0f, State.MaxValue);
        if (clamped == destination)
            return false;

        CancelFling();

        if (!animate || _clock is null)
        {
            _wheelTarget = null;
            State.ScrollTo(clamped);
            return true;
        }

        _wheelTarget = clamped;
        var animation = State.Animatable.AnimateTo(clamped, WheelSpec, _clock);
        _ = ClearWheelTargetWhenDone(animation, clamped);
        return true;
    }

    /// <summary>停掉在途的鼠标滚轮动画（拖动按下时调用）；当前值保留在原地。</summary>
    internal void CancelWheelAnimation()
    {
        _wheelTarget = null;
        State.Animatable.Stop();
    }

    async Task ClearWheelTargetWhenDone(Task animation, float destination)
    {
        try
        {
            await animation;
        }
        catch (OperationCanceledException)
        {
        }

        // 已被下一格滚轮或拖动取代（目标已变/已清）时不误清。
        if (_wheelTarget == destination)
            _wheelTarget = null;
    }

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

    /// <summary>滚轮一格的像素距离（指针节点换算用）。</summary>
    internal const float WheelPixelsPerNotchValue = WheelPixelsPerNotch;
}

/// <summary>
/// 滚动容器的指针输入节点（名字取自基类 <see cref="PointerInputModifierNode"/>）：
/// 拖动跟随——按下记录起点，移动按轴向增量滚动并估速，松手按速度交接惯性飞行；
/// 滚轮滚动——同一 Main 趟处理。
/// 嵌套规则（Main 趟内→外顺序下成立）：按下内外两层都登记（交接的前提）；
/// 移动时内层实际滚动了才消费，外层见已消费只保持跟踪位置不滚动；内层到顶滚不动不消费，
/// 外层当场接住继续滚——手势在内层到底时无感换挡到外层。完整 NestedScroll 连接后置。
/// </summary>
internal sealed class ScrollPointerInputNode : PointerInputModifierNode
{
    private readonly ScrollBehavior _behavior;

    private bool _dragging;
    private long _trackedId;
    private float _lastAxisPos;
    private long _lastTimestamp;
    private float _fingerVelocity;

    public ScrollPointerInputNode(ScrollBehavior behavior)
    {
        _behavior = behavior ?? throw new ArgumentNullException(nameof(behavior));
    }

    public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0)
            return;

        var change = pointerEvent.Changes[0];
        var axisPos = _behavior.Orientation == ScrollOrientation.Vertical
            ? (float)change.Position.Y
            : (float)change.Position.X;

        switch (pointerEvent.Type)
        {
            case PointerEventType.Press:
                // 不看消费标记：嵌套时内外都要登记起点，后续交接靠 Move 的实际滚动与否决定。
                _dragging = true;
                _trackedId = change.Id;
                _lastAxisPos = axisPos;
                _lastTimestamp = change.TimestampNanos;
                _fingerVelocity = 0;
                _behavior.CancelFling();
                _behavior.CancelWheelAnimation();
                change.Consume();
                break;

            case PointerEventType.Move:
                if (!_dragging || change.Id != _trackedId)
                    break;

                var delta = axisPos - _lastAxisPos;
                _lastAxisPos = axisPos;

                // 内层已消费这次移动：只保持跟踪（位置已更新，不跳变），不滚动、不更新松手速度。
                if (change.IsConsumed)
                    break;

                var before = _behavior.State.Offset;
                _behavior.ScrollBy(-delta);
                UpdateVelocity(delta, change.TimestampNanos);

                // 实际滚了才消费；到顶滚不动把事件留给外层容器在同一趟接住。
                if (_behavior.State.Offset != before)
                    change.Consume();
                break;

            case PointerEventType.Scroll:
                // 内层已消费时外层不再重复滚；本容器滚不动（到顶）时不消费，外层在同一趟接住。
                if (change.IsConsumed)
                    break;

                var notchDelta = _behavior.Orientation == ScrollOrientation.Vertical
                    ? change.ScrollDelta.Y
                    : change.ScrollDelta.X;
                if (notchDelta == 0)
                    break;

                // Avalonia 的 PointerType 分不出触摸板（统一报 Mouse）：棘轮鼠标发整数格、
                // 触控板发分数增量。整数格走动画补间、分数增量直接落点跟手——动画追连续小增量只会拖尾。
                var animate = Math.Abs(notchDelta) >= 1 && notchDelta == Math.Round(notchDelta);
                if (_behavior.ScrollByWheel((float)(-notchDelta * ScrollBehavior.WheelPixelsPerNotchValue), animate))
                    change.Consume();
                break;

            case PointerEventType.Release:
                if (_dragging && change.Id == _trackedId)
                {
                    _dragging = false;
                    _behavior.BeginFling(-_fingerVelocity);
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

/// <summary>
/// 单子节点滚动容器（对应 Compose 的 <c>Modifier.verticalScroll</c>/<c>horizontalScroll</c>）：
/// 内容在滚动方向上以无限约束测量，自身尺寸钳制到父约束（视口），内容按负偏移摆放并裁剪到视口。
/// 偏移变化只失效摆放阶段（不重测内容）；拖动跟手，松手后按速度进入惯性飞行（帧时钟由宿主注入，
/// 未注入时惯性退化为直接落到预测位置）；滚轮同为组合的滚动行为（鼠标动画补间、触控板直通）。
/// </summary>
public sealed class ScrollNode : Node, IScrollViewport
{
    private readonly ScrollBehavior _behavior;

    public ScrollNode(ScrollState state, ScrollOrientation orientation = ScrollOrientation.Vertical, MonotonicFrameClock? clock = null)
        : base(NodeKind.Custom)
    {
        _behavior = new ScrollBehavior(state, orientation, clock);

        Modifiers.AddPinned(new Clip());
        Modifiers.AddPinned(new ScrollPointerInputNode(_behavior));
    }

    public ScrollState State
    {
        get => _behavior.State;
        internal set => _behavior.State = value;
    }

    public ScrollOrientation Orientation
    {
        get => _behavior.Orientation;
        internal set => _behavior.Orientation = value;
    }

    /// <summary>组合的滚动行为（同包节点与测试接缝）。</summary>
    internal ScrollBehavior Behavior => _behavior;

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
}
