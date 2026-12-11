using System;
using System.Threading;
using System.Threading.Tasks;

namespace Reactor.Core;

/// <summary>
/// 动画状态只读视图。对应 Compose 的 <c>AnimationState&lt;T, V&gt;</c>；
/// <see cref="Transition{S}"/> 之类的上层会面向这个接口而不是具体实现。
/// </summary>
public interface IAnimationState<T, V> where V : AnimationVector
{
    T Value { get; }

    /// <summary>当前速度，单位是“值/秒”。</summary>
    T Velocity { get; }

    T TargetValue { get; }

    bool IsRunning { get; }
}

/// <summary>
/// 动画执行器：决定一次 <see cref="Animatable{T,V}.AnimateTo"/> 如何被驱动。
/// 默认是时钟逐帧执行（<see cref="ClockAnimationExecutor"/>）；渲染层也可为纯视觉属性换上
/// 自定义执行器（动画值本身的快照与观察语义不变）。滚动动画恒走时钟执行器（UI 线程滚动，
/// 与布局/命中同源真值），组合层预览式插值只用于图层属性绑定（见 VisualAnimationBinder）。
/// </summary>
public interface IAnimationExecutor
{
    Task ExecuteAsync<T, V>(
        Animatable<T, V> animatable,
        T target,
        AnimationSpec<T> spec,
        MonotonicFrameClock clock,
        CancellationToken cancellationToken)
        where V : AnimationVector;
}

/// <summary>
/// 默认执行器：等宿主时钟逐帧推进，每帧按规格闭式解写回快照值与速度。
/// 续体回到捕获同步上下文（生产为 UI 线程）：写快照与失效通知同线程，
/// 避免“线程池写值 → 再投递回 UI”的双跳延迟让动画步进隔帧且抖动。
/// </summary>
internal sealed class ClockAnimationExecutor : IAnimationExecutor
{
    public static readonly ClockAnimationExecutor Instance = new();

    public async Task ExecuteAsync<T, V>(
        Animatable<T, V> animatable,
        T target,
        AnimationSpec<T> spec,
        MonotonicFrameClock clock,
        CancellationToken cancellationToken)
        where V : AnimationVector
    {
        var converter = animatable.ConverterInternal;
        var startVector = converter.ConvertToVector(animatable.PeekValue());
        var targetVector = converter.ConvertToVector(target);
        var startVelocity = animatable.VelocityVectorInternal;
        var vectorized = spec.Vectorize(converter);
        var durationNanos = vectorized.GetDurationNanos(startVector, targetVector, startVelocity);

        // 第一帧只用来锁定时钟起点；真正的值更新从下一帧开始。
        var startTimeNanos = await clock.WithFrameNanos(time => time, cancellationToken);

        while (true)
        {
            var playTimeNanos = await clock.WithFrameNanos(time => time - startTimeNanos, cancellationToken);

            if (playTimeNanos >= durationNanos)
            {
                animatable.SetFromDriver(target, (V)targetVector.NewVector());
                return;
            }

            animatable.SetFromDriver(
                converter.ConvertFromVector(vectorized.GetValueFromNanos(
                    playTimeNanos, startVector, targetVector, startVelocity)),
                vectorized.GetVelocityFromNanos(playTimeNanos, startVector, targetVector, startVelocity));
        }
    }
}

/// <summary>
/// 单个可动画值。对应 Compose 的 <c>Animatable&lt;T, V&gt;</c>。
///
/// 它持有当前值、目标值和速度；真正的插值交给 <see cref="AnimationSpec{T}"/>。
/// 值背靠一份 <see cref="SnapshotState{T}"/>（与 Compose 实现一致）：在组合/测量/绘制期间
/// 读 <see cref="Value"/> 会建立观察，动画逐帧写新值时观察者自动失效；动画结束后不再写、不再请求帧。
/// 每一次动画都等待宿主推进帧：<see cref="MonotonicFrameClock.WithFrameNanos{T}"/>
/// 返回该帧的单调时间，<see cref="Animatable{T,V}"/> 用这个时间计算当前值。
/// 因此暂停/恢复、离屏节流都由宿主时钟统一控制，动画本身不读墙钟。
///
/// 线程约定：和 Compose 一样，值只在驱动帧的线程上读写；调用方不要跨线程同时
/// <c>AnimateTo</c> / <c>SnapTo</c>。
/// </summary>
public sealed class Animatable<T, V> : IAnimationState<T, V> where V : AnimationVector
{
    private readonly TwoWayConverter<T, V> _converter;
    private readonly SnapshotState<T> _state;
    private T _targetValue;
    private V _velocity;
    private CancellationTokenSource? _running;
    private MonotonicFrameClock? _boundClock;

    /// <summary>
    /// 创建动画对象。时钟是执行环境的一部分（对应 Compose 中由运行时供给的 frame clock）：
    /// 创建时可选绑定，之后 <see cref="AnimateTo"/> 可缺省时钟参数直接使用绑定钟；
    /// 测试经构造注入可替换的手动时钟（宿主级替换点在 ComponentEngine 的 frameClock）。
    /// </summary>
    public Animatable(T initialValue, TwoWayConverter<T, V> converter, MonotonicFrameClock? clock = null)
    {
        _converter = converter ?? throw new ArgumentNullException(nameof(converter));
        _state = new SnapshotState<T>(initialValue);
        _targetValue = initialValue;
        _velocity = (V)converter.ConvertToVector(initialValue).NewVector();
        _boundClock = clock;
    }

