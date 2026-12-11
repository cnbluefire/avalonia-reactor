using System;
using System.Threading;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class AnimationTests
{
    [Fact]
    public async Task Custom_Executor_Receives_AnimateTo_And_Completes_Value()
    {
        var clock = new ManualFrameClock();
        var animatable = new Animatable<float, AnimationVector1D>(0f, TwoWayConverters.Float);
        var executor = new RecordingExecutor();
        animatable.Executor = executor;

        var task = animatable.AnimateTo(
            5f,
            new TweenSpec<float>(durationMillis: 1000, easing: EasingFunctions.Linear),
            clock);

        await clock.AdvanceAsync(0, task);
        Assert.True(executor.Called);
        Assert.Equal(5f, executor.Target);

        await clock.AdvanceAsync(1_000_000_000, task);
        await task;

        Assert.Equal(5f, animatable.Value, 3);
        Assert.False(animatable.IsRunning);
    }

    [Fact]
    public async Task Bound_Clock_Drives_AnimateTo_Without_Clock_Argument()
    {
        var clock = new ManualFrameClock();
        var animatable = new Animatable<float, AnimationVector1D>(0f, TwoWayConverters.Float, clock);

        var task = animatable.AnimateTo(
            1f, new TweenSpec<float>(durationMillis: 1000, easing: EasingFunctions.Linear));

        await clock.AdvanceAsync(0, task);
        await clock.AdvanceAsync(1_000_000_000, task);
        await task;

        Assert.Equal(1f, animatable.Value, 3);
    }

    [Fact]
    public async Task No_Clock_Anywhere_Snaps_To_Target()
    {
        var animatable = new Animatable<float, AnimationVector1D>(0f, TwoWayConverters.Float);

        await animatable.AnimateTo(
            1f, new TweenSpec<float>(durationMillis: 1000, easing: EasingFunctions.Linear));

        Assert.Equal(1f, animatable.Value, 3);
        Assert.False(animatable.IsRunning);
    }

    [Fact]
    public async Task Explicit_InitialVelocity_Seeds_Spring_Start()
    {
        var clock = new ManualFrameClock();
        var animatable = new Animatable<float, AnimationVector1D>(0f, TwoWayConverters.Float, clock);

        // 反向初速：弹簧先向目标反方向运动再回摆（位置短暂为负），证明初速已注入起点状态。
        var task = animatable.AnimateTo(100f, new SpringSpec<float>(), initialVelocity: -500f);
        Assert.Equal(-500f, animatable.Velocity, 3);

        await clock.AdvanceAsync(0, task);
        // 确定性推进并等到值真正动起来（裸 Advance+Delay 在负载下续体未跑会误报）。
        await clock.AdvanceAsync(10_000_000, () => animatable.Value < 0f);
        Assert.True(animatable.Value < 0f, $"初速反向时应先负向位移，实际 {animatable.Value}");

        await clock.AdvanceAsync(2_000_000_000, task);
        await task;
        Assert.Equal(100f, animatable.Value, 3);
    }

    [Fact]
    public async Task Null_InitialVelocity_Inherits_Current_Velocity_Explicit_Zero_Overrides()
    {
        var clock = new ManualFrameClock();
        var animatable = new Animatable<float, AnimationVector1D>(0f, TwoWayConverters.Float, clock);

        var task = animatable.AnimateTo(100f, new SpringSpec<float>());
        await clock.AdvanceAsync(0, task);
        // 确定性推进并等到速度真正建立（裸 Advance+Delay 在负载下续体未跑会误报）。
        await clock.AdvanceAsync(50_000_000, () => animatable.Velocity > 0f);
        var inherited = animatable.Velocity;
        Assert.True(inherited > 0f, $"飞行中应有正速度，实际 {inherited}");

        // 不传初速：重定向保留当前速度（转向无缝）。
        var retargeted = animatable.AnimateTo(0f, new SpringSpec<float>());
        Assert.Equal(inherited, animatable.Velocity, 3);

        // 显式 0：覆盖为静止起步（与继承严格区分）。
        var zeroed = animatable.AnimateTo(100f, new SpringSpec<float>(), initialVelocity: 0f);
        Assert.Equal(0f, animatable.Velocity, 3);

        await clock.AdvanceAsync(0, zeroed);
        await clock.AdvanceAsync(2_000_000_000, zeroed);
        await zeroed;
        Assert.Equal(100f, animatable.Value, 3);
        _ = retargeted;
    }

    private sealed class RecordingExecutor : IAnimationExecutor
    {
        public bool Called { get; private set; }

        public float Target { get; private set; } = float.NaN;

        public async Task ExecuteAsync<T, V>(
            Animatable<T, V> animatable,
            T target,
            AnimationSpec<T> spec,
            MonotonicFrameClock clock,
            CancellationToken cancellationToken)
            where V : AnimationVector
        {
            Called = true;
            Target = target is float f ? f : float.NaN;
            await clock.WithFrameNanos(time => time, cancellationToken);
            animatable.SetFromDriver(target, (V)animatable.VelocityVectorInternal.NewVector());
        }
    }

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

    [Fact]
    public void Spring_CriticalDamping_Settles_Without_Overshoot()
    {
        var spec = new SpringSpec<float>(dampingRatio: 1f, stiffness: 100f)
            .Vectorize(TwoWayConverters.Float);
        var start = new AnimationVector1D(0f);
        var target = new AnimationVector1D(1f);
        var zero = new AnimationVector1D(0f);

        var duration = spec.GetDurationNanos(start, target, zero);
        Assert.True(duration > 0 && duration < long.MaxValue);

        // 全程不超过目标，且在时刻序列上单调不减。
        var previous = float.NegativeInfinity;
        for (long t = 0; t <= duration; t += duration / 20)
        {
            var value = spec.GetValueFromNanos(t, start, target, zero)[0];
            Assert.True(value <= 1.001f, $"t={t} value={value} 过冲");
            Assert.True(value >= previous, $"t={t} value={value} 非单调（前值 {previous}）");
            previous = value;
        }

        Assert.True(Math.Abs(spec.GetValueFromNanos(duration, start, target, zero)[0] - 1f) <= 0.011f);
    }

    [Fact]
    public void Spring_Underdamped_Overshoots_Then_Settles()
    {
        var spec = new SpringSpec<float>(dampingRatio: 0.3f, stiffness: 100f)
            .Vectorize(TwoWayConverters.Float);
        var start = new AnimationVector1D(0f);
        var target = new AnimationVector1D(1f);
        var zero = new AnimationVector1D(0f);

        var duration = spec.GetDurationNanos(start, target, zero);
        Assert.True(duration > 0 && duration < long.MaxValue);

        var overshot = false;
        for (long t = 0; t <= duration; t += duration / 100)
        {
            if (spec.GetValueFromNanos(t, start, target, zero)[0] > 1.001f)
                overshot = true;
        }

        Assert.True(overshot, "欠阻尼弹簧应有过冲");
        Assert.True(Math.Abs(spec.GetValueFromNanos(duration, start, target, zero)[0] - 1f) <= 0.011f);
    }

    [Fact]
    public async Task Spring_AnimateTo_Completes_At_Target()
    {
        var clock = new ManualFrameClock();
        var animatable = new Animatable<float, AnimationVector1D>(0f, TwoWayConverters.Float);

        var task = animatable.AnimateTo(
            1f,
            new SpringSpec<float>(dampingRatio: 1f, stiffness: 200f),
            clock);

        await clock.AdvanceAsync(0, task);
        Assert.True(animatable.IsRunning);

        for (var i = 0; i < 40 && animatable.IsRunning; i++)
            await clock.AdvanceAsync(100_000_000, task);

        await task;
        Assert.Equal(1f, animatable.Value, 3);
        Assert.False(animatable.IsRunning);
    }

    [Fact]
    public void Repeatable_Restart_Two_Iterations_Ends_At_Target()
    {
        var inner = new TweenSpec<float>(durationMillis: 1000, easing: EasingFunctions.Linear);
        var spec = new RepeatableSpec<float>(2, inner).Vectorize(TwoWayConverters.Float);
        var start = new AnimationVector1D(0f);
        var target = new AnimationVector1D(10f);
        var zero = new AnimationVector1D(0f);

        Assert.Equal(2_000_000_000, spec.GetDurationNanos(start, target, zero));
        Assert.Equal(5f, spec.GetValueFromNanos(500_000_000, start, target, zero)[0], 3);
        // 第二轮中点：重启后再次走到一半。
        Assert.Equal(5f, spec.GetValueFromNanos(1_500_000_000, start, target, zero)[0], 3);
        Assert.Equal(10f, spec.GetValueFromNanos(2_000_000_000, start, target, zero)[0], 3);
    }

    [Fact]
    public void Repeatable_Reverse_Two_Iterations_Ends_Back_At_Start()
    {
        var inner = new TweenSpec<float>(durationMillis: 1000, easing: EasingFunctions.Linear);
        var spec = new RepeatableSpec<float>(2, inner, RepeatMode.Reverse).Vectorize(TwoWayConverters.Float);
        var start = new AnimationVector1D(0f);
        var target = new AnimationVector1D(10f);
        var zero = new AnimationVector1D(0f);

        // 第一轮中点上升、第二轮中点回落到同一中间值，终点回到起点。
        Assert.Equal(5f, spec.GetValueFromNanos(500_000_000, start, target, zero)[0], 3);
        Assert.Equal(5f, spec.GetValueFromNanos(1_500_000_000, start, target, zero)[0], 3);
        Assert.Equal(0f, spec.GetValueFromNanos(2_000_000_000, start, target, zero)[0], 3);
        Assert.True(spec.GetVelocityFromNanos(500_000_000, start, target, zero)[0] > 0);
        Assert.True(spec.GetVelocityFromNanos(1_500_000_000, start, target, zero)[0] < 0);
    }

    [Fact]
    public void InfiniteRepeatable_Never_Completes_And_Oscillates()
    {
        var inner = new TweenSpec<float>(durationMillis: 1000, easing: EasingFunctions.Linear);
        var spec = new InfiniteRepeatableSpec<float>(inner, RepeatMode.Reverse).Vectorize(TwoWayConverters.Float);
        var start = new AnimationVector1D(0f);
        var target = new AnimationVector1D(10f);
        var zero = new AnimationVector1D(0f);

        Assert.Equal(long.MaxValue, spec.GetDurationNanos(start, target, zero));
        Assert.Equal(0f, spec.GetValueFromNanos(2_000_000_000, start, target, zero)[0], 3);
        Assert.Equal(5f, spec.GetValueFromNanos(2_500_000_000, start, target, zero)[0], 3);
    }
}
