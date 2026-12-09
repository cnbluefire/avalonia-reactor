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

    /// <summary>是否还有滚动动画在跑（惯性飞行/滚轮速度续行/越界收回中）。</summary>
    public bool IsScrollInProgress => _animatable.IsRunning || ExternalAnimationActive;

    /// <summary>行为层自驱动动画（滚轮速度续行回路）的存活标志，供 IsScrollInProgress 合并读取。</summary>
    internal bool ExternalAnimationActive { get; set; }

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
/// 可滚动视口的最小契约：普通滚动容器与虚拟列表都组合同一套滚动行为（见 <see cref="ScrollBehavior"/>），
/// 只在“内容怎么来”上不同，故用此接口收口，不用继承。
/// </summary>
internal interface IScrollViewport
{
    ScrollState State { get; }

    ScrollOrientation Orientation { get; }

    /// <summary>组合的滚动行为（祖先飞行取消与余量链按此找最近滚动祖先）。</summary>
    ScrollBehavior Behavior { get; }
}

/// <summary>
/// 指数衰减飞行规格（对应 Compose 的 decay fling）：位移 = v0·τ·(1−e^(−t/τ))，速度连续衰减。
/// 总投影距离 = v0·τ（τ=0.25s，与既有投影系数一致，落点不变）；目标被边界截断时
/// 按到达时间反推剩余速度，供嵌套余量链上传（见 <see cref="ScrollBehavior.BeginFling"/>）。
/// 仅服务一维滚动动画值。
/// </summary>
internal sealed class ExponentialDecayAnimationSpec : AnimationSpec<float>
{
    private const double TauSeconds = 0.25;

    /// <summary>判定停稳的速度阈值（px/s）：到此即写目标值，残余跳变 ≤ 阈值×τ（约 1px）。</summary>
    private const double SettleVelocityPxPerSec = 5.0;

    public override VectorizedAnimationSpec<V> Vectorize<V>(TwoWayConverter<float, V> converter) =>
        typeof(V) == typeof(AnimationVector1D)
            ? (VectorizedAnimationSpec<V>)(object)new VectorizedDecaySpec()
            : throw new NotSupportedException("指数衰减飞行只支持一维动画值。");

    private sealed class VectorizedDecaySpec : VectorizedAnimationSpec<AnimationVector1D>
    {
        public override long GetDurationNanos(AnimationVector1D start, AnimationVector1D target, AnimationVector1D initialVelocity)
        {
            var distance = Math.Abs(target[0] - start[0]);
            var speed = Math.Abs((double)initialVelocity[0]);
            var totalDistance = speed * TauSeconds;

            double seconds;
            if (speed == 0 || totalDistance <= distance)
            {
                seconds = speed == 0 ? 0 : TauSeconds * Math.Log(speed / SettleVelocityPxPerSec);
            }
            else
            {
                seconds = -TauSeconds * Math.Log(1.0 - distance / totalDistance);
            }

            return (long)(seconds * 1_000_000_000.0);
        }

        public override AnimationVector1D GetValueFromNanos(long playTimeNanos, AnimationVector1D start, AnimationVector1D target, AnimationVector1D initialVelocity)
        {
            var t = Math.Max(0, playTimeNanos) / 1_000_000_000.0;
            var travelled = initialVelocity[0] * TauSeconds * (1.0 - Math.Exp(-t / TauSeconds));
            return new AnimationVector1D((float)(start[0] + travelled));
        }

        public override AnimationVector1D GetVelocityFromNanos(long playTimeNanos, AnimationVector1D start, AnimationVector1D target, AnimationVector1D initialVelocity)
        {
            var t = Math.Max(0, playTimeNanos) / 1_000_000_000.0;
            return new AnimationVector1D((float)(initialVelocity[0] * Math.Exp(-t / TauSeconds)));
        }
    }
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

    /// <summary>滚轮速度续行的时间常数（秒）：单格总行程 = 脉冲速度 × τ（与格像素数一致）。</summary>
    private const float WheelTauSeconds = 0.08f;

    /// <summary>越界收回弹簧（欠阻尼、允许轻微过冲 = 回弹感）。</summary>
    private static readonly SpringSpec<float> OverscrollReturnSpec = new(dampingRatio: 0.85f, stiffness: 300f);

    /// <summary>惯性飞行规格（指数衰减；投影距离 τ·v 与旧 Tween 投影一致）。</summary>
    private static readonly ExponentialDecayAnimationSpec DecaySpec = new();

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

    /// <summary>鼠标滚轮速度续行的当前速度（px/s）：每格注入 delta/τ 的脉冲，连滚叠加、衰减积分。</summary>
    private float _wheelVelocity;

