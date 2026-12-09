using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class StateTransitionTests
{
    [Fact]
    public async Task Transition_Retargets_From_Current_Value_And_Settles_State()
    {
        var clock = new ManualFrameClock();
        using var transition = new StateTransition<bool>(false, clock);

        var offset = transition.AnimateFloat(
            new TweenSpec<float>(durationMillis: 1000, easing: EasingFunctions.Linear),
            state => state ? 100f : 0f);

        Assert.Equal(0f, offset.Value, 3);
        Assert.False(transition.State);
        Assert.False(transition.IsRunning);

        transition.SetTargetState(true);
        Assert.True(transition.IsRunning);
        Assert.False(transition.State);

        await clock.AdvanceAsync(0, () => IsSettled(transition));
        await clock.AdvanceAsync(250_000_000, () => IsSettled(transition));
        Assert.Equal(25f, offset.Value, 3);

        await clock.AdvanceAsync(750_000_000, () => IsSettled(transition));

        Assert.Equal(100f, offset.Value, 3);
        Assert.False(transition.IsRunning);
        Assert.True(transition.State);
        Assert.True(transition.TargetState);
    }

    [Fact]
    public async Task Transition_Retarget_Mid_Flight_Starts_From_Current_Value()
    {
        var clock = new ManualFrameClock();
        using var transition = new StateTransition<int>(0, clock);

        var offset = transition.AnimateFloat(
            new TweenSpec<float>(durationMillis: 1000, easing: EasingFunctions.Linear),
            state => state switch
            {
                0 => 0f,
                1 => 100f,
                _ => 50f,
            });

        transition.SetTargetState(1);
        await clock.AdvanceAsync(0, () => IsSettled(transition));
        await clock.AdvanceAsync(250_000_000, () => IsSettled(transition));
        Assert.Equal(25f, offset.Value, 3);

        transition.SetTargetState(2);

        // 状态要等所有动画结算后才更新；目标已经切走。
        Assert.Equal(0, transition.State);
        Assert.Equal(2, transition.TargetState);

        // 新动画需要一帧锁定时钟起点。
        await clock.AdvanceAsync(0, () => IsSettled(transition));
        await clock.AdvanceAsync(250_000_000, () => IsSettled(transition));

        // 从 25 出发走 1 秒到 50，四分之一处是 31.25。
        Assert.Equal(31.25f, offset.Value, 2);

        await clock.AdvanceAsync(750_000_000, () => IsSettled(transition));

        Assert.Equal(50f, offset.Value, 3);
        Assert.Equal(2, transition.State);
        Assert.Equal(2, transition.TargetState);
    }

    [Fact]
    public async Task Transition_State_Updates_Only_After_All_Animations_Finish()
    {
        var clock = new ManualFrameClock();
        using var transition = new StateTransition<bool>(false, clock);

        var slow = transition.AnimateFloat(
            new TweenSpec<float>(durationMillis: 1000, easing: EasingFunctions.Linear),
            state => state ? 100f : 0f);
        var fast = transition.AnimateFloat(
            new TweenSpec<float>(durationMillis: 500, easing: EasingFunctions.Linear),
            state => state ? 50f : 0f);

        transition.SetTargetState(true);

        await clock.AdvanceAsync(0, () => IsSettled(transition));
        await clock.AdvanceAsync(500_000_000, () => IsSettled(transition));

        Assert.Equal(50f, slow.Value, 3);
        Assert.Equal(50f, fast.Value, 3);
        Assert.True(transition.IsRunning);
        Assert.False(transition.State);

        await clock.AdvanceAsync(500_000_000, () => IsSettled(transition));

        Assert.Equal(100f, slow.Value, 3);
        Assert.Equal(50f, fast.Value, 3);
        Assert.False(transition.IsRunning);
        Assert.True(transition.State);
    }

    [Fact]
    public void Transition_Without_Animations_Settles_Immediately()
    {
        var clock = new ManualFrameClock();
        using var transition = new StateTransition<int>(0, clock);

        transition.SetTargetState(1);

        Assert.Equal(1, transition.State);
        Assert.Equal(1, transition.TargetState);
        Assert.False(transition.IsRunning);
    }

    [Fact]
    public void Transition_Skips_Animation_When_Target_Value_Is_Unchanged()
    {
        var clock = new ManualFrameClock();
        using var transition = new StateTransition<int>(0, clock);
        var value = transition.AnimateFloat(
            new TweenSpec<float>(durationMillis: 1000),
            _ => 5f);

        transition.SetTargetState(1);

        Assert.Equal(5f, value.Value, 3);
        Assert.False(value.IsRunning);
        Assert.Equal(1, transition.State);
    }

    [Fact]
    public async Task Disposing_Transition_Stops_Animations_And_Keeps_Value()
    {
        var clock = new ManualFrameClock();
        var transition = new StateTransition<bool>(false, clock);
        var offset = transition.AnimateFloat(
            new TweenSpec<float>(durationMillis: 1000, easing: EasingFunctions.Linear),
            state => state ? 100f : 0f);

        transition.SetTargetState(true);
        await clock.AdvanceAsync(0, () => IsSettled(transition));
        await clock.AdvanceAsync(250_000_000, () => IsSettled(transition));
        Assert.Equal(25f, offset.Value, 3);

        transition.Dispose();

        Assert.False(transition.IsRunning);
        Assert.Equal(25f, offset.Value, 3);
    }

    private static bool IsSettled<T>(StateTransition<T> transition) =>
        !transition.IsRunning &&
        EqualityComparer<T>.Default.Equals(transition.State, transition.TargetState);
}
