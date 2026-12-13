using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using Reactor.Core;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 帧调度器：把“请求下一帧”抽成接口。
///
/// 生产实现用 Avalonia 的 <see cref="TopLevel.RequestAnimationFrame"/>；
/// 测试实现可以手动记录请求并推进时间，不需要窗口或渲染循环。
/// 对应 Compose 里由平台 UI 线程提供帧回调的那一层。
/// </summary>
public interface IFrameScheduler
{
    /// <summary>请求在下一帧调用 <paramref name="onFrame"/>，参数是单调时间。</summary>
    void RequestFrame(Action<TimeSpan> onFrame);
}

/// <summary>
/// 基于 <see cref="TopLevel.RequestAnimationFrame"/> 的帧调度器。
///
/// <see cref="CompositionRoot"/> 在构造时还没有窗口，所以这里延迟解析 TopLevel：
/// 第一次真正请求帧时才要求宿主已经挂到窗口上。
/// </summary>
internal sealed class TopLevelFrameScheduler : IFrameScheduler
{
    private readonly Control _owner;

    public TopLevelFrameScheduler(Control owner)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
    }

    public void RequestFrame(Action<TimeSpan> onFrame)
    {
        ArgumentNullException.ThrowIfNull(onFrame);

        // 动画循环的续体可能跑在线程池上（Animatable 用 ConfigureAwait(false)）：
        // 帧请求统一收敛回 UI 线程再登记，而不是在这里抛错断掉动画。
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => RequestFrame(onFrame));
            return;
        }

        var topLevel = TopLevel.GetTopLevel(_owner);
        if (topLevel is null)
        {
            throw new InvalidOperationException(
                "CompositionRoot 还没有挂到窗口上，无法驱动帧动画。");
        }

        topLevel.RequestAnimationFrame(onFrame);
    }
}

/// <summary>
/// 生产用单调帧时钟。对应 Compose 的 <c>AndroidUiFrameClock</c> 一类平台实现：
/// 把平台渲染回调包装成 <see cref="MonotonicFrameClock.WithFrameNanos{T}"/>。
///
/// 同一帧可以唤醒多个等待者；所有等待者结束后才请求下一帧。
/// 时间戳来自平台回调，并做单调钳制，避免平台时钟回拨导致动画倒退。
/// </summary>
public sealed class AvaloniaFrameClock : MonotonicFrameClock, IDisposable
{
    private readonly IFrameScheduler _scheduler;

    /// <summary>帧时间记录器（浮层用；首次开启浮层时由宿主注入，也可在事后补挂）。</summary>
    internal FrameTimeRecorder? Recorder { get; set; }
    private readonly object _gate = new();
    private readonly List<IWaiter> _waiters = new();
    private bool _scheduled;
    private bool _disposed;
    private long _lastFrameNanos;
    private int _diagFrameCount;
    private long _diagWindowStartNanos;

    public AvaloniaFrameClock(IFrameScheduler scheduler)
        : this(scheduler, null)
    {
    }

    internal AvaloniaFrameClock(IFrameScheduler scheduler, FrameTimeRecorder? recorder)
    {
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        Recorder = recorder;
    }

    /// <summary>最近一帧的时间；还没有推进过时为 0。</summary>
    public long LastFrameNanos
    {
        get
        {
            lock (_gate)
                return _lastFrameNanos;
        }
    }

    /// <summary>当前等待下一帧的调用数量。</summary>
    public int PendingCount
    {
        get
        {
            lock (_gate)
                return _waiters.Count;
        }
    }

    public override ValueTask<T> WithFrameNanos<T>(
        Func<long, T> onFrame,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onFrame);

        if (cancellationToken.IsCancellationRequested)
            return ValueTask.FromCanceled<T>(cancellationToken);

        var waiter = new Waiter<T>(onFrame);

        lock (_gate)
        {
            if (_disposed)
                return ValueTask.FromException<T>(new ObjectDisposedException(nameof(AvaloniaFrameClock)));

            _waiters.Add(waiter);

            if (cancellationToken.CanBeCanceled)
            {
                waiter.Registration = cancellationToken.Register(() =>
                {
                    lock (_gate)
                        _waiters.Remove(waiter);

                    waiter.TrySetCanceled(cancellationToken);
                    // 回调内同步 Dispose 会等回调本身完成（死锁风险），改异步释放。
                    _ = waiter.Registration.DisposeAsync();
                });
            }

            ScheduleLocked();
        }

