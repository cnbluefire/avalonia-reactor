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

    /// <summary>是否还有滚动动画在跑（惯性飞行/滚轮动画/越界收回中）。</summary>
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

    /// <summary>
    /// 是否允许组合层执行器驱动惯性/滚轮动画。虚拟列表为 false：
    /// 组合执行器“终值先行写视觉偏移”与窗口按快照偏移同步的模型冲突（快照滞后时窗口
    /// 对不齐画面、快速飞行露出空白），故其动画恒走快照时钟执行器、逐步同步。
    /// </summary>
    bool UseCompositionExecutor => true;
}

/// <summary>
/// 滚动行为（对应 Compose 的 <c>ScrollableNode</c>）：拖动跟随、滚轮、惯性飞行、越界回弹与钳制共用逻辑。
/// 滚动容器与虚拟列表各持一份实例（组合而非继承——虚拟列表不是滚动容器的子类，
/// 就像 Compose 里 LazyList 是挂了 scrollable 修饰符的懒布局、不是某种滚动列的子类）。
///
/// 模型（两层偏移）：逻辑偏移（原始值，允许越界）与展示偏移（写入快照、驱动摆放/窗口）——
/// 界内两者相等；越界时展示 = 边界 + 效果抵抗后的越界量，松手/停滚后弹簧动画把展示收回边界。
/// 事件规则：逻辑滚动在 Main 趟（内→外，实际滚了才消费、到顶不消费让外层接住）；
/// 越界回弹在 Final 趟（外→内，无人消费时最外层容器吃成回弹），与 Compose 的
/// 前置/后置派发 + 效果装饰 performScroll 的次序等价（适配细节见 <see cref="IOverscrollEffect"/>）。
/// </summary>
internal sealed class ScrollBehavior
{
    /// <summary>滚轮一格对应的像素数：约三行文字高。触控板分数增量按比例折算。</summary>
    private const float WheelPixelsPerNotch = 64f;

    /// <summary>鼠标滚轮动画规格（180ms 减速收尾）：连滚时按目标累计、重定向不跳变。</summary>
    private static readonly TweenSpec<float> WheelSpec = new(180, easing: EasingFunctions.EaseOut);

    /// <summary>越界收回弹簧（欠阻尼、允许轻微过冲 = 回弹感）。</summary>
    private static readonly SpringSpec<float> OverscrollReturnSpec = new(dampingRatio: 0.85f, stiffness: 300f);

    /// <summary>滚轮越界停滚多久后自动收回（毫秒）：触控板连续滚动期间不抢。</summary>
    private const long OverscrollIdleNanos = 120_000_000L;

    private readonly MonotonicFrameClock? _clock;
    private CancellationTokenSource? _flingStop;
    private CancellationTokenSource? _overscrollIdleStop;

    /// <summary>逻辑偏移（原始值）：手势/滚轮累计的目标位置，允许越界（展示由抵抗曲线换算）。</summary>
    private float _rawOffset;

    /// <summary>在途逻辑动画（滚轮补间/越界收回）的目标值；非空期间外部同步让位动画。</summary>
    private float? _wheelTarget;

    private bool _returning;
    private int _overscrollGeneration;

    public ScrollBehavior(ScrollState state, ScrollOrientation orientation, MonotonicFrameClock? clock = null, IOverscrollEffect? overscrollEffect = null)
    {
        State = state ?? throw new ArgumentNullException(nameof(state));
        Orientation = orientation;
        _clock = clock;
        OverscrollEffect = overscrollEffect ?? new SpringOverscrollEffect();
    }

    public ScrollState State { get; internal set; }

    public ScrollOrientation Orientation { get; internal set; }

    /// <summary>越界效果（null 构造时给默认弹簧效果；显式 <see cref="IOverscrollEffect.None"/> 为无回弹）。</summary>
    public IOverscrollEffect OverscrollEffect { get; internal set; }

    /// <summary>最近一次测量的视口轴尺寸（像素），供抵抗曲线定渐近上限；由所属节点在测量时更新。</summary>
    internal float ContainerAxis { get; set; }

    /// <summary>滚轮一格的像素距离（指针节点换算用）。</summary>
    internal const float WheelPixelsPerNotchValue = WheelPixelsPerNotch;

