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

    public Animatable(T initialValue, TwoWayConverter<T, V> converter)
    {
        _converter = converter ?? throw new ArgumentNullException(nameof(converter));
        _state = new SnapshotState<T>(initialValue);
        _targetValue = initialValue;
        _velocity = (V)converter.ConvertToVector(initialValue).NewVector();
    }

    /// <summary>当前值。在跟踪上下文（组合/测量/绘制）读取会建立观察关系。</summary>
    public T Value => _state.Value;

    public T Velocity => _converter.ConvertFromVector(_velocity);

    public T TargetValue => _targetValue;

    public bool IsRunning => _running is not null;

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
    /// 当前值保留在中止的那一帧。
    /// </summary>
    public async Task AnimateTo(
        T target,
        AnimationSpec<T> animationSpec,
        MonotonicFrameClock clock,
        CancellationToken cancellationToken = default)
    {
        if (animationSpec is null)
            throw new ArgumentNullException(nameof(animationSpec));
        if (clock is null)
            throw new ArgumentNullException(nameof(clock));

        // 与 Compose 一样，新的动画会终止旧的动画。
        Stop();

        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _running = cts;
        _targetValue = target;

        var startVector = _converter.ConvertToVector(_state.Peek());
        var targetVector = _converter.ConvertToVector(target);
        var startVelocity = _velocity;
        var vectorized = animationSpec.Vectorize(_converter);
        var durationNanos = vectorized.GetDurationNanos(startVector, targetVector, startVelocity);

        try
        {
            // 第一帧只用来锁定时钟起点；真正的值更新从下一帧开始。
            // 续体回到捕获的同步上下文（生产为 Avalonia UI 线程）：写快照与失效通知同线程，
            // 避免“线程池写值 → 再投递回 UI”的双跳延迟让动画步进隔帧且抖动。
            var startTimeNanos = await clock
                .WithFrameNanos(time => time, cts.Token);

            while (true)
            {
                var playTimeNanos = await clock
                    .WithFrameNanos(time => time - startTimeNanos, cts.Token);

                if (playTimeNanos >= durationNanos)
                {
                    _state.Value = target;
                    _targetValue = target;
                    _velocity = (V)targetVector.NewVector();
                    return;
                }

                _velocity = vectorized.GetVelocityFromNanos(
                    playTimeNanos, startVector, targetVector, startVelocity);
                _state.Value = _converter.ConvertFromVector(vectorized.GetValueFromNanos(
                    playTimeNanos, startVector, targetVector, startVelocity));
            }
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
