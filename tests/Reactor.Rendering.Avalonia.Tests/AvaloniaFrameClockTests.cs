using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Rendering.Avalonia.Tests;

[Collection("RenderingSerial")]
public sealed class AvaloniaFrameClockTests
{
    static AvaloniaFrameClockTests() => TestPlatform.Initialize();
    private const long MillisecondNanos = 1_000_000;

    [Fact]
    public async Task Completes_On_Next_Frame_With_Monotonic_Nanos()
    {
        var scheduler = new ManualFrameScheduler();
        using var clock = new AvaloniaFrameClock(scheduler);

        var pending = clock.WithFrameNanos(static time => time);

        Assert.Equal(1, clock.PendingCount);
        Assert.Single(scheduler.Requests);

        scheduler.Tick(TimeSpan.FromMilliseconds(10));

        Assert.Equal(10 * MillisecondNanos, await pending);
        Assert.Equal(0, clock.PendingCount);
        Assert.Equal(10 * MillisecondNanos, clock.LastFrameNanos);
    }

    [Fact]
    public async Task Multiple_Waiters_Share_One_Frame_Request()
    {
        var scheduler = new ManualFrameScheduler();
        using var clock = new AvaloniaFrameClock(scheduler);

        var first = clock.WithFrameNanos(static time => time);
        var second = clock.WithFrameNanos(static time => time + 1);

        // 同一帧内的多个等待者只触发一次平台请求。
        Assert.Single(scheduler.Requests);

        scheduler.Tick(TimeSpan.FromMilliseconds(10));

        Assert.Equal(10 * MillisecondNanos, await first);
        Assert.Equal(10 * MillisecondNanos + 1, await second);
    }

    [Fact]
    public async Task Clamps_Non_Monotonic_Platform_Timestamps()
    {
        var scheduler = new ManualFrameScheduler();
        using var clock = new AvaloniaFrameClock(scheduler);

        var first = clock.WithFrameNanos(static time => time);
        scheduler.Tick(TimeSpan.FromMilliseconds(10));
        Assert.Equal(10 * MillisecondNanos, await first);

        var second = clock.WithFrameNanos(static time => time);
        scheduler.Tick(TimeSpan.FromMilliseconds(5));

        // 平台时钟回退时，帧时间仍然严格递增。
        Assert.Equal(10 * MillisecondNanos + 1, await second);
    }

    [Fact]
    public async Task Cancellation_Removes_Waiter_Without_Completing_Frame()
    {
        var scheduler = new ManualFrameScheduler();
        using var clock = new AvaloniaFrameClock(scheduler);
        using var cancellation = new CancellationTokenSource();

        var pending = clock.WithFrameNanos(static time => time, cancellation.Token).AsTask();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(0, clock.PendingCount);

        // 已经没有等待者，帧回调不应再完成任何东西。
        scheduler.Tick(TimeSpan.FromMilliseconds(10));
        Assert.Equal(0, clock.LastFrameNanos);
    }

    [Fact]
    public async Task Dispose_Fails_Pending_Waiters()
    {
        var scheduler = new ManualFrameScheduler();
        var clock = new AvaloniaFrameClock(scheduler);

        var pending = clock.WithFrameNanos(static time => time).AsTask();
        clock.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => pending);
        Assert.Equal(0, clock.PendingCount);
    }

    [Fact]
    public async Task PreArms_Next_Frame_So_Continuations_Keep_16ms_Cadence()
    {
        var scheduler = new ManualFrameScheduler();
        using var clock = new AvaloniaFrameClock(scheduler);

        var first = clock.WithFrameNanos(static time => time);
        Assert.Single(scheduler.Requests);

        scheduler.Tick(TimeSpan.FromMilliseconds(10));
        await first;

        // 回调内已预武装下一帧：续体未回时也有一张待触发的请求（空转帧直接返回）。
        Assert.Single(scheduler.Requests);

        // 续体在预武装帧上继续登记，不新增平台请求。
        var second = clock.WithFrameNanos(static time => time);
        Assert.Single(scheduler.Requests);
        scheduler.Tick(TimeSpan.FromMilliseconds(20));
        Assert.Equal(20 * MillisecondNanos, await second);

        // 全程无等待者时预武装帧空转后不再续武装。
        scheduler.Tick(TimeSpan.FromMilliseconds(30));
        Assert.Empty(scheduler.Requests);
    }

    [Fact]
    public async Task Disposed_Clock_Returns_Faulted_Task()
    {
        var scheduler = new ManualFrameScheduler();
        var clock = new AvaloniaFrameClock(scheduler);
        clock.Dispose();

        var pending = clock.WithFrameNanos(static time => time).AsTask();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => pending);
        Assert.Empty(scheduler.Requests);
    }

    private sealed class ManualFrameScheduler : IFrameScheduler
    {
        public List<Action<TimeSpan>> Requests { get; } = new();

        public void RequestFrame(Action<TimeSpan> onFrame) => Requests.Add(onFrame);

        /// <summary>推进到下一帧：清除本次请求，再调用最近一次回调。</summary>
        public void Tick(TimeSpan timestamp)
        {
            var callback = Requests[^1];
            Requests.Clear();
            callback(timestamp);
        }
    }
}
