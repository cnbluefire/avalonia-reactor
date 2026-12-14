using System;
using System.Numerics;
using System.Reflection;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Reactor.Core;
using Xunit;
using AvaloniaVector3D = global::Avalonia.Vector3D;

namespace Reactor.Rendering.Avalonia.Tests;

public sealed class CompositionNodeVisualTests
{
    static CompositionNodeVisualTests() => TestPlatform.Initialize();

    [Fact]
    public void Update_Creates_One_Visual_Per_Node_With_Size_And_Offset()
    {
        TestComposition.Run(() => {
        var (root, first, second) = BuildColumn();

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var rootVisual = Assert.IsType<CompositionNodeVisual>(tree.RootVisual);
        Assert.Equal(100, rootVisual.Visual.Size.X, 3);
        Assert.Equal(50, rootVisual.Visual.Size.Y, 3);
        Assert.Equal(0, rootVisual.Visual.Offset.X, 3);
        Assert.Equal(0, rootVisual.Visual.Offset.Y, 3);

        Assert.Equal(2, rootVisual.Children.Count);
        var firstVisual = rootVisual.Children[0];
        var secondVisual = rootVisual.Children[1];

        Assert.Same(first, firstVisual.Node);
        Assert.Same(second, secondVisual.Node);

        Assert.Equal(20, firstVisual.Visual.Size.X, 3);
        Assert.Equal(10, firstVisual.Visual.Size.Y, 3);
        Assert.Equal(0, firstVisual.Visual.Offset.Y, 3);

        Assert.Equal(30, secondVisual.Visual.Size.X, 3);
        Assert.Equal(15, secondVisual.Visual.Size.Y, 3);
        Assert.Equal(10, secondVisual.Visual.Offset.Y, 3);
        });
    }

    [Fact]
    public void Update_Reorders_Children_By_ZIndex()
    {
        TestComposition.Run(() => {
        var (root, first, second) = BuildColumn();

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        first.ZIndex = 5;
        tree.Update();

        var rootVisual = tree.RootVisual!;
        Assert.Same(second, rootVisual.Children[0].Node);
        Assert.Same(first, rootVisual.Children[1].Node);
        });
    }

    [Fact]
    public void Update_Reuses_Visuals_Across_Frames()
    {
        TestComposition.Run(() => {
        var (root, first, _) = BuildColumn();

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var rootVisual = tree.RootVisual!;
        var firstVisual = rootVisual.Children[0];

        first.InvalidateDraw();
        tree.Update();

        Assert.Same(rootVisual, tree.RootVisual);
        Assert.Same(firstVisual, tree.RootVisual!.Children[0]);
        });
    }

    [Fact]
    public void Update_Skips_Clean_Subtree_Until_Invalidated()
    {
        TestComposition.Run(() => {
        var (root, first, _) = BuildColumn();

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var firstVisual = tree.RootVisual!.Children[0];
        // 毒化视觉偏移：干净子树被剪枝时 UpdateVisual 不应跑，毒值保留。
        firstVisual.Visual.Offset = new AvaloniaVector3D(999, 999, 0);
        tree.Update();
        Assert.Equal(999, firstVisual.Visual.Offset.X, 3);

        // 失效后恢复同步。
        first.InvalidateDraw();
        tree.Update();
        Assert.Equal(first.RelativePosition.X, firstVisual.Visual.Offset.X, 3);
        Assert.Equal(first.RelativePosition.Y, firstVisual.Visual.Offset.Y, 3);
        });
    }

    [Fact]
    public void Update_Syncs_Placement_Change_Without_InvalidateCall()
    {
        TestComposition.Run(() => {
        var (root, _, _) = BuildColumn();

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var rootVisual = tree.RootVisual!;
        rootVisual.Visual.Offset = new AvaloniaVector3D(999, 999, 0);

        // 只摆放移位、无任何失效调用：摆放变化本身应让根视觉重新同步偏移。
        root.Place(new Point(10, 20));
        tree.Update();

        Assert.Equal(10, rootVisual.Visual.Offset.X, 3);
        Assert.Equal(20, rootVisual.Visual.Offset.Y, 3);
        });
    }

