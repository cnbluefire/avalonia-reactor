using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Reactor.Core;

namespace Reactor.Core.Tests;

/// <summary>
/// 测试用手动帧时钟。只有调用 <see cref="Advance"/> 才会推进一帧，
/// 因此动画测试不依赖真实时间，也不会出现线程调度抖动。
///
/// 回调同步完成，<see cref="Advance"/> 返回时动画循环已经处理完这一帧并停在下一帧等待。
/// </summary>
internal sealed class ManualFrameClock : MonotonicFrameClock
{
    private readonly List<Waiter> _waiters = new();

    /// <summary>当前单调时间（纳秒）。</summary>
    public long TimeNanos { get; private set; }

    /// <summary>尚未被推进的等待者数量；用于确认动画是否停在下一帧。</summary>
    public int PendingCount => _waiters.Count;

    public override ValueTask<T> WithFrameNanos<T>(
        Func<long, T> onFrame,
        CancellationToken cancellationToken = default)
    {
        if (onFrame is null)
            throw new ArgumentNullException(nameof(onFrame));

        if (cancellationToken.IsCancellationRequested)
            return ValueTask.FromCanceled<T>(cancellationToken);

        var waiter = new Waiter<T>(onFrame, cancellationToken);
        waiter.Registration = cancellationToken.Register(
            static state => ((Waiter)state!).Cancel(),
            waiter);
        _waiters.Add(waiter);
        return new ValueTask<T>(waiter.Task);
    }

    /// <summary>把时间向前推 <paramref name="deltaNanos"/>，并完成这一帧的所有等待者。</summary>
    public void Advance(long deltaNanos)
    {
        if (deltaNanos < 0)
            throw new ArgumentOutOfRangeException(nameof(deltaNanos));

        TimeNanos += deltaNanos;

        var due = _waiters.ToArray();
        _waiters.Clear();

        foreach (var waiter in due)
            waiter.Complete(TimeNanos);
    }

    public Task AdvanceAsync(long deltaNanos, Task? animation = null) =>
        AdvanceAsync(deltaNanos, () => animation is { IsCompleted: true });

    /// <summary>
    /// 推进一帧，并等待动画循环处理完这一帧。
    ///
    /// <see cref="Animatable{T,V}"/> 的续体可能在线程池上恢复，而不是在
    /// <see cref="Advance"/> 的调用栈内同步执行；所以测试不能推进后立刻断言。
    /// 多路动画同帧推进时，第一路续体可能先重新挂起、第二路还没恢复；
    /// 因此不能“看到任意等待者就返回”，而要等等待者数量稳定下来：
    /// 每一路要么重新挂到下一帧，要么已经结束（由调用方条件体现）。
    /// </summary>
    public async Task AdvanceAsync(long deltaNanos, Func<bool> isSettled)
    {
        if (isSettled is null)
            throw new ArgumentNullException(nameof(isSettled));

        Advance(deltaNanos);

        const int stablePolls = 25;
        var lastPending = -1;
        var stable = 0;

        for (var i = 0; i < 1000; i++)
        {
            if (isSettled())
                return;

            var pending = _waiters.Count;
            if (pending > 0 && pending == lastPending)
            {
                if (++stable >= stablePolls)
                    return;
            }
            else
            {
                stable = 0;
                lastPending = pending;
            }

            await Task.Delay(1).ConfigureAwait(false);
        }

        throw new InvalidOperationException("动画没有在预期帧内恢复。");
    }

    private abstract class Waiter
    {
        public CancellationTokenRegistration Registration { get; set; }

        public abstract void Complete(long timeNanos);

        public abstract void Cancel();
    }

    private sealed class Waiter<T> : Waiter
    {
        private readonly Func<long, T> _onFrame;
        private readonly CancellationToken _cancellationToken;
        private readonly TaskCompletionSource<T> _source = new();

        public Waiter(Func<long, T> onFrame, CancellationToken cancellationToken)
        {
            _onFrame = onFrame;
            _cancellationToken = cancellationToken;
        }

        public Task<T> Task => _source.Task;

        public override void Complete(long timeNanos)
        {
            if (_cancellationToken.IsCancellationRequested)
            {
                _source.TrySetCanceled(_cancellationToken);
                return;
            }

            try
            {
                _source.TrySetResult(_onFrame(timeNanos));
            }
            catch (Exception ex)
            {
                _source.TrySetException(ex);
            }
        }

        public override void Cancel() => _source.TrySetCanceled(_cancellationToken);
    }
}