    /// <summary>原始偏移 → 展示偏移：界内恒等，越界按效果曲线抵抗。</summary>
    float DisplayForRaw(float raw)
    {
        var clamped = Math.Clamp(raw, 0f, State.MaxValue);
        var excess = raw - clamped;
        return excess == 0f
            ? clamped
            : clamped + Math.Sign(excess) * OverscrollEffect.Resist(Math.Abs(excess), ContainerAxis);
    }

    /// <summary>
    /// 外部直写（ScrollTo/测量钳制）后让原始偏移跟上展示值；动画在途时不干扰。
    /// 无越界存量时展示本就是钳制后的值（原始量可越界待 Final 处理），不算外部改动。
    /// </summary>
    void SyncRaw()
    {
        if (_wheelTarget is not null || _returning)
            return;

        var display = State.Offset;
        var expected = OverscrollEffect.CurrentOverscroll != 0f
            ? DisplayForRaw(_rawOffset)
            : Math.Clamp(_rawOffset, 0f, State.MaxValue);
        if (display != expected)
        {
            _rawOffset = display;
            OverscrollEffect.SetOverscroll(display - Math.Clamp(display, 0f, State.MaxValue));
        }
    }

    internal void ScrollBy(float delta) => LogicalScrollBy(delta);

    /// <summary>
    /// 逻辑滚动（Main 趟，拖动用）：原始偏移累计 delta，展示先钳到界内；
    /// 已持有越界存量（上轮 Final 吃下的）时按抵抗展示跟手释放。返回展示位移变化量。
    /// </summary>
    internal float LogicalScrollBy(float delta)
    {
        if (_returning)
            CancelReturn();

        SyncRaw();
        var before = State.Offset;
        var amountAtEntry = OverscrollEffect.CurrentOverscroll;
        var clampedBefore = Math.Clamp(_rawOffset, 0f, State.MaxValue);
        _rawOffset += delta;
        var clampedAfter = Math.Clamp(_rawOffset, 0f, State.MaxValue);

        if (_rawOffset >= 0f && _rawOffset <= State.MaxValue)
            OverscrollEffect.SetOverscroll(0f);

        var display = amountAtEntry != 0f
            ? DisplayForRaw(_rawOffset)
            : clampedAfter;
        State.Animatable.SnapTo(display);

        // 本事件被逻辑消费（非越界续接）时丢弃钳制余量：原始量与效果侧累计保持一致，Final 不重复计。
        if (amountAtEntry == 0f && clampedAfter != clampedBefore)
            _rawOffset = clampedAfter;

        return display - before;
    }

    /// <summary>
    /// 滚轮逻辑滚动：原始量累计、展示目标钳到界内（鼠标走补间、触控板分数直落）；
    /// 已在边界且无越界存量时返回 false 不消费（原始量已记下，留给 Final 趟吃回弹或外层容器）。
    /// 部分越界被钳掉的余量在动画完成落点时丢弃（完整余量协议后置，注释于 ClearWheelTargetWhenDone）。
    /// </summary>
    internal bool ScrollByWheel(float deltaPixels, bool animate)
    {
        if (_returning)
            CancelReturn();

        SyncRaw();
        var beforeDisplay = State.Offset;
        var previousLogical = _wheelTarget ?? Math.Clamp(_rawOffset, 0f, State.MaxValue);
        _rawOffset += deltaPixels;
        var clamped = Math.Clamp(_rawOffset, 0f, State.MaxValue);
        CancelFling();

        if (!animate || _clock is null)
        {
            _wheelTarget = null;
            if (_rawOffset >= 0f && _rawOffset <= State.MaxValue)
                OverscrollEffect.SetOverscroll(0f);

            var display = OverscrollEffect.CurrentOverscroll != 0f
                ? DisplayForRaw(_rawOffset)
                : clamped;
            State.Animatable.SnapTo(display);

            var consumed = display != beforeDisplay;
            if (consumed && OverscrollEffect.CurrentOverscroll == 0f)
            {
                // 逻辑消费掉的事件：钳制余量丢弃（与 LogicalScrollBy 同规则），原始量回到界内落点。
                _rawOffset = clamped;
            }

            return consumed;
        }

        if (clamped == previousLogical && OverscrollEffect.CurrentOverscroll == 0f)
            return false;

        _wheelTarget = clamped;
        var animation = State.Animatable.AnimateTo(clamped, WheelSpec, _clock);
        _ = ClearWheelTargetWhenDone(animation, clamped);
        return clamped != previousLogical;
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

        if (_wheelTarget == destination)
        {
            _wheelTarget = null;
            _rawOffset = destination;
            OverscrollEffect.SetOverscroll(0f);
        }
    }