    [Fact]
    public void Update_Prunes_Removed_Children()
    {
        TestComposition.Run(() => {
        var (root, _, second) = BuildColumn();

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();
        Assert.Equal(2, tree.RootVisual!.Children.Count);

        root.Children.Remove(second);
        tree.Update();

        Assert.Single(tree.RootVisual!.Children);
        Assert.Single(tree.RootVisual!.Visual.Children);
        });
    }

    [Fact]
    public void Update_Prunes_Child_But_Keeps_Overlay_Visual()
    {
        TestComposition.Run(() => {
        var (root, first, second) = BuildColumn();
        first.Modifiers.Add(new Border(Color.FromRgb(200, 200, 200)));

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var rootVisual = tree.RootVisual!;
        var firstVisual = rootVisual.Children[0];
        var overlay = firstVisual.OverlayVisual;
        Assert.NotNull(overlay);

        root.Children.Remove(second);
        tree.Update();

        Assert.Single(rootVisual.Children);
        Assert.Same(overlay, Assert.Single(firstVisual.Visual.Children));
        });
    }

    [Fact]
    public void Update_Records_Self_Content_Only_When_Invalid()
    {
        TestComposition.Run(() => {
        var (root, first, _) = BuildColumn();
        var counter = new CountingModifier();
        first.Modifiers.Add(counter);

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        Assert.Equal(1, counter.DrawCount);
        Assert.True(first.IsSelfDrawValid);

        tree.Update();
        Assert.Equal(1, counter.DrawCount);

        first.InvalidateDraw();
        tree.Update();

        Assert.Equal(2, counter.DrawCount);
        Assert.True(first.IsSelfDrawValid);
        });
    }

    [Fact]
    public void Update_Creates_Overlay_Visual_For_Post_Content_Draws()
    {
        TestComposition.Run(() => {
        var (root, first, second) = BuildColumn();
        first.Modifiers.Add(new Border(Color.FromRgb(200, 200, 200)));

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var firstVisual = tree.RootVisual!.Children[0];
        var secondVisual = tree.RootVisual!.Children[1];

        Assert.NotNull(firstVisual.OverlayVisual);
        Assert.Contains(firstVisual.OverlayVisual, firstVisual.Visual.Children);
        Assert.Equal(
            firstVisual.Visual.Children.Count - 1,
            firstVisual.Visual.Children.IndexOf(firstVisual.OverlayVisual!));

        // 没有内容后绘制的节点不应付出覆盖视觉的成本。
        Assert.Null(secondVisual.OverlayVisual);
        });
    }

    [Fact]
    public void Update_Maps_Inset_Clip_To_Local_Geometry()
    {
        TestComposition.Run(() => {
        var (root, first, _) = BuildColumn();
        first.Modifiers.Add(new Clip(Thickness.All(2)));

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var visual = tree.RootVisual!.Children[0].ClipVisuals[0];
        Assert.True(visual.ClipToBounds);

        var bounds = GetClipBounds(visual);
        Assert.NotNull(bounds);

        // 本地坐标 (0,0,20,10) 向内收 2，得到 (2,2,16,6)。
        Assert.Equal(2, bounds.Value.X, 3);
        Assert.Equal(2, bounds.Value.Y, 3);
        Assert.Equal(16, bounds.Value.Width, 3);
        Assert.Equal(6, bounds.Value.Height, 3);

        Assert.True(ClipContains(visual, 3, 3));
        Assert.False(ClipContains(visual, 1, 1));
        });
    }

    [Fact]
    public void Update_Maps_Rounded_Clip_And_Cuts_Corners()
    {
        TestComposition.Run(() => {
        var (root, first, _) = BuildColumn();
        first.Modifiers.Add(new Clip(radius: CornerRadius.All(4)));

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var visual = tree.RootVisual!.Children[0].ClipVisuals[0];
        Assert.NotNull(GetClipBounds(visual));

        // 四个角被圆弧切掉：左上角附近在圆外，中心在圆内。
        Assert.False(ClipContains(visual, 1, 1));
        Assert.True(ClipContains(visual, 10, 5));
        Assert.True(ClipContains(visual, 2.5, 2.5));
        });
    }

