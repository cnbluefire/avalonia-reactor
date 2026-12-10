using System;
using Avalonia.Rendering.Composition;
using Reactor.Core;
using Xunit;
using AvaloniaVector = global::Avalonia.Vector;

namespace Reactor.Rendering.Avalonia.Tests;

/// <summary>
/// 合成引用的渲染层契约：树同步把节点视觉绑给引用、摘除时解绑停播；
/// 目标直接启停关键帧动画（旋转绕视觉中心）；进度环绑定后走服务端无限旋转且中心点不被后续同步重置。
/// </summary>
public sealed class CompositionRefTests
{
    static CompositionRefTests() => TestPlatform.Initialize();

    [Fact]
    public void Target_StartInfiniteRotation_Sets_Center_Pivot_And_Stop_Clears_Active()
    {
        var visual = TestComposition.Compositor.CreateContainerVisual();
        visual.Size = new AvaloniaVector(40, 32);
        var target = new AvaloniaCompositionTarget(visual, TestComposition.Compositor);
        var reference = new CompositionRef { Target = target };

        reference.StartInfiniteRotation();

        Assert.True(target.IsRotationActive);
        Assert.Equal(20, visual.CenterPoint.X, 3);
        Assert.Equal(16, visual.CenterPoint.Y, 3);

        reference.StopAllAnimations();
        Assert.False(target.IsRotationActive);
    }

    [Fact]
    public void Target_Rejects_Unknown_Property_And_Spring_Spec()
    {
        var visual = TestComposition.Compositor.CreateContainerVisual();
        var target = new AvaloniaCompositionTarget(visual, TestComposition.Compositor);
        var frames = new[] { new CompositionKeyframe(0f, 0f) };

        Assert.Throws<ArgumentException>(() => target.StartAnimation("Bogus", frames));
        Assert.Throws<NotSupportedException>(
            () => target.StartAnimation("Opacity", frames, new SpringSpec<float>()));
        Assert.Throws<ArgumentException>(
            () => target.StartVectorAnimation("Opacity", Array.Empty<CompositionVectorKeyframe>()));
    }

    [Fact]
    public void Tree_Binds_CompositionRef_To_Node_Visual_And_Unbinds_When_Removed()
    {
        var (root, first, _) = BuildColumn();
        var reference = new CompositionRef();
        first.Modifiers.AddPinned(new CompositionRefModifierNode(reference));

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        Assert.True(reference.IsAttached);
        var target = Assert.IsType<AvaloniaCompositionTarget>(reference.Target);
        Assert.Same(tree.RootVisual!.Children[0].Visual, target.Visual);

        root.Children.Remove(first);
        tree.Update();

        Assert.False(reference.IsAttached);
    }

    [Fact]
    public void Tree_ProgressRing_Rotation_Pivot_Survives_Later_Syncs()
    {
        var progress = ProgressControl.Create(ProgressKind.Circular, null, null);
        var root = new ContainerNode(new ColumnLayout());
        root.Add(progress);
        root.Measure(Constraints.Tight(100, 50), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var state = ProgressControl.StateOf(progress);
        Assert.True(state.ForegroundRef!.IsAttached);

        // 首轮 Update 时引用尚未绑定（绑定在绘制之后），失效一帧让状态绘制期接入合成旋转。
        progress.InvalidateDraw();
        tree.Update();

        var target = Assert.IsType<AvaloniaCompositionTarget>(state.ForegroundRef.Target);
        Assert.True(target.IsRotationActive);
        // 前景弧子视觉（包装视觉的第一个子视觉）绕自身中心旋转。
        var visual = tree.RootVisual!.Children[0].Visual.Children[0];
        Assert.Equal(20, visual.CenterPoint.X, 3);
        Assert.Equal(20, visual.CenterPoint.Y, 3);

        // 无关的后续同步会先走常规变换复位：已绑定的合成旋转必须把中心点恢复回来。
        tree.Update();
        Assert.Equal(20, visual.CenterPoint.X, 3);
        Assert.Equal(20, visual.CenterPoint.Y, 3);

        // 收尾停播，避免无限动画留在共享合成器上。
        ProgressControl.Update(progress, 0.5f);
        Assert.False(target.IsRotationActive);
    }

    [Fact]
    public void Tree_LinearProgress_Indicators_Use_Composition_Translation()
    {
        var progress = ProgressControl.Create(ProgressKind.Linear, null, null);
        var root = new ContainerNode(new ColumnLayout());
        root.Add(progress);
        root.Measure(Constraints.Tight(200, 50), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var state = ProgressControl.StateOf(progress);
        Assert.True(state.Indicator1Ref!.IsAttached);
        Assert.True(state.Indicator2Ref!.IsAttached);

        // 首轮 Update 时引用在绘制后才绑定，失效一帧让绘制期接入服务端平移。
        progress.InvalidateDraw();
        tree.Update();

        var target1 = Assert.IsType<AvaloniaCompositionTarget>(state.Indicator1Ref.Target);
        var target2 = Assert.IsType<AvaloniaCompositionTarget>(state.Indicator2Ref.Target);
        Assert.True(target1.IsTranslationActive);
        Assert.True(target2.IsTranslationActive);

        ProgressControl.Update(progress, 0.5f);
        Assert.False(target1.IsTranslationActive);
        Assert.False(target2.IsTranslationActive);
    }

    static (ContainerNode Root, ContainerNode First, ContainerNode Second) BuildColumn()
    {
        var first = new ContainerNode(new FixedSize(20, 10));
        var second = new ContainerNode(new FixedSize(30, 15));
        var root = new ContainerNode(new ColumnLayout());
        root.Add(first, second);

        root.Measure(Constraints.Tight(100, 50), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        return (root, first, second);
    }
}