    private CancellationTokenSource? _wheelLoopStop;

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

    /// <summary>
    /// 飞行余量链的父级解析器（由节点指针节点在构造时接上，按当时的父链寻找最近滚动祖先）。
    /// 内层飞行被边界截断时，剩余速度经此交给父级继续飞（对应 Compose 的 onPostFling 链）。
    /// </summary>
    internal Func<ScrollBehavior?>? ParentResolver { get; set; }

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
        // 越界存续期间展示由效果当前量决定（逻辑位 + 越界量），原始量只记逻辑位，两个账本在此对齐。
        var expected = OverscrollEffect.CurrentOverscroll != 0f
            ? Math.Clamp(_rawOffset, 0f, State.MaxValue) + OverscrollEffect.CurrentOverscroll
            : Math.Clamp(_rawOffset, 0f, State.MaxValue);
        if (display != expected)
        {
            // 外部直写：逻辑位取展示的钳制部分，越界部分归效果（原始量不存抵抗后的展示值）。
            _rawOffset = Math.Clamp(display, 0f, State.MaxValue);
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

        // 越界存续中：增量先经效果结算（反向释放、继续越界累积），再算逻辑位，展示 = 逻辑位 + 当前越界量。
        if (OverscrollEffect.CurrentOverscroll != 0f)
            return ApplyThroughEffect(delta, NestedScrollSource.UserInput);

        var before = State.Offset;
        var clampedBefore = Math.Clamp(_rawOffset, 0f, State.MaxValue);
        _rawOffset += delta;
        var clampedAfter = Math.Clamp(_rawOffset, 0f, State.MaxValue);

        var display = clampedAfter;
        State.Animatable.SnapTo(display);

        // 本事件被逻辑消费时丢弃钳制余量：原始量与效果侧累计保持一致，Final 不重复计。
        if (clampedAfter != clampedBefore)
            _rawOffset = clampedAfter;

        return display - before;
    }

    /// <summary>
    /// 越界持有期的统一结算（拖动续拖/滚轮释放）：增量经效果 ApplyToScroll
    /// （先释放已有越界、再逻辑滚动、剩余继续累积越界），展示 = 钳制逻辑位 + 当前越界量。
    /// 返回展示位移变化量。
    /// </summary>
    float ApplyThroughEffect(float delta, NestedScrollSource source)
    {
        var before = State.Offset;
        OverscrollEffect.ApplyToScroll(delta, source, ContainerAxis, d =>
        {
            var clampedBefore = Math.Clamp(_rawOffset, 0f, State.MaxValue);
            _rawOffset += d;
            return Math.Clamp(_rawOffset, 0f, State.MaxValue) - clampedBefore;
        });
        State.Animatable.SnapTo(
            Math.Clamp(_rawOffset, 0f, State.MaxValue) + OverscrollEffect.CurrentOverscroll);
        return State.Offset - before;
    }

    /// <summary>
    /// 滚轮逻辑滚动：鼠标整数格走速度脉冲（即时一截+衰减续行，连滚叠加）、触控板分数直落；
    /// 已在边界且无越界存量时返回 false 不消费（留给外层容器；Final 趟按来源决定是否回弹）。
    /// 原始量只在本容器消费时记账（见直落分支注释），避免嵌套下幻影余量与效果累计脱节。
    /// </summary>
    internal bool ScrollByWheel(float deltaPixels, bool animate)
    {
        if (_returning)
            CancelReturn();

        SyncRaw();
        if (ScrollDiagnostics.Enabled)
        {
            ScrollDiagnostics.Log(
                $"[wheel-in] delta={deltaPixels:0.0} animate={animate} off={State.Offset:0} raw={_rawOffset:0} amt={OverscrollEffect.CurrentOverscroll:0}");
        }

        var beforeDisplay = State.Offset;
        var amountAtEntry = OverscrollEffect.CurrentOverscroll;
        var previousLogical = _wheelTarget ?? Math.Clamp(_rawOffset, 0f, State.MaxValue);
        var candidateRaw = _rawOffset + deltaPixels;
        var clamped = Math.Clamp(candidateRaw, 0f, State.MaxValue);
        CancelFling();

        if (!animate || _clock is null)
        {
            // 越界存续中：增量经效果结算（释放/累积），展示 = 逻辑位 + 当前越界量。
            if (amountAtEntry != 0f)
                return ApplyThroughEffect(deltaPixels, NestedScrollSource.Wheel) != 0f;

            var display = clamped;
            State.Animatable.SnapTo(display);

            var consumed = display != beforeDisplay;
            if (consumed)
                _rawOffset = clamped;

            return consumed;
        }

        if (amountAtEntry != 0f)
        {
            // 越界存续中的整数格：只允许反向释放（经效果结算），同向外推不继续回弹、留给外层。
            if (Math.Sign(deltaPixels) == Math.Sign(amountAtEntry))
                return false;

            return ApplyThroughEffect(deltaPixels, NestedScrollSource.Wheel) != 0f;
        }

        // 鼠标整数格：速度脉冲模型（WinUI ScrollView 的 AddScrollVelocity 同款）——
        // 先即时落一截（消除迟钝感），剩余行程转速度脉冲由衰减回路续行；连滚时脉冲叠加、速度连续，不断帧。
        var logicalDelta = clamped - previousLogical;
        if (logicalDelta == 0f)
        {
            // 已在边界：整数格不回弹、余量不记账（防反复外推攒出反向死区），事件留给外层。
            _rawOffset = clamped;
            return false;
        }

        var immediate = logicalDelta * 0.35f;
        LogicalScrollBy(immediate);
        _wheelVelocity = Math.Clamp(
            _wheelVelocity + (logicalDelta - immediate) / WheelTauSeconds,
            -20000f, 20000f);
        if (ScrollDiagnostics.Enabled)
        {
            ScrollDiagnostics.Log(
                $"[wheel] delta={deltaPixels:0} logical={logicalDelta:0} imm={immediate:0} vel={_wheelVelocity:0} off={State.Offset:0} raw={_rawOffset:0}");
        }

        EnsureWheelLoop();
        return true;
    }