    [Fact]
    public void Update_Reuses_Clip_Geometry_Until_Clip_Changes()
    {
        TestComposition.Run(() => {
        var (root, first, _) = BuildColumn();
        var clip = new Clip(Thickness.All(2));
        first.Modifiers.Add(clip);

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var visual = tree.RootVisual!.Children[0].ClipVisuals[0];
        var firstGeometry = CompositionClipMapper.GetClipIdentity(visual);
        Assert.NotNull(firstGeometry);

        tree.Update();
        Assert.Same(firstGeometry, CompositionClipMapper.GetClipIdentity(visual));

        clip.Insets = Thickness.All(3);
        tree.Update();

        var updated = CompositionClipMapper.GetClipIdentity(visual);
        Assert.NotNull(updated);
        Assert.NotSame(firstGeometry, updated);
        Assert.Equal(3, GetClipBounds(visual)!.Value.X, 3);
        });
    }

    [Fact]
    public void Update_Clears_Clip_Geometry_When_Clip_Becomes_Full_Or_Is_Removed()
    {
        TestComposition.Run(() => {
        var (root, first, _) = BuildColumn();
        var clip = new Clip(Thickness.All(2), CornerRadius.All(3));
        first.Modifiers.Add(clip);

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var visual = tree.RootVisual!.Children[0].ClipVisuals[0];
        Assert.NotNull(GetClipBounds(visual));

        // 内缩和圆角都归零后，矩形 bool 裁剪已经足够，显式几何应被清空。
        clip.Insets = Thickness.Zero;
        clip.Radius = CornerRadius.Zero;
        tree.Update();

        Assert.Null(GetClipBounds(visual));
        Assert.True(visual.ClipToBounds);

        first.Modifiers.Remove(clip);
        tree.Update();

        var nodeVisual = tree.RootVisual!.Children[0];
        Assert.Empty(nodeVisual.ClipVisuals);
        Assert.Null(GetClipBounds(nodeVisual.Visual));
        Assert.False(nodeVisual.Visual.ClipToBounds);
        });
    }

    [Fact]
    public void Update_Moves_Self_Content_Into_Content_Visual_Only_While_Clip_Exists()
    {
        TestComposition.Run(() => {
        var (root, first, _) = BuildColumn();
        first.Modifiers.Add(new Background(Color.FromRgb(1, 2, 3)));

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var nodeVisual = tree.RootVisual!.Children[0];
        Assert.Empty(nodeVisual.ClipVisuals);

        // 没有 clip 时自内容仍由主视觉承载，不创建内容视觉。
        Assert.Empty(nodeVisual.Visual.Children);

        var clip = new Clip(Thickness.All(2));
        first.Modifiers.Add(clip);
        tree.Update();

        // 出现 clip 后，自内容移到单独的内容视觉，后面才是 clip 容器。
        var contentVisual = Assert.Single(nodeVisual.ClipVisuals);
        Assert.Equal(2, nodeVisual.Visual.Children.Count);
        Assert.IsType<CompositionCustomVisual>(nodeVisual.Visual.Children[0]);
        Assert.Same(contentVisual, nodeVisual.Visual.Children[1]);

        first.Modifiers.Remove(clip);
        tree.Update();

        // 移除 clip 后回到单主视觉，内容视觉和 clip 容器都被摘掉。
        Assert.Empty(nodeVisual.ClipVisuals);
        Assert.Empty(nodeVisual.Visual.Children);
        });
    }

    [Fact]
    public void Update_Clip_With_Empty_Rect_Contains_No_Point()
    {
        TestComposition.Run(() => {
        var (root, first, _) = BuildColumn();
        first.Modifiers.Add(new Clip(Thickness.All(100)));

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var visual = tree.RootVisual!.Children[0].ClipVisuals[0];
        Assert.NotNull(GetClipBounds(visual));
        Assert.False(ClipContains(visual, 10, 5));
        });
    }

