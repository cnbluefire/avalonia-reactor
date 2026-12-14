using System;
using Reactor.Core;
using Reactor.Rendering.Avalonia;
using Reactor.Testing;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>
/// 过渡下发（假组合视觉树）：不建窗口、不建合成器、不做位置运算，也不回读组合状态。
/// 只断言我们向 composition 发出的请求：哪些通道起播、用的哪份规格、写入的变换枢轴。
/// 动画实际推进结果在 server 侧，client 不保证回写，本层不测。
/// </summary>
public sealed class TransitionVisualSyncTests
{
    static readonly TweenSpec<float> EnterScale250 = new(250);
    static readonly TweenSpec<float> ExitScale167 = new(167);
    static readonly TweenSpec<float> Fade83 = new(83, easing: EasingFunctions.Linear);

    static Node BuildNode(double width, double height, params EnterExitTransitionNode[] transitions)
    {
        var node = new ContainerNode(new FixedSize(width, height));
        foreach (var transition in transitions)
            node.Modifiers.Add(transition);

        node.Measure(Constraints.Loose(width, height), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        return node;
    }

    static (TransitionVisualSync Sync, FakeVisual Visual) Create()
    {
        var animations = new FakeVisualAnimationFactory();
        return (new TransitionVisualSync(new VisualAnimationBinder(animations)), new FakeVisual());
    }

    [Fact]
    public void Enter_Scale_Requests_Center_Pivot_And_Enter_Spec()
    {
        var node = BuildNode(200, 100,
            new EnterExitTransitionNode(
                Transition.Enter(Transition.Scale(1.05f)), EnterScale250));

        var (sync, visual) = Create();
        visual.Size = new global::Avalonia.Vector(200, 100);

        var state = sync.Update(node, visual, 1f, default, new global::Avalonia.Vector3D(1, 1, 1));

        Assert.True(state.Active);
        Assert.True(state.AffectsScale);

        var scale = visual.LastAnimation("Scale");
        Assert.NotNull(scale);
        Assert.Equal(TimeSpan.FromMilliseconds(250), scale!.Duration);

        // WinUI 模板 RenderTransformOrigin=0.5,0.5：下发的枢轴是视觉中心，不是左上角。
        var pivot = Assert.IsType<global::Avalonia.Vector3D>(visual.LastWrite("CenterPoint")!.Value!.Value);
        Assert.Equal(100f, pivot.X, 3);
        Assert.Equal(50f, pivot.Y, 3);
    }

    [Fact]
    public void Exit_Scale_Requests_Center_Pivot_And_Exit_Spec()
    {
        var node = BuildNode(200, 100,
            new EnterExitTransitionNode(
                Transition.Exit(Transition.Scale(1.05f)), ExitScale167));

        var (sync, visual) = Create();
        visual.Size = new global::Avalonia.Vector(200, 100);
        node.Exiting = true;

        var state = sync.Update(node, visual, 1f, default, new global::Avalonia.Vector3D(1, 1, 1));

        Assert.True(state.Active);
        Assert.True(state.AffectsScale);

        var scale = visual.LastAnimation("Scale");
        Assert.NotNull(scale);
        Assert.Equal(TimeSpan.FromMilliseconds(167), scale!.Duration);

        var pivot = Assert.IsType<global::Avalonia.Vector3D>(visual.LastWrite("CenterPoint")!.Value!.Value);
        Assert.Equal(100f, pivot.X, 3);
        Assert.Equal(50f, pivot.Y, 3);
    }

    /// <summary>
    /// ContentDialog 形：同一元素挂两个过渡节点（入场缩放 250ms / 退场缩放 167ms），
    /// 外层根另有独立的入场/退场淡入淡出（83ms）。回归点：旧实现只读第一个过渡节点，
    /// 退场节点与它自己的规格被静默忽略（退场缩放不请求、淡出用错时长）。
    /// </summary>
    [Fact]
    public void Separate_Enter_And_Exit_Nodes_Each_Use_Their_Own_Transition_And_Spec()
    {
        var node = BuildNode(200, 100,
            new EnterExitTransitionNode(Transition.Enter(Transition.Scale(1.05f)), EnterScale250),
            new EnterExitTransitionNode(Transition.Exit(Transition.Scale(1.05f)), ExitScale167),
            new EnterExitTransitionNode(Transition.Enter(Transition.Fade), Fade83),
            new EnterExitTransitionNode(Transition.Exit(Transition.Fade), Fade83));

        var (sync, visual) = Create();
        visual.Size = new global::Avalonia.Vector(200, 100);

        var enter = sync.Update(node, visual, 1f, default, new global::Avalonia.Vector3D(1, 1, 1));
        Assert.True(enter.AffectsScale);
        Assert.True(enter.AffectsOpacity);
        Assert.Equal(TimeSpan.FromMilliseconds(250), visual.LastAnimation("Scale")!.Duration);
        Assert.Equal(TimeSpan.FromMilliseconds(83), visual.LastAnimation("Opacity")!.Duration);

        node.Exiting = true;
        var exit = sync.Update(node, visual, 1f, default, new global::Avalonia.Vector3D(1, 1, 1));
        Assert.True(exit.AffectsScale);
        Assert.True(exit.AffectsOpacity);

        // 退场必须用退场节点自己的规格，不能被首节点（只有 Enter）吞掉。
        Assert.Equal(TimeSpan.FromMilliseconds(167), visual.LastAnimation("Scale")!.Duration);
        Assert.Equal(TimeSpan.FromMilliseconds(83), visual.LastAnimation("Opacity")!.Duration);
    }

    [Fact]
    public void Separate_Enter_And_Exit_Nodes_Exit_Spec_Is_Not_Dropped_On_First_Node_Only()
    {
        // 反向锁定：只有退场节点时也要能播（首节点没有 Enter 不再影响选择）。
        var node = BuildNode(120, 80,
            new EnterExitTransitionNode(Transition.Exit(Transition.Fade), Fade83));

        var (sync, visual) = Create();
        node.Exiting = true;

        sync.Update(node, visual, 1f, default, new global::Avalonia.Vector3D(1, 1, 1));

        var fade = visual.LastAnimation("Opacity");
        Assert.NotNull(fade);
        Assert.Equal(TimeSpan.FromMilliseconds(83), fade!.Duration);
    }
}
