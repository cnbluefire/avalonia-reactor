using System;
using System.Collections.Generic;
using Avalonia.Rendering.Composition;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;
using AvaloniaVector = global::Avalonia.Vector;

namespace Reactor.Rendering.Avalonia.Tests;

[Collection("RenderingSerial")]
/// <summary>
/// 合成引用的渲染层契约：树同步把节点视觉绑给引用、摘除时解绑停播；
/// 目标直接启停关键帧动画（旋转绕视觉中心）；进度环绑定后走服务端无限旋转且中心点不被后续同步重置。
/// </summary>
public sealed class CompositionRefTests
{
    static CompositionRefTests() => TestPlatform.Initialize();

    [Fact]
    public void Bind_Emits_Mounted_And_Unbind_Emits_Unmounted_With_Visuals()
    {
        TestComposition.Run(() => {
        var visual = TestComposition.Compositor.CreateContainerVisual();
        visual.Size = new AvaloniaVector(40, 32);
        var changes = new List<CompositionRefChange>();
        var reference = new CompositionRef(changes.Add);

        reference.BindVisual(visual);
        var mount = Assert.Single(changes);
        Assert.Equal(CompositionRefUpdateType.Mounted, mount.Type);
        Assert.Null(mount.OldVisual);
        Assert.Same(visual, mount.NewVisual);
        Assert.True(reference.IsAttached);

        // 同视觉重复绑定不重复发出变化。
        reference.BindVisual(visual);
        Assert.Single(changes);

        reference.UnbindVisual();
        Assert.Equal(2, changes.Count);
        var unmount = changes[1];
        Assert.Equal(CompositionRefUpdateType.Unmounted, unmount.Type);
        Assert.Same(visual, unmount.OldVisual);
        Assert.Null(unmount.NewVisual);
        Assert.False(reference.IsAttached);

        // 解绑后再次解绑为无操作。
        reference.UnbindVisual();
        Assert.Equal(2, changes.Count);
        });
    }

    [Fact]
    public void NotifyResized_Emits_Only_On_Size_Change_With_Old_And_New_Sizes()
    {
        TestComposition.Run(() => {
        var visual = TestComposition.Compositor.CreateContainerVisual();
        visual.Size = new AvaloniaVector(40, 32);
        var changes = new List<CompositionRefChange>();
        var reference = new CompositionRef(changes.Add);
        reference.BindVisual(visual);
        changes.Clear();

        // 尺寸未变：不发出。
        reference.NotifyResized(visual);
        Assert.Empty(changes);

        // 挂载时尺寸未定（0）的场景同理：量出真实尺寸后首次同步补发 Resized。
        visual.Size = new AvaloniaVector(10, 8);
        reference.NotifyResized(visual);
        var resized = Assert.Single(changes);
        Assert.Equal(CompositionRefUpdateType.Resized, resized.Type);
        Assert.Same(visual, resized.OldVisual);
        Assert.Same(visual, resized.NewVisual);
        Assert.Equal(40, resized.OldSize.X);
        Assert.Equal(32, resized.OldSize.Y);
        Assert.Equal(10, resized.NewSize.X);
        Assert.Equal(8, resized.NewSize.Y);

        // 再次同步尺寸无变化：不重复发出。
        reference.NotifyResized(visual);
        Assert.Single(changes);
        });
    }

    [Fact]
    public void Tree_Binds_CompositionRef_To_Node_Visual_And_Unbinds_When_Removed()
    {
        TestComposition.Run(() => {
        var (root, first, _) = BuildColumn();
        var reference = new CompositionRef();
        first.Modifiers.AddPinned(new CompositionRefModifierNode(reference));

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        Assert.True(reference.IsAttached);
        Assert.NotNull(reference.BoundVisual);

        root.Children.Remove(first);
        tree.Update();

        Assert.False(reference.IsAttached);
        });
    }