    [Fact]
    public void Update_Supports_Different_Radius_Per_Corner()
    {
        TestComposition.Run(() => {
        var (root, first, _) = BuildColumn();
        first.Modifiers.Add(new Clip(radius: new CornerRadius(4, 0, 0, 0)));

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var visual = tree.RootVisual!.Children[0].ClipVisuals[0];

        // 只有左上角是圆角；其他三个角保持直角。
        Assert.False(ClipContains(visual, 1, 1));
        Assert.True(ClipContains(visual, 19, 1));
        Assert.True(ClipContains(visual, 19, 9));
        Assert.True(ClipContains(visual, 1, 9));
        });
    }

    [Fact]
    public void Update_Clip_Inside_Padding_Clips_Content_Rect()
    {
        TestComposition.Run(() => {
        var node = BuildPaddedNode(n =>
        {
            n.Modifiers.Add(new PaddingModifierNode(Thickness.All(4)));
            n.Modifiers.Add(new Clip(Thickness.All(2)));
        });

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(node);
        tree.Update();

        var visual = tree.RootVisual!.ClipVisuals[0];
        var bounds = GetClipBounds(visual);

        // 节点 28x18，内容区在 (4,4,20,10)；内缩 2 后是 (6,6,16,6)。
        // padding 在 clip 前面，clip 的空间就是内容区，因此裁到内容区而不是整节点。
        Assert.NotNull(bounds);
        Assert.Equal(6, bounds.Value.X, 3);
        Assert.Equal(6, bounds.Value.Y, 3);
        Assert.Equal(16, bounds.Value.Width, 3);
        Assert.Equal(6, bounds.Value.Height, 3);

        Assert.True(ClipContains(visual, 7, 7));
        Assert.False(ClipContains(visual, 5, 5));
        });
    }

    [Fact]
    public void Update_Clip_Outside_Padding_Clips_Full_Node()
    {
        TestComposition.Run(() => {
        var node = BuildPaddedNode(n =>
        {
            n.Modifiers.Add(new Clip(Thickness.All(2)));
            n.Modifiers.Add(new PaddingModifierNode(Thickness.All(4)));
        });

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(node);
        tree.Update();

        var visual = tree.RootVisual!.ClipVisuals[0];
        var bounds = GetClipBounds(visual);

        // clip 在外：先裁整个 (0,0,28,18)，再内缩 2。
        Assert.NotNull(bounds);
        Assert.Equal(2, bounds.Value.X, 3);
        Assert.Equal(2, bounds.Value.Y, 3);
        Assert.Equal(24, bounds.Value.Width, 3);
        Assert.Equal(14, bounds.Value.Height, 3);
        });
    }

    [Fact]
    public void Update_Zero_Inset_Clip_Inside_Padding_Does_Not_Fall_Back_To_ClipToBounds()
    {
        TestComposition.Run(() => {
        var node = BuildPaddedNode(n =>
        {
            n.Modifiers.Add(new PaddingModifierNode(Thickness.All(4)));
            n.Modifiers.Add(new Clip());
        });

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(node);
        tree.Update();

        var visual = tree.RootVisual!.ClipVisuals[0];
        var bounds = GetClipBounds(visual);

        // 没有内缩/圆角也不能退化成整节点裁剪：内容区仍要显式裁剪。
        Assert.NotNull(bounds);
        Assert.Equal(4, bounds.Value.X, 3);
        Assert.Equal(4, bounds.Value.Y, 3);
        Assert.Equal(20, bounds.Value.Width, 3);
        Assert.Equal(10, bounds.Value.Height, 3);

        Assert.True(ClipContains(visual, 5, 5));
        Assert.False(ClipContains(visual, 1, 1));
        });
    }

