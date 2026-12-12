using System;
using Reactor.Rendering.Avalonia;
using Xunit;

namespace Reactor.Rendering.Avalonia.Tests;

[Collection("RenderingSerial")]
/// <summary>帧时间记录器：环形快照、帧间隔计算与 FPS 窗口计数。</summary>
public sealed class FrameTimeRecorderTests
{
    static FrameTimeRecorderTests() => TestPlatform.Initialize();
    private const long Ms = 1_000_000;

    [Fact]
    public void Snapshot_Returns_Durations_Oldest_To_Newest()
    {
        var recorder = new FrameTimeRecorder();
        recorder.Record(0);
        recorder.Record(10 * Ms);
        recorder.Record(45 * Ms);

        var durations = new long[240];
        var count = recorder.SnapshotDurations(durations);

        Assert.Equal(3, count);
        Assert.Equal(0, durations[0]);
        Assert.Equal(10 * Ms, durations[1]);
        Assert.Equal(35 * Ms, durations[2]);
    }

    [Fact]
    public void Fps_Counts_Frames_Within_Last_Second()
    {
        var recorder = new FrameTimeRecorder();
        for (var i = 0; i <= 120; i++)
            recorder.Record(i * 10 * Ms); // 100fps 喂入 1.2 秒

        Assert.Equal(100, recorder.FramesPerSecond());
    }

    [Fact]
    public void Snapshot_Wraps_Capacity_Keeping_Latest_Window()
    {
        var recorder = new FrameTimeRecorder();
        for (var i = 0; i < 1100; i++)
            recorder.Record(i * 16 * Ms);

        var durations = new long[1024];
        var count = recorder.SnapshotDurations(durations);

        Assert.Equal(1024, count);
        Assert.Equal(16 * Ms, durations[1]);
        Assert.Equal(16 * Ms, durations[^1]);
        Assert.Equal(63, recorder.FramesPerSecond());
    }

    [Fact]
    public void Fps_Decays_To_Zero_With_Idle_Time()
    {
        var recorder = new FrameTimeRecorder();
        for (var i = 0; i <= 120; i++)
            recorder.Record(i * 10 * Ms);

        Assert.Equal(100, recorder.FramesPerSecond(0));
        Assert.Equal(50, recorder.FramesPerSecond(500 * Ms));
        Assert.Equal(0, recorder.FramesPerSecond(1_000_000_000L));
        Assert.Equal(0, recorder.FramesPerSecond(5_000_000_000L));
    }

    [Fact]
    public void Empty_Recorder_Is_Zero()
    {
        var recorder = new FrameTimeRecorder();
        Assert.Equal(0, recorder.FramesPerSecond());
        Assert.Equal(0, recorder.SnapshotDurations(new long[240]));
    }

    [Fact]
    public void Pass_Snapshot_Returns_Totals_And_Trees_Oldest_To_Newest()
    {
        var recorder = new FlushPassRecorder();
        recorder.RecordPass(10 * Ms, 6 * Ms);
        recorder.RecordPass(25 * Ms, 20 * Ms);
        recorder.RecordPass(4 * Ms, 4 * Ms);

        var totals = new long[240];
        var trees = new long[240];
        var count = recorder.SnapshotPasses(totals, trees);

        Assert.Equal(3, count);
        Assert.Equal(new[] { 10 * Ms, 25 * Ms, 4 * Ms }, totals[..count]);
        Assert.Equal(new[] { 6 * Ms, 20 * Ms, 4 * Ms }, trees[..count]);
    }

    [Fact]
    public void PassRate_Counts_Within_Last_Second_And_Decays_With_Idle()
    {
        var recorder = new FlushPassRecorder();
        for (var i = 0; i < 50; i++)
            recorder.RecordPass(5 * Ms, 3 * Ms);

        Assert.Equal(50, recorder.PassesPerSecond(0));
        Assert.Equal(50, recorder.PassesPerSecond(500 * Ms));
        Assert.Equal(0, recorder.PassesPerSecond(1_000_000_000L));
    }

    [Fact]
    public void Empty_Pass_Recorder_Is_Zero()
    {
        var recorder = new FlushPassRecorder();
        Assert.Equal(0, recorder.PassesPerSecond());
        Assert.Equal(0, recorder.SnapshotPasses(new long[240], new long[240]));
    }
}