    [Fact]
    public void Tree_ProgressRing_Rotation_Pivot_Survives_Later_Syncs()
    {
        TestComposition.Run(() => {
        var scheduler = new ManualRecomposerScheduler();
        var hostComponent = new ProgressHost(ProgressKind.Circular, null);
        using var engine = new ComponentEngine(
            hostComponent, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        var progress = FindProgress(root);

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        // 复现宿主真实流程：SetRoot 后先同步一趟，此时尚未量测、视觉尺寸为 0，
        // 挂载回调在此启动旋转；枢轴须以比例声明，待量测出尺寸后由同步兑现到中心。
        tree.Update();

        root.Measure(Constraints.Tight(100, 50), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
        tree.Update();

        var state = ((ProgressState)progress.Modifiers.Find<CustomDrawModifierNode>()!.Holder!);
        Assert.True(state.ForegroundRef!.IsAttached);
        Assert.True(state.RotationActive);

        // 前景弧子视觉（包装视觉的第一个子视觉）绕自身中心旋转且可见、子节点恒常驻。
        var visual = tree.RootVisual!.Children[0].Children[0].Visual.Children[0];
        Assert.True(visual.Visible);
        Assert.Equal(20, visual.CenterPoint.X, 3);
        Assert.Equal(20, visual.CenterPoint.Y, 3);

        // 无关的后续同步走常规变换复位：复位不得清掉动画所有者的旋转枢轴（通用规则，无控件特判），
        // 且枢轴比例每趟按当前尺寸兑现。
        progress.InvalidateDraw();
        tree.Update();
        Assert.Equal(20, visual.CenterPoint.X, 3);
        Assert.Equal(20, visual.CenterPoint.Y, 3);

        // 转确定型：停播复位角度；前景子节点仍常驻，改画确定弧（不再靠隐藏切换）。
        UpdateProgress(hostComponent, scheduler, 0.5f);
        tree.Update();
        Assert.False(state.RotationActive);
        Assert.True(visual.Visible);
        Assert.Equal(0, visual.RotationAngle, 3);
        });
    }

    [Fact]
    public void Tree_LinearProgress_Indicators_Use_Composition_Translation()
    {
        TestComposition.Run(() => {
        var scheduler = new ManualRecomposerScheduler();
        var hostComponent = new ProgressHost(ProgressKind.Linear, null);
        using var engine = new ComponentEngine(
            hostComponent, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        var progress = FindProgress(root);
        root.Measure(Constraints.Tight(200, 50), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var state = ((ProgressState)progress.Modifiers.Find<CustomDrawModifierNode>()!.Holder!);
        Assert.True(state.Indicator1Ref!.IsAttached);
        Assert.True(state.Indicator2Ref!.IsAttached);

        // 首轮 Update 时引用在绘制后才绑定，失效一帧让绘制期接入服务端平移。
        progress.InvalidateDraw();
        tree.Update();

        Assert.True(state.IndicatorsActive);

        UpdateProgress(hostComponent, scheduler, 0.5f);
        tree.Update();
        Assert.False(state.IndicatorsActive);
        });
    }

    static ContainerNode FindProgress(Node root)
    {
        if (root.Modifiers.Find<CustomDrawModifierNode>()?.Holder is ProgressState)
            return (ContainerNode)root;

        foreach (var child in root.Children)
        {
            try { return FindProgress(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("进度组装根未找到。");
    }

    static void UpdateProgress(ProgressHost host, ManualRecomposerScheduler scheduler, float? progress)
    {
        host.Progress = progress;
        host.Refresh!();
        scheduler.RunFrame();
    }

    private sealed record ProgressHost : Element
    {
        public ProgressHost(ProgressKind kind, float? progress)
        {
            Kind = kind;
            Progress = progress;
        }

        public ProgressKind Kind;
        public float? Progress;
        public Action? Refresh;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (tick, setTick) = ctx.UseState(0);
            Refresh = () => setTick(tick + 1);
            return new Controls.Progress(Kind, Progress);
        }
    }

    /// <summary>固定尺寸文本，避免测试依赖 Avalonia 字体系统。</summary>
    private sealed class FixedTextShaper : AvaloniaTextShaper
    {
        public override ITextLayout Create(string text, TextStyle style, double maxWidth) =>
            new FixedTextLayout(text, maxWidth);

        public override ITextLayout Create(
            string text, TextStyle style, double maxWidth, LayoutDirection layoutDirection) =>
            Create(text, style, maxWidth);

        public override ITextLayout Create(AnnotatedString text, TextStyle style, double maxWidth) =>
            throw new NotSupportedException("FixedTextShaper 不支持带 span 的文本。");

        public override ITextLayout Create(
            AnnotatedString text, TextStyle style, double maxWidth, LayoutDirection layoutDirection) =>
            throw new NotSupportedException("FixedTextShaper 不支持带 span 的文本。");
    }

    private sealed class FixedTextLayout : ITextLayout
    {
        public FixedTextLayout(string text, double maxWidth)
        {
            var width = text.Length * 8;
            Size = new Size(
                double.IsInfinity(maxWidth) ? width : Math.Min(width, maxWidth),
                16);
        }

        public Size Size { get; }

        public double Baseline => 12;

        public void Draw(ITextDrawingContext context, Point origin, Color color)
        {
        }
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