    [Fact]
    public void Update_With_Layer_Animation_Writes_Final_Base_Value_Immediately()
    {
        TestComposition.Run(() => {
        var (root, first, _) = BuildColumn();
        first.Modifiers.Add(new VisualProperties
        {
            Opacity = 0.4,
            OpacityTransition = new TweenSpec<float>(durationMillis: 600, easing: EasingFunctions.Linear),
        });
        first.Opacity = 1;

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var visual = tree.RootVisual!.Children[0].Visual;

        // 终值先行：动画在服务端播的同时，基础属性已经是终值，停播无缝。
        Assert.Equal(0.4, visual.Opacity, 3);
        });
    }

    [Fact]
    public void Update_With_Axis_Transitions_Writes_Final_Base_Values()
    {
        TestComposition.Run(() => {
        var (root, first, _) = BuildColumn();
        first.Modifiers.Add(new VisualProperties
        {
            ScaleX = 2,
            ScaleY = 3,
            ScaleXTransition = new TweenSpec<float>(100, easing: EasingFunctions.Linear),
            ScaleYTransition = new TweenSpec<float>(600, easing: EasingFunctions.Linear),
        });

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var visual = tree.RootVisual!.Children[0].Visual;

        // 双轴异速合成：基础值仍终值先行（动画在服务端按各自窗口补间）。
        Assert.Equal(2, visual.Scale.X, 3);
        Assert.Equal(3, visual.Scale.Y, 3);
        });
    }

    [Fact]
    public void VisualAnimationBinder_Maps_Known_Easings_And_Rejects_Custom()
    {
        TestComposition.Run(() => {
        Assert.NotNull(VisualAnimationBinder.MapEasing(EasingFunctions.Linear));
        Assert.NotNull(VisualAnimationBinder.MapEasing(EasingFunctions.EaseInOut));
        Assert.NotNull(VisualAnimationBinder.MapEasing(EasingFunctions.FastOutSlowIn));
        Assert.Null(VisualAnimationBinder.MapEasing(EasingFunctions.CubicBezier(0.1f, 0.2f, 0.3f, 0.4f)));
        });
    }

    [Fact]
    public void Update_With_Enter_Transition_Writes_Natural_Base_Value()
    {
        TestComposition.Run(() => {
        var (root, first, _) = BuildColumn();
        first.Opacity = 0.8;
        first.Modifiers.Add(new EnterExitTransitionNode(
            Transition.Fade + Transition.Slide(TransitionEdge.Bottom, 24),
            new TweenSpec<float>(300, easing: EasingFunctions.Linear)));

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var visual = tree.RootVisual!.Children[0].Visual;

        // 终值先行：入场动画在服务端从离场态播回，基础属性一开始就是自然值。
        Assert.Equal(0.8, visual.Opacity, 3);
        Assert.Equal(0, visual.Translation.Y, 3);

        // 第二次同步不能把正在播的过渡动画打掉（立即路径的 Stop 应被跳过）。
        tree.Update();
        Assert.Equal(0.8, visual.Opacity, 3);
        Assert.Equal(0, visual.Translation.Y, 3);
        });
    }

    [Fact]
    public void Binder_PlayEnter_And_PlayExit_Write_Expected_Base_Values()
    {
        TestComposition.Run(() => {
        var compositor = TestComposition.Compositor;
        var visual = compositor.CreateContainerVisual();
        var binder = new VisualAnimationBinder(new AvaloniaVisualAnimationFactory(compositor));
        // 绑定器只认最小视觉面；适配器直写底层视觉，断言仍读真实视觉属性。
        var animated = new AvaloniaAnimatedVisual(visual);
        var tween = new TweenSpec<float>(300, easing: EasingFunctions.Linear);
        var naturalTranslation = new global::Avalonia.Vector3D(5, 7, 0);
        var naturalScale = new global::Avalonia.Vector3D(2, 3, 1);
        var transition = Transition.Fade + Transition.Slide(TransitionEdge.Bottom, 24) + Transition.Scale(0.5f);

        Assert.True(binder.PlayEnter(animated, transition, tween, 0.8f, naturalTranslation, naturalScale));
        Assert.Equal(0.8, visual.Opacity, 3);
        Assert.Equal(5, visual.Translation.X, 3);
        Assert.Equal(7, visual.Translation.Y, 3);
        Assert.Equal(2, visual.Scale.X, 3);
        Assert.Equal(3, visual.Scale.Y, 3);

        Assert.True(binder.PlayExit(animated, transition, tween, 0.8f, naturalTranslation, naturalScale));
        Assert.Equal(0, visual.Opacity, 3);
        Assert.Equal(5, visual.Translation.X, 3);
        Assert.Equal(31, visual.Translation.Y, 3);
        Assert.Equal(1, visual.Scale.X, 3);
        Assert.Equal(1.5, visual.Scale.Y, 3);

        // 无规格按立即生效：不启动动画，返回 false 由调用方走自然值路径。
        Assert.False(binder.PlayEnter(
            animated, Transition.Fade, null, 1f, default, new global::Avalonia.Vector3D(1, 1, 1)));
        });
    }

