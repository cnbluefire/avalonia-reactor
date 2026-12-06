using System;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class AnimationTests
{
    [Fact]
    public void AnimationVector_Arithmetic_Preserves_Dimension()
    {
        var sum = new AnimationVector2D(1, 2)
            .Plus(new AnimationVector2D(3, 4))
            .Scale(0.5f);

        Assert.Equal(new AnimationVector2D(2, 3), sum);
        Assert.Equal(2, sum.Size);
        Assert.Equal(3, sum[1], 3);

        var difference = new AnimationVector4D(5, 6, 7, 8)
            .Minus(new AnimationVector4D(1, 2, 3, 4));
        Assert.Equal(new AnimationVector4D(4, 4, 4, 4), difference);

        Assert.Throws<ArgumentException>(
            () => new AnimationVector1D(1).Plus(new AnimationVector2D(1, 2)));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AnimationVector3D(1, 2, 3)[3]);
    }

    [Fact]
    public void TwoWayConverters_Round_Trip_Values()
    {
        var point = new Point(1.5, -2.25);
        var pointBack = TwoWayConverters.Point.ConvertFromVector(
            TwoWayConverters.Point.ConvertToVector(point));
        Assert.Equal(point, pointBack);

        var size = new Size(12.5, 7.75);
        var sizeBack = TwoWayConverters.Size.ConvertFromVector(
            TwoWayConverters.Size.ConvertToVector(size));
        Assert.Equal(size, sizeBack);

        Assert.Equal(3.5f, TwoWayConverters.Float.ConvertFromVector(
            TwoWayConverters.Float.ConvertToVector(3.5f)));
    }

    [Fact]
    public async Task Tween_Interpolates_Linearly_And_Completes()
    {
        var clock = new ManualFrameClock();
        var animatable = new Animatable<float, AnimationVector1D>(
            0f, TwoWayConverters.Float);

        var task = animatable.AnimateTo(
            100f,
            new TweenSpec<float>(durationMillis: 1000, easing: EasingFunctions.Linear),
            clock);

        await clock.AdvanceAsync(0, task);
        Assert.True(animatable.IsRunning);

        await clock.AdvanceAsync(250_000_000, task);
        Assert.Equal(25f, animatable.Value, 3);
        Assert.Equal(100f, animatable.TargetValue, 3);

        await clock.AdvanceAsync(750_000_000, task);
        await task;

        Assert.Equal(100f, animatable.Value, 3);
        Assert.False(animatable.IsRunning);
    }

    [Fact]
    public async Task Tween_Honors_Delay()
    {
        var clock = new ManualFrameClock();
        var animatable = new Animatable<float, AnimationVector1D>(
            0f, TwoWayConverters.Float);

        var task = animatable.AnimateTo(
            100f,
            new TweenSpec<float>(durationMillis: 1000, delayMillis: 500,
                easing: EasingFunctions.Linear),
            clock);

        await clock.AdvanceAsync(0, task);
        await clock.AdvanceAsync(500_000_000, task);

        // 延迟期间值不动；此时恰好走完延迟，仍按起点处理。
        Assert.Equal(0f, animatable.Value, 3);

        await clock.AdvanceAsync(500_000_000, task);
        Assert.Equal(50f, animatable.Value, 3);

        await clock.AdvanceAsync(500_000_000, task);
        await task;

        Assert.Equal(100f, animatable.Value, 3);
    }

    [Fact]
    public async Task Tween_Applies_Easing()
    {
        var clock = new ManualFrameClock();
        var animatable = new Animatable<float, AnimationVector1D>(
            0f, TwoWayConverters.Float);

        var task = animatable.AnimateTo(
            100f,
            new TweenSpec<float>(durationMillis: 1000, easing: EasingFunctions.EaseInOut),
            clock);

        await clock.AdvanceAsync(0, task);
        await clock.AdvanceAsync(250_000_000, task);

        // EaseInOut 前段慢于线性。
        Assert.True(animatable.Value < 25f);
        Assert.True(animatable.Value > 0f);

        await clock.AdvanceAsync(250_000_000, task);

        // 对称曲线在中点仍是 50%。
        Assert.Equal(50f, animatable.Value, 1);

        await clock.AdvanceAsync(500_000_000, task);
        await task;

        Assert.Equal(100f, animatable.Value, 3);
    }

    [Fact]
    public async Task Tween_Velocity_Is_Reported_Per_Second()
    {
        var clock = new ManualFrameClock();
        var animatable = new Animatable<float, AnimationVector1D>(
            0f, TwoWayConverters.Float);

        var task = animatable.AnimateTo(
            100f,
            new TweenSpec<float>(durationMillis: 1000, easing: EasingFunctions.Linear),
            clock);

        await clock.AdvanceAsync(0, task);
        await clock.AdvanceAsync(500_000_000, task);

        Assert.Equal(100f, animatable.Velocity, 2);

        await clock.AdvanceAsync(500_000_000, task);
        await task;

        Assert.Equal(0f, animatable.Velocity, 3);
    }

    [Fact]
    public async Task Zero_Duration_Tween_Completes_On_Next_Frame()
    {
        var clock = new ManualFrameClock();
        var animatable = new Animatable<float, AnimationVector1D>(
            0f, TwoWayConverters.Float);

        var task = animatable.AnimateTo(
            10f,
            new TweenSpec<float>(durationMillis: 0, easing: EasingFunctions.Linear),
            clock);

        await clock.AdvanceAsync(0, task);
        Assert.False(task.IsCompleted);

        await clock.AdvanceAsync(1, task);
        await task;

        Assert.Equal(10f, animatable.Value, 3);
    }

    [Fact]
    public async Task SnapTo_Cancels_Running_Animation_And_Updates_Value()
    {
        var clock = new ManualFrameClock();
        var animatable = new Animatable<float, AnimationVector1D>(
            0f, TwoWayConverters.Float);

        var task = animatable.AnimateTo(
            100f,
            new TweenSpec<float>(durationMillis: 1000, easing: EasingFunctions.Linear),
            clock);

        await clock.AdvanceAsync(0, task);
        await clock.AdvanceAsync(250_000_000, task);
        Assert.Equal(25f, animatable.Value, 3);

        animatable.SnapTo(7f);

        Assert.False(animatable.IsRunning);
        Assert.Equal(7f, animatable.Value, 3);
        Assert.Equal(7f, animatable.TargetValue, 3);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Fact]
    public async Task Stop_Keeps_Value_At_Current_Frame()
    {
        var clock = new ManualFrameClock();
        var animatable = new Animatable<float, AnimationVector1D>(
            0f, TwoWayConverters.Float);

        var task = animatable.AnimateTo(
            100f,
            new TweenSpec<float>(durationMillis: 1000, easing: EasingFunctions.Linear),
            clock);

        await clock.AdvanceAsync(0, task);
        await clock.AdvanceAsync(400_000_000, task);
        Assert.Equal(40f, animatable.Value, 3);

        animatable.Stop();

        Assert.False(animatable.IsRunning);
        Assert.Equal(40f, animatable.Value, 3);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Fact]
    public async Task External_Cancellation_Stops_Animation()
    {
        var clock = new ManualFrameClock();
        var animatable = new Animatable<float, AnimationVector1D>(
            0f, TwoWayConverters.Float);
        using var cancellation = new System.Threading.CancellationTokenSource();

        var task = animatable.AnimateTo(
            100f,
            new TweenSpec<float>(durationMillis: 1000, easing: EasingFunctions.Linear),
            clock,
            cancellation.Token);

        await clock.AdvanceAsync(0, task);
        await clock.AdvanceAsync(200_000_000, task);
        Assert.Equal(20f, animatable.Value, 3);

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.False(animatable.IsRunning);
        Assert.Equal(20f, animatable.Value, 3);
    }

    [Fact]
    public async Task Starting_New_Animation_Cancels_Previous_One()
    {
        var clock = new ManualFrameClock();
        var animatable = new Animatable<float, AnimationVector1D>(
            0f, TwoWayConverters.Float);

        var first = animatable.AnimateTo(
            100f,
            new TweenSpec<float>(durationMillis: 1000, easing: EasingFunctions.Linear),
            clock);

        await clock.AdvanceAsync(0, first);
        await clock.AdvanceAsync(500_000_000, first);
        Assert.Equal(50f, animatable.Value, 3);

        var second = animatable.AnimateTo(
            0f,
            new TweenSpec<float>(durationMillis: 1000, easing: EasingFunctions.Linear),
            clock);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);

        await clock.AdvanceAsync(0, second);
        await clock.AdvanceAsync(500_000_000, second);

        Assert.Equal(25f, animatable.Value, 3);

        await clock.AdvanceAsync(500_000_000, second);
        await second;
        Assert.Equal(0f, animatable.Value, 3);
    }
}