    /// <summary>停掉在途的滚轮/回弹动画（拖动按下时调用）；当前展示值保留，原始量与之同步。</summary>
    internal void CancelWheelAnimation()
    {
        _wheelTarget = null;
        _returning = false;
        _overscrollIdleStop?.Cancel();
        State.Animatable.Stop();
        SyncRaw();
    }

    void CancelReturn()
    {
        _returning = false;
        _wheelTarget = null;
        State.Animatable.Stop();
        SyncRaw();
    }

    /// <summary>
    /// 越界回弹（Final 趟，无人消费时最外层容器调用）：把本次事件增量喂给效果，
    /// 逻辑滚动已在 Main 趟尝试且未生效，故 performScroll 直接回 0（适配说明见接口文档）。
    /// 成功吃下回弹返回 true（事件就此消费）；滚轮来源另行安排停滚收回。
    /// </summary>
    internal bool TryApplyOverscroll(float deltaPixels, NestedScrollSource source)
    {
        if (_returning || _wheelTarget is not null)
            return false;

        SyncRaw();
        var beyond = _rawOffset < 0f || _rawOffset > State.MaxValue;
        if (!beyond && OverscrollEffect.CurrentOverscroll == 0f)
            return false;

        var bound = _rawOffset < 0f || OverscrollEffect.CurrentOverscroll < 0f ? 0f : State.MaxValue;
        var consumed = OverscrollEffect.ApplyToScroll(deltaPixels, source, ContainerAxis, _ => 0f);
        if (consumed == 0f)
            return false;

        State.Animatable.SnapTo(bound + OverscrollEffect.CurrentOverscroll);
        if (source == NestedScrollSource.Wheel)
            ScheduleOverscrollReturn();

        return true;
    }

    void ScheduleOverscrollReturn()
    {
        _overscrollGeneration++;
        _overscrollIdleStop?.Cancel();
        _overscrollIdleStop?.Dispose();

        if (_clock is null)
            return;

        var stop = new CancellationTokenSource();
        _overscrollIdleStop = stop;
        _ = ReturnOverscrollWhenIdleAsync(_overscrollGeneration, stop.Token);
    }