    [Fact]
    public void Binder_Accumulate_Folds_Combined_And_Asymmetric()
    {
        TestComposition.Run(() => {
        var combined = VisualAnimationBinder.Accumulate(
            Transition.Fade + Transition.Slide(TransitionEdge.Left, 10) + Transition.Scale(0.5f),
            entering: true);
        Assert.True(combined.OpacityFactor == 0f);
        Assert.Equal(-10, combined.TranslationDelta.X, 3);
        Assert.Equal(0, combined.TranslationDelta.Y, 3);
        Assert.Equal(0.5f, combined.ScaleFactor);

        Transition asymmetric = Transition.Fade | Transition.Slide(TransitionEdge.Top, 8);
        Assert.True(VisualAnimationBinder.Accumulate(asymmetric, entering: true).OpacityFactor == 0f);
        Assert.Equal(0, VisualAnimationBinder.Accumulate(asymmetric, entering: true).TranslationDelta.Y, 3);
        Assert.Equal(-8, VisualAnimationBinder.Accumulate(asymmetric, entering: false).TranslationDelta.Y, 3);
        });
    }

    [Fact]
    public void Binder_Split_Sets_Pivot_Row_And_Vertical_Scale()
    {
        TestComposition.Run(() => {
        var combined = VisualAnimationBinder.Accumulate(Transition.Split(0.25, 0.2f), entering: true);
        Assert.Equal(1f, combined.ScaleFactor);
        Assert.Equal(0.2f, combined.ScaleFactorY);
        Assert.Equal(0.25, combined.SplitPivotFractionY!.Value, 3);

        var compositor = TestComposition.Compositor;
        var visual = compositor.CreateContainerVisual();
        visual.Size = new global::Avalonia.Vector(80, 200);
        var binder = new VisualAnimationBinder(new AvaloniaVisualAnimationFactory(compositor));
        var animated = new AvaloniaAnimatedVisual(visual);
        var tween = new TweenSpec<float>(167, easing: EasingFunctions.Linear);

        Assert.True(binder.PlayEnter(
            animated, Transition.Split(0.25, 0.2f), tween, 1f, default,
            new global::Avalonia.Vector3D(1, 1, 1)));
        // 枢轴行 = 0.25 × 高 200 = 50，且只有竖向缩放在播（横向自然值不变）。
        Assert.Equal(50, visual.CenterPoint.Y, 3);
        Assert.Equal(1, visual.Scale.X, 3);
        Assert.Equal(1, visual.Scale.Y, 3);
        });
    }

    [Fact]
    public void Binder_Configure_Applies_Spec_Delay_As_BeforeDelay()
    {
        TestComposition.Run(() => {
        // 延时淡入（如阴影：先等展示动画播完再浮现）靠规格 Delay + 按首帧行为，
        // 延迟期内保持入场起始值（0）而非自然值，否则延时形同虚设。
        // 走真实适配器：断言仍落在 Avalonia 关键帧动画本体上。
        var animation = new AvaloniaVisualAnimation(
            TestComposition.Compositor.CreateScalarKeyFrameAnimation());
        VisualAnimationBinder.Configure(
            animation,
            new VisualAnimationBinder.Resolved(new TweenSpec<float>(200, 250), 1, false, false));

        Assert.Equal(TimeSpan.FromMilliseconds(250), animation.Animation.DelayTime);
        Assert.Equal(
            global::Avalonia.Rendering.Composition.Animations.AnimationDelayBehavior.SetInitialValueBeforeDelay,
            animation.Animation.DelayBehavior);
        });
    }

