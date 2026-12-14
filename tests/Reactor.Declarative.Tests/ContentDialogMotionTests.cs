using System;
using Avalonia.Animation.Easings;
using Reactor.Core;
using Reactor.Rendering.Avalonia;
using Reactor.Testing;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>ContentDialog 模板动效契约（ContentDialog_themeresources）：缩放入场 250ms / 退场 167ms，
/// 曲线均为 ControlFastOutSlowInKeySpline(0,0,0,1)；根不透明度 83ms Linear。
/// 用假组合视觉树只断言向组合发出的请求（通道、时长、曲线），不回读组合状态。</summary>
public sealed class ContentDialogMotionTests
{
    static FakeVisual Play(Transition side, AnimationSpec<float> spec, bool exiting)
    {
        var node = new ContainerNode(new FixedSize(200, 100));
        node.Modifiers.Add(new EnterExitTransitionNode(side, spec));
        node.Measure(Constraints.Loose(200, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        node.Exiting = exiting;

        var visual = new FakeVisual { Size = new global::Avalonia.Vector(200, 100) };
        _ = new TransitionVisualSync(new VisualAnimationBinder(new FakeVisualAnimationFactory()))
            .Update(node, visual, 1f, default, new global::Avalonia.Vector3D(1, 1, 1));
        return visual;
    }

    static void AssertSpline(IEasing? easing, double x1, double y1, double x2, double y2)
    {
        var spline = Assert.IsType<SplineEasing>(easing);
        Assert.Equal(x1, spline.X1, 3);
        Assert.Equal(y1, spline.Y1, 3);
        Assert.Equal(x2, spline.X2, 3);
        Assert.Equal(y2, spline.Y2, 3);
    }

    [Fact]
    public void Scale_In_Requests_250ms_ControlFastOutSlowIn()
    {
        var visual = Play(
            Transition.Enter(Transition.Scale(1.05f)), ContentDialogMotion.ScaleEnter, exiting: false);

        var animation = Assert.IsType<FakeVisualAnimation>(visual.LastAnimation("Scale"));
        Assert.Equal(TimeSpan.FromMilliseconds(250), animation.Duration);
        AssertSpline(animation.KeyFrames[0].Easing, 0, 0, 0, 1);
    }

    [Fact]
    public void Scale_Out_Requests_167ms_ControlFastOutSlowIn()
    {
        var visual = Play(
            Transition.Exit(Transition.Scale(1.05f)), ContentDialogMotion.ScaleExit, exiting: true);

        var animation = Assert.IsType<FakeVisualAnimation>(visual.LastAnimation("Scale"));
        Assert.Equal(TimeSpan.FromMilliseconds(167), animation.Duration);
        AssertSpline(animation.KeyFrames[^1].Easing, 0, 0, 0, 1);
    }

    [Fact]
    public void Root_Fade_Requests_83ms_Linear()
    {
        var enter = Play(Transition.Enter(Transition.Fade), ContentDialogMotion.Opacity, exiting: false);
        var enterAnimation = Assert.IsType<FakeVisualAnimation>(enter.LastAnimation("Opacity"));
        Assert.Equal(TimeSpan.FromMilliseconds(83), enterAnimation.Duration);
        Assert.IsType<LinearEasing>(enterAnimation.KeyFrames[0].Easing);

        var exit = Play(Transition.Exit(Transition.Fade), ContentDialogMotion.Opacity, exiting: true);
        var exitAnimation = Assert.IsType<FakeVisualAnimation>(exit.LastAnimation("Opacity"));
        Assert.Equal(TimeSpan.FromMilliseconds(83), exitAnimation.Duration);
        Assert.IsType<LinearEasing>(exitAnimation.KeyFrames[^1].Easing);
    }
}