        return new ValueTask<T>(waiter.Task);
    }

    public void Dispose()
    {
        List<IWaiter> pending;

        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            pending = new List<IWaiter>(_waiters);
            _waiters.Clear();
        }

        foreach (var waiter in pending)
            waiter.Fail(new ObjectDisposedException(nameof(AvaloniaFrameClock)));
    }

    private void ScheduleLocked()
    {
        if (_disposed || _scheduled || _waiters.Count == 0)
            return;

        _scheduled = true;

        try
        {
            _scheduler.RequestFrame(OnFrame);
        }
        catch
        {
            _scheduled = false;
            throw;
        }
    }

    private void OnFrame(TimeSpan timestamp)
    {
        List<IWaiter> batch;
        long frameNanos;

        lock (_gate)
        {
            if (_disposed)
                return;

            _scheduled = false;

            if (_waiters.Count == 0)
                return;

            // 1 tick = 100ns；平台时钟偶尔可能不严格递增，这里钳制成单调值。
            frameNanos = timestamp.Ticks * 100;
            if (frameNanos <= _lastFrameNanos)
                frameNanos = _lastFrameNanos + 1;

            _lastFrameNanos = frameNanos;
            Recorder?.Record(frameNanos);

            batch = new List<IWaiter>(_waiters);
            _waiters.Clear();

            if (Diag.Frame.Enabled)
            {
                _diagFrameCount++;
                if (_diagWindowStartNanos == 0)
                    _diagWindowStartNanos = frameNanos;
                if (_diagFrameCount >= 120)
                {
                    var windowMs = (frameNanos - _diagWindowStartNanos) / 1_000_000.0;
                    Diag.Frame.LogInfo(
                        "fps {Frames} frames in {WindowMs:F0}ms ({Rate:F1}/s) waiters={Waiters} inv[{Summary}]",
                        _diagFrameCount, windowMs,
                        windowMs > 0 ? _diagFrameCount * 1000.0 / windowMs : 0,
                        batch.Count, Diag.DrainInvalidationSummary());
                    _diagFrameCount = 0;
                    _diagWindowStartNanos = frameNanos;
                }
            }
        }

        // 预武装下一帧：在本次 RAF 回调内先登记，命中下一帧而非隔帧。
        // 等待者续体是挂到调度器的后续作业，若等到续体里再请求，常错过下一帧的回调收集点 → 31ms 步进（手感发涩）；
        // 预武装后无续体帧会空转一次（waiters 为空直接返回），有续体则无缝接续。
        lock (_gate)
        {
            if (!_disposed && !_scheduled)
            {
                _scheduled = true;
                try
                {
                    _scheduler.RequestFrame(OnFrame);
                }
                catch
                {
                    _scheduled = false;
                }
            }
        }

        // 在锁外完成，允许续体重新调用 WithFrameNanos。
        foreach (var waiter in batch)
            waiter.Complete(frameNanos);

        // 续体可能已经重新挂上下一帧。
        lock (_gate)
            ScheduleLocked();
    }

    private interface IWaiter
    {
        void Complete(long frameNanos);

        void TrySetCanceled(CancellationToken cancellationToken);

        void Fail(Exception exception);
    }

    private sealed class Waiter<T> : IWaiter
    {
        private readonly Func<long, T> _onFrame;

        // 续体异步化：帧回调线程不同步内联长续体（可重入拖住帧分派）。
        private readonly TaskCompletionSource<T> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Waiter(Func<long, T> onFrame)
        {
            _onFrame = onFrame;
        }

        public Task<T> Task => _completion.Task;

        public CancellationTokenRegistration Registration { get; set; }

        public void Complete(long frameNanos)
        {
            Registration.Dispose();

            T result;
            try
            {
                result = _onFrame(frameNanos);
            }
            catch (Exception exception)
            {
                _completion.TrySetException(exception);
                return;
            }

            _completion.TrySetResult(result);
        }

        public void TrySetCanceled(CancellationToken cancellationToken)
        {
            // 不在此同步 Dispose：取消回调内调用会等待回调自身完成；由回调发起方在设置后异步释放。
            _completion.TrySetCanceled(cancellationToken);
        }

        public void Fail(Exception exception)
        {
            Registration.Dispose();
            _completion.TrySetException(exception);
        }
    }
}