    [Fact]
    public void Update_Maps_Clip_Opacity_Visibility_And_Layer_Transform()
    {
        TestComposition.Run(() => {
        var (root, first, _) = BuildColumn();
        first.Modifiers.Add(new Clip());
        first.Modifiers.Add(new VisualProperties
        {
            Opacity = 0.5,
            TranslationX = 3, TranslationY = 4,
        });
        first.Opacity = 0.5;

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var nodeVisual = tree.RootVisual!.Children[0];

        // 裁剪交给 clip 容器；opacity 和 layer 变换留在根视觉上，
        // 这样覆盖内容和子节点都统一继承同一份变换。
        Assert.True(nodeVisual.ClipVisuals[0].ClipToBounds);
        Assert.Equal(0.25, nodeVisual.Visual.Opacity, 3);
        Assert.True(nodeVisual.Visual.Visible);
        Assert.Equal(3, nodeVisual.Visual.Translation.X, 3);
        Assert.Equal(4, nodeVisual.Visual.Translation.Y, 3);

        first.IsVisible = false;
        tree.Update();
        Assert.False(nodeVisual.Visual.Visible);
        Assert.False(nodeVisual.ClipVisuals[0].Visible);
        });
    }

    [Fact]
    public void Update_Bakes_Default_Center_TransformOrigin_Into_Matrix()
    {
        TestComposition.Run(() => {
        var (root, first, _) = BuildColumn();
        first.Modifiers.Add(new VisualProperties
        {
            ScaleX = 2, ScaleY = 2,
        });

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var visual = tree.RootVisual!.Children[0].Visual;

        // 节点 20×10，默认绕中心 (10,5) 放大 2 倍：
        // 有效矩阵是 T(-10,-5) * S(2) * T(10,5)，缩放仍为 2，平移被推到 (-10,-5)。
        Assert.Equal(2, visual.Scale.X, 3);
        Assert.Equal(2, visual.Scale.Y, 3);
        Assert.Equal(-10, visual.Translation.X, 3);
        Assert.Equal(-5, visual.Translation.Y, 3);
        });
    }

    [Fact]
    public void Update_Bakes_TopLeft_TransformOrigin_Into_Matrix()
    {
        TestComposition.Run(() => {
        var (root, first, _) = BuildColumn();
        first.Modifiers.Add(new VisualProperties
        {
            ScaleX = 2, ScaleY = 2,
            ScalePivot = PivotFraction.TopLeft,
        });

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var visual = tree.RootVisual!.Children[0].Visual;

        // 左上角枢轴等价于原来的“绕原点缩放”，不应产生平移。
        Assert.Equal(2, visual.Scale.X, 3);
        Assert.Equal(2, visual.Scale.Y, 3);
        Assert.Equal(0, visual.Translation.X, 3);
        Assert.Equal(0, visual.Translation.Y, 3);
        });
    }

    private static (double X, double Y, double Width, double Height)? GetClipBounds(
        CompositionVisual visual)
    {
        var geometry = CompositionClipMapper.GetClipIdentity(visual);
        if (geometry is null)
            return null;

        var rect = (global::Avalonia.Rect)ClipBoundsProperty.GetValue(geometry)!;
        return (rect.X, rect.Y, rect.Width, rect.Height);
    }

    private static bool ClipContains(CompositionVisual visual, double x, double y)
    {
        var geometry = CompositionClipMapper.GetClipIdentity(visual);
        return geometry is not null &&
            (bool)ClipContainsMethod.Invoke(
                geometry,
                new object[] { new global::Avalonia.Point(x, y) })!;
    }

