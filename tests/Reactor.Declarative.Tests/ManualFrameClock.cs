using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Reactor.Core;

namespace Reactor.Declarative.Tests;

/// <summary>测试用手动帧时钟（声明层测试内的自备版本，与 Core 测试同契约）。</summary>
internal sealed class ManualFrameClock : MonotonicFrameClock
{
    private readonly List<Waiter> _waiters = new();

    public long TimeNanos { get; private set; }

    public override ValueTask<T> WithFrameNanos<T>(
        Func<long, T> onFrame,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onFrame);

        if (cancellationToken.IsCancellationRequested)
            return ValueTask.FromCanceled<T>(cancellationToken);

        var waiter = new Waiter<T>(onFrame, cancellationToken);
        waiter.Registration = cancellationToken.Register(
            static state => ((Waiter)state!).Cancel(),
            waiter);
        _waiters.Add(waiter);
        return new ValueTask<T>(waiter.Task);
    }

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