    /// <summary>绑定的时钟（未绑定为 null，动画调用将直接落位）。</summary>
    internal MonotonicFrameClock? BoundClock => _boundClock;

    /// <summary>把时钟绑到本对象（已绑定则保留先到的；供宿主在挂载时把引擎时钟注入用户创建的状态对象）。</summary>
    internal void BindClock(MonotonicFrameClock? clock)
    {
        if (_boundClock is null)
            _boundClock = clock;
    }

    /// <summary>当前值。在跟踪上下文（组合/测量/绘制）读取会建立观察关系。</summary>
    public T Value => _state.Value;

    public T Velocity => _converter.ConvertFromVector(_velocity);

    public T TargetValue => _targetValue;

    public bool IsRunning => _running is not null;

    /// <summary>
    /// 自定义执行器（渲染层绑定视觉属性时设置）；为空走时钟逐帧执行。
    /// 执行器只改变“值如何被推进”，快照观察与速度语义不变。
    /// </summary>
    internal IAnimationExecutor? Executor { get; set; }

    internal T PeekValue() => _state.Peek();

    internal V VelocityVectorInternal => _velocity;

    internal TwoWayConverter<T, V> ConverterInternal => _converter;

    internal void SetFromDriver(T value, V velocity)
    {
        ScrollDiagnostics.NoteInvalidation("AnimatableWrite", 99);
        _state.Value = value;
        _velocity = velocity;
    }

    /// <summary>
    /// 立即跳到目标值，并停止正在进行的动画。
    /// 对应 Compose 的 <c>Animatable.snapTo</c>。
    /// </summary>
    public void SnapTo(T target)
    {
        Stop();
        _state.Value = target;
        _targetValue = target;
        _velocity = (V)_converter.ConvertToVector(target).NewVector();
    }

    /// <summary>
    /// 停止正在进行的动画。当前值保留，不会跳到目标值。
    /// 正在等待的 <see cref="AnimateTo"/> 会以 <see cref="OperationCanceledException"/> 结束。
    /// </summary>
    public void Stop()
    {
        var running = _running;
        _running = null;
        running?.Cancel();
    }

    /// <summary>
    /// 动画到目标值。对应 Compose 的挂起函数 <c>Animatable.animateTo</c>。
    ///
    /// 调用后先等一帧锁定时钟起点，再逐帧推进；到达总时长时把值精确写为目标值。
    /// 中途 <see cref="Stop"/> / <see cref="SnapTo"/> 或传入取消令牌会中止循环，
    /// 当前值保留在中止的那一帧。初速默认继承当前速度（目标弹簧转向无缝）。
    /// </summary>
    public Task AnimateTo(
        T target,
        AnimationSpec<T> animationSpec,
        MonotonicFrameClock? clock = null,
        CancellationToken cancellationToken = default) =>
        AnimateToCore(target, animationSpec, clock, cancellationToken, hasInitialVelocity: false, initialVelocity: default);

    /// <summary>
    /// 带显式初速的动画入口（对应 Compose 的 <c>initialVelocity</c> 参数）：
    /// 初速（值/秒，与 <see cref="Velocity"/> 同单位）覆盖当前速度，供松手交接等外部速度注入
    /// （执行器起播时采样为初速向量；传 0 即从静止重启）。
    /// </summary>
    public Task AnimateTo(
        T target,
        AnimationSpec<T> animationSpec,
        T initialVelocity,
        MonotonicFrameClock? clock = null,
        CancellationToken cancellationToken = default) =>
        AnimateToCore(target, animationSpec, clock, cancellationToken, hasInitialVelocity: true, initialVelocity);

    async Task AnimateToCore(
        T target,
        AnimationSpec<T> animationSpec,
        MonotonicFrameClock? clock,
        CancellationToken cancellationToken,
        bool hasInitialVelocity,
        T? initialVelocity)
    {
        if (animationSpec is null)
            throw new ArgumentNullException(nameof(animationSpec));

        var effectiveClock = clock ?? _boundClock;
        if (effectiveClock is null)
        {
            // 无钟（无绑定亦未传入）：直接落位——空钟回退统一收敛于此，调用方无需各自判空。
            // （组合执行器在场时时钟参数本就不被使用，仍走执行器路径。）
            if (Executor is null)
            {
                SnapTo(target);
                return;
            }
        }

        // 与 Compose 一样，新的动画会终止旧的动画。
        Stop();

        // 显式初速覆盖当前速度：执行器起播时从速度字段采样为初速向量（无显式初速则保留继承值不动）。
        if (hasInitialVelocity)
            _velocity = (V)_converter.ConvertToVector(initialVelocity!);

        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _running = cts;
        _targetValue = target;

        try
        {
            var executor = Executor ?? ClockAnimationExecutor.Instance;
            await executor.ExecuteAsync(this, target, animationSpec, effectiveClock!, cts.Token);
        }
        finally
        {
            // 只有仍是本次动画时才清空；被新动画替换时不能误清新动画的状态。
            if (ReferenceEquals(_running, cts))
                _running = null;

            cts.Dispose();
        }
    }
}