    /// <summary>
    /// Avalonia 的引用程序集把 <see cref="IGeometryImpl"/> 成员剥成 internal，
    /// 编译期不能直接调用；运行时实现程序集里它们是 public，所以测试用反射读取。
    /// </summary>
    private static readonly PropertyInfo ClipBoundsProperty =
        typeof(IGeometryImpl).GetProperty(
            "Bounds",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
        ?? throw new NotSupportedException("IGeometryImpl.Bounds 缺失。");

    private static readonly MethodInfo ClipContainsMethod =
        typeof(IGeometryImpl).GetMethod(
            "FillContains",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
        ?? throw new NotSupportedException("IGeometryImpl.FillContains 缺失。");

    private static (ContainerNode Root, ContainerNode First, ContainerNode Second) BuildColumn()
    {
        var first = new ContainerNode(new FixedSize(20, 10));
        var second = new ContainerNode(new FixedSize(30, 15));
        var root = new ContainerNode(new ColumnLayout());
        root.Add(first, second);

        root.Measure(Constraints.Tight(100, 50), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        return (root, first, second);
    }

    /// <summary>内容 20x10 的 Box；先配置 modifier 再测量，便于验证内容空间。</summary>
    private static Node BuildPaddedNode(Action<Node> configure)
    {
        var node = new ContainerNode(new BoxLayout())
            .Add(new ContainerNode(new FixedSize(20, 10)));

        configure(node);
        node.Measure(Constraints.Loose(100, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        return node;
    }

    /// <summary>同步异常趟边界：首个子节点绘制抛错中断整趟遍历时，尚未访到的存活兄弟视觉
    /// 不得被 Prune 误删（随后重建的新视觉会因节点自绘仍有效而永不录内容、终生空白）；
    /// 重试趟须把抛错节点内容补录齐整且兄弟视觉为同一实例。</summary>
    [Fact]
    public void Update_ExceptionMidPass_DoesNotPruneUnvisitedSiblingVisuals()
    {
        TestComposition.Run(() => {
        var thrower = new ContainerNode(new FixedSize(20, 10));
        var throwModifier = new ThrowOnceModifier();
        thrower.Modifiers.Add(throwModifier);
        var sibling = new ContainerNode(new FixedSize(30, 15));
        var root = new ContainerNode(new ColumnLayout());
        root.Add(thrower, sibling);
        root.Measure(Constraints.Tight(100, 50), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);

        // 第一趟正常：两视觉建成、内容录毕。
        tree.Update();
        var siblingVisualBefore = tree.GetNodeVisual(sibling);
        Assert.NotNull(siblingVisualBefore);

        // 第二趟：首个子节点绘制抛错中断整趟遍历（异常被树同步内部吞下并整树重标脏待重试）。
        throwModifier.Armed = true;
        thrower.InvalidateDraw();
        tree.Update();

        // 未访到的存活兄弟视觉必须仍在同一实例（异常趟跳过 Prune；旧行为下此处已被误删）。
        var siblingVisualAfterError = tree.GetNodeVisual(sibling);
        Assert.Same(siblingVisualBefore, siblingVisualAfterError);

        // 重试趟：抛错节点内容补录（DrawCount 再增至 3），兄弟视觉同一实例不重建。
        tree.Update();
        Assert.Equal(3, throwModifier.DrawCount);
        Assert.Same(siblingVisualAfterError, tree.GetNodeVisual(sibling));
        Assert.Equal(2, tree.RootVisual!.Children.Count);
        });
    }

    /// <summary>武装后 Draw 抛错一次的修饰器（异常趟回归用；武装前正常计数）。</summary>
    private sealed class ThrowOnceModifier : ModifierNode
    {
        public int DrawCount { get; private set; }
        public bool Armed { get; set; }

        public override void Draw(DrawScope scope, DrawNext next)
        {
            DrawCount++;
            if (Armed)
            {
                Armed = false;
                throw new InvalidOperationException("boom");
            }

            next(scope);
        }
    }

    /// <summary>只统计本节点自身内容被重录的次数，不产生绘制指令。</summary>
    private sealed class CountingModifier : ModifierNode
    {
        public int DrawCount { get; private set; }

        public override void Draw(DrawScope scope, DrawNext next)
        {
            DrawCount++;
            next(scope);
        }
    }
}