    void EnsureWheelLoop()
    {
        if (_wheelLoopStop is not null)
            return;

        var stop = new CancellationTokenSource();
        _wheelLoopStop = stop;
        State.ExternalAnimationActive = true;
        _ = WheelLoopAsync(stop.Token);
    }

    async Task WheelLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            var last = await _clock!.WithFrameNanos(time => time, cancellationToken);
            while (_wheelVelocity != 0f)
            {
                var now = await _clock.WithFrameNanos(time => time, cancellationToken);
                var dt = (now - last) / 1_000_000_000f;
                last = now;
                if (dt <= 0f)
                    continue;

                // 解析积分步长（非 v·dt 左端点近似，后者会系统性高估总行程 ~dt/τ 量级）。
                var decay = MathF.Exp(-dt / WheelTauSeconds);
                var step = _wheelVelocity * WheelTauSeconds * (1f - decay);
                var applied = LogicalScrollBy(step);
                if (ScrollDiagnostics.Enabled)
                {
                    ScrollDiagnostics.Log(
                        $"[wloop] dt={dt * 1000:0.0}ms step={step:0.0} applied={applied:0.0} vel={_wheelVelocity:0} off={State.Offset:0}");
                }
                if (applied == 0f && Math.Sign(step) == Math.Sign(_wheelVelocity))
                {
                    // 顶住边界：速度清零，原始量钳回界内（整数格无回弹，立即停住不留死区）。
                    _wheelVelocity = 0f;
                    _rawOffset = Math.Clamp(_rawOffset, 0f, State.MaxValue);
                    break;
                }

                _wheelVelocity *= decay;
                if (Math.Abs(_wheelVelocity) < 5f)
                    _wheelVelocity = 0f;
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _wheelLoopStop = null;
            State.ExternalAnimationActive = false;
            _wheelVelocity = 0f;
        }
    }

    /// <summary>停掉在途的滚轮/回弹动画（拖动按下时调用）；当前展示值保留，原始量与之同步。</summary>
    internal void CancelWheelAnimation()
    {
        _wheelTarget = null;
        _wheelVelocity = 0f;
        _wheelLoopStop?.Cancel();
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
        var beyond = OverscrollEffect.CurrentOverscroll != 0f ||
            _rawOffset < 0f || _rawOffset > State.MaxValue ||
            (deltaPixels > 0f && State.Offset >= State.MaxValue) ||
            (deltaPixels < 0f && State.Offset <= 0f);
        if (!beyond)
            return false;

        var bound = _rawOffset < 0f || deltaPixels < 0f || OverscrollEffect.CurrentOverscroll < 0f ? 0f : State.MaxValue;
        var consumed = OverscrollEffect.ApplyToScroll(deltaPixels, source, ContainerAxis, _ => 0f);
        if (consumed == 0f)
            return false;

        State.Animatable.SnapTo(bound + OverscrollEffect.CurrentOverscroll);

        // 不变量：原始量只存逻辑位（界内），越界深度只归效果——Final 吃下后立即钳回，
        // 否则后续反向输入要先还清攒下的幻影原始量才动（表现为滚轮/拖动卡住）。
        _rawOffset = Math.Clamp(_rawOffset, 0f, State.MaxValue);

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
    /// 界内时按指数衰减飞行（投影距离 v·τ 与旧 Tween 一致，落点不变；速度在边界连续，
    /// 被截断时剩余速度在飞行结束后传给父级滚动器接续——嵌套余量链）。
    /// </summary>
    internal void BeginFling(float offsetVelocityPxPerSec)
    {
        SyncRaw();

        // 视觉越界存量非零才走回弹收尾；原始量越界（拖动让位攒下、展示在界内）按贴边界飞行+余量上传处理。
        if (OverscrollEffect.CurrentOverscroll != 0f)
        {
            OverscrollEffect.ApplyToFling(offsetVelocityPxPerSec, _ => 0f);
            StartReturnAnimation();
            return;
        }

        // 零速直接返回（不取消任何在途飞行：可能是内层刚链上来的飞行，
        // 外层 Release 的零速调用不该把它误杀；真正的接管取消由 Press 负责）。
        if (offsetVelocityPxPerSec == 0f)
            return;

        CancelFling();

        var start = State.Offset;
        const float tau = 0.25f;
        var projected = start + offsetVelocityPxPerSec * tau;
        var target = Math.Clamp(projected, 0f, State.MaxValue);
        var distance = Math.Abs(target - start);
        if (distance < 1f)
        {
            // 已贴在边界且速度指向界外：投影全额成为余量，直接上传父级。
            ChainToParent(offsetVelocityPxPerSec);
            return;
        }

        var leftoverVelocity = 0f;
        if (target != projected)
        {
            // 衰减模型：到达边界时剩余速度 = v·(1 − 已飞距离/总投影距离)，同向连续。
            var totalDistance = Math.Abs(offsetVelocityPxPerSec) * tau;
            leftoverVelocity = offsetVelocityPxPerSec * (1f - distance / totalDistance);
        }

        if (_clock is null)
        {
            State.ScrollTo(target);
            if (leftoverVelocity != 0f)
                ChainToParent(leftoverVelocity);
            return;
        }

        // 初速注入：时钟执行器从 animatable 当前速度采样（拖动直写后速度为 0，须显式写入）。
        State.Animatable.SetFromDriver(start, new AnimationVector1D(offsetVelocityPxPerSec));

        var stop = new CancellationTokenSource();
        _flingStop = stop;
        _ = FlingAsync(target, leftoverVelocity, stop.Token);
    }

    void ChainToParent(float leftoverVelocity)
    {
        if (leftoverVelocity != 0f)
            ParentResolver?.Invoke()?.BeginFling(leftoverVelocity);
    }

    async Task FlingAsync(float target, float leftoverVelocity, CancellationToken cancellationToken)
    {
        try
        {
            await State.Animatable.AnimateTo(target, DecaySpec, _clock!, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // 新拖动或新飞行取代，正常结束（取消的飞行不接续余量）。
            return;
        }

        ChainToParent(leftoverVelocity);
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
        _behavior.ParentResolver = ResolveParentBehavior;
    }

    /// <summary>沿父链找最近的滚动祖先行为（飞行余量链与祖先取消共用）。</summary>
    ScrollBehavior? ResolveParentBehavior()
    {
        for (var p = Host?.Parent; p is not null; p = p.Parent)
        {
            if (p is IScrollViewport viewport)
                return viewport.Behavior;
        }

        return null;
    }

    /// <summary>停掉所有祖先滚动器的在途飞行/滚轮/回弹（内层被抓起时祖先不许继续在其下方滑动）。</summary>
    void CancelAncestorScrolling()
    {
        for (var p = Host?.Parent; p is not null; p = p.Parent)
        {
            if (p is IScrollViewport viewport)
            {
                viewport.Behavior.CancelFling();
                viewport.Behavior.CancelWheelAnimation();
            }
        }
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

            // 路径里有更深的滚动容器时让位（回弹归被拖动/被命中的最内层容器，不归整页）。
            if (HitPathTracker.CurrentDispatch?.HasDeeperScrollViewport(this) == true)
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
                // 鼠标整数格不吃回弹（只有触控板分数增量/拖动才回弹）；整数格到界直接停住。
                var isNotch = Math.Abs(notchDelta) >= 1 && notchDelta == Math.Round(notchDelta);
                if (!isNotch && notchDelta != 0 &&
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
                CancelAncestorScrolling();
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
                {
                    change.Consume();
                    CancelAncestorScrolling();
                }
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

    ScrollBehavior IScrollViewport.Behavior => _behavior;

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