    async Task ReturnOverscrollWhenIdleAsync(int generation, CancellationToken cancellationToken)
    {
        try
        {
            var start = await _clock!.WithFrameNanos(time => time, cancellationToken);
            while (true)
            {
                var now = await _clock.WithFrameNanos(time => time, cancellationToken);
                if (generation != _overscrollGeneration)
                    return;
                if (now - start >= OverscrollIdleNanos)
                    break;
            }

            if (generation == _overscrollGeneration)
                StartReturnAnimation();
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>弹簧收回越界（松手/停滚时）：展示值动画回边界，原始量同步置边界。</summary>
    void StartReturnAnimation()
    {
        if (OverscrollEffect.CurrentOverscroll == 0f &&
            _rawOffset >= 0f && _rawOffset <= State.MaxValue)
        {
            return;
        }

        var bound = _rawOffset < 0f || OverscrollEffect.CurrentOverscroll < 0f ? 0f : State.MaxValue;
        OverscrollEffect.SetOverscroll(0f);
        _rawOffset = bound;
        _wheelTarget = bound;
        _returning = true;
        _overscrollIdleStop?.Cancel();

        if (_clock is null)
        {
            State.Animatable.SnapTo(bound);
            _wheelTarget = null;
            _returning = false;
            return;
        }

        var animation = State.Animatable.AnimateTo(bound, OverscrollReturnSpec, _clock);
        _ = ClearReturnWhenDone(animation, bound);
    }

    async Task ClearReturnWhenDone(Task animation, float bound)
    {
        try
        {
            await animation;
        }
        catch (OperationCanceledException)
        {
        }

        if (_wheelTarget == bound)
        {
            _wheelTarget = null;
            _returning = false;
        }
    }

    internal void CancelFling()
    {
        _flingStop?.Cancel();
        _flingStop?.Dispose();
        _flingStop = null;
    }

    /// <summary>
    /// 松手：尚在越界时先把剩余速度交给效果（ApplyToFling 信号）并弹簧收回，不进逻辑飞行；
    /// 界内时按既有惯性投影飞行（距离按衰减时间常数投影，时长按平均速度换算并钳制）。
    /// </summary>
    internal void BeginFling(float offsetVelocityPxPerSec)
    {
        SyncRaw();

        if (OverscrollEffect.CurrentOverscroll != 0f ||
            _rawOffset < 0f || _rawOffset > State.MaxValue)
        {
            OverscrollEffect.ApplyToFling(offsetVelocityPxPerSec, _ => 0f);
            StartReturnAnimation();
            return;
        }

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

    /// <summary>
    /// 测量期钳制（内容缩水/总量重估时）：无越界存量时把原始量与展示钳回界内；
    /// 手势越界中不打断（展示保留，下次逻辑滚动再收敛）。
    /// </summary>
    internal void ClampOffset()
    {
        SyncRaw();
        if (OverscrollEffect.CurrentOverscroll != 0f)
            return;

        _rawOffset = Math.Clamp(_rawOffset, 0f, State.MaxValue);
        var display = State.Offset;
        var clamped = Math.Clamp(display, 0f, State.MaxValue);
        if (clamped != display)
            State.Animatable.SnapTo(clamped);
    }
}

/// <summary>
/// 滚动容器的指针输入节点（名字取自基类 <see cref="PointerInputModifierNode"/>）：
/// 拖动跟随——按下记录起点，移动按轴向增量滚动并估速，松手按速度交接惯性飞行（或越界弹簧收尾）；
/// 滚轮滚动——同一 Main 趟逻辑滚动；移动/滚轮的越界回弹在 Final 趟（外→内）由最外层容器吃下。
/// 嵌套规则：按下内外两层都登记；移动实际滚了才消费（内层先行），到顶不消费留给外层；
/// 全部滚不动时 Final 趟最外层吃回弹，避免多层同时拉伸。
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
        if (pointerEvent.Changes.Count == 0)
            return;

        var change = pointerEvent.Changes[0];

        if (pass == PointerEventPass.Final)
        {
            if (change.IsConsumed)
                return;

            var vertical = _behavior.Orientation == ScrollOrientation.Vertical;
            if (pointerEvent.Type == PointerEventType.Move && _dragging && change.Id == _trackedId)
            {
                var axisChange = vertical ? change.PositionChange.Y : change.PositionChange.X;
                if (_behavior.TryApplyOverscroll((float)-axisChange, NestedScrollSource.UserInput))
                    change.Consume();
            }
            else if (pointerEvent.Type == PointerEventType.Scroll)
            {
                var notchDelta = vertical ? change.ScrollDelta.Y : change.ScrollDelta.X;
                if (notchDelta != 0 &&
                    _behavior.TryApplyOverscroll(
                        (float)(-notchDelta * ScrollBehavior.WheelPixelsPerNotchValue),
                        NestedScrollSource.Wheel))
                {
                    change.Consume();
                }
            }

            return;
        }

        if (pass != PointerEventPass.Main)
            return;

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

                var applied = _behavior.LogicalScrollBy(-delta);
                UpdateVelocity(delta, change.TimestampNanos);

                // 实际滚了才消费；到顶滚不动把事件留给外层容器（逻辑在同一趟、越界在 Final 趟）。
                if (applied != 0f)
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
/// 未注入时惯性退化为直接落到预测位置）；滚轮同为组合的滚动行为（鼠标动画补间、触控板直通）；
/// 拖到/滚到边界继续推时按 <see cref="IOverscrollEffect"/> 回弹（默认弹簧效果，可显式关）。
/// </summary>
public sealed class ScrollNode : Node, IScrollViewport
{
    private readonly ScrollBehavior _behavior;

    public ScrollNode(
        ScrollState state,
        ScrollOrientation orientation = ScrollOrientation.Vertical,
        MonotonicFrameClock? clock = null,
        IOverscrollEffect? overscrollEffect = null)
        : base(NodeKind.Custom)
    {
        _behavior = new ScrollBehavior(state, orientation, clock, overscrollEffect);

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

    /// <summary>组合的滚动行为（同包节点与工厂接缝）。</summary>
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

        _behavior.ContainerAxis = (float)AxisOf(viewport);
        State.MaxValue = Math.Max(0f, AxisOf(placeable.MeasuredSize) - AxisOf(viewport));
        _behavior.ClampOffset();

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
