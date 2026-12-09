using Xunit;

namespace Reactor.Core.Tests;

public sealed class TransitionTests
{
    [Fact]
    public void Combined_Transition_Applies_To_Both_Sides()
    {
        var transition = Transition.Fade + Transition.Slide(TransitionEdge.Bottom, 24);

        Assert.Equal(transition, transition.GetEnterTransition());
        Assert.Equal(transition, transition.GetExitTransition());
    }

    [Fact]
    public void Enter_Only_Has_No_Exit_Side()
    {
        var transition = Transition.Enter(Transition.Fade);

        Assert.Equal(Transition.Fade, transition.GetEnterTransition());
        Assert.Null(transition.GetExitTransition());
    }

    [Fact]
    public void Exit_Only_Has_No_Enter_Side()
    {
        var transition = Transition.Exit(Transition.Slide(TransitionEdge.Left, 12));

        Assert.Null(transition.GetEnterTransition());
        Assert.Equal(Transition.Slide(TransitionEdge.Left, 12), transition.GetExitTransition());
    }

    [Fact]
    public void Asymmetric_Picks_Each_Side()
    {
        Transition transition = Transition.Fade | Transition.Scale(0.9f);

        Assert.Equal(Transition.Fade, transition.GetEnterTransition());
        Assert.Equal(Transition.Scale(0.9f), transition.GetExitTransition());
    }

    [Fact]
    public void Nested_Asymmetric_Inside_Combined_Extracts_Per_Side()
    {
        Transition transition = Transition.Fade + (Transition.Slide() | Transition.Scale(0.9f));

        Assert.Equal(
            Transition.Fade + Transition.Slide(),
            transition.GetEnterTransition());
        Assert.Equal(
            Transition.Fade + Transition.Scale(0.9f),
            transition.GetExitTransition());
    }

    [Fact]
    public void Exit_Duration_Comes_From_Spec()
    {
        var node = new EnterExitTransitionNode(
            Transition.Fade,
            new TweenSpec<float>(250, easing: EasingFunctions.Linear));

        Assert.Equal(250_000_000L, node.GetExitDurationNanos());
    }

    [Fact]
    public void Exit_Duration_Without_Spec_Is_Zero()
    {
        var node = new EnterExitTransitionNode(Transition.Fade);

        Assert.Equal(0, node.GetExitDurationNanos());
    }

    [Fact]
    public void Exit_Duration_For_Infinite_Spec_Is_Clamped()
    {
        var node = new EnterExitTransitionNode(
            Transition.Fade,
            new InfiniteRepeatableSpec<float>(
                new TweenSpec<float>(250, easing: EasingFunctions.Linear)));

        Assert.Equal(300_000_000L, node.GetExitDurationNanos());
    }
}
