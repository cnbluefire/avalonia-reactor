using System;
using Reactor.Core;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>
/// 自组装控件契约：控件经组件 + 通用标记元素进树（工厂无控件专属分支）；
/// 父重渲染后组装根节点被复用（状态不重置），自持子层不被协调器删改。
/// </summary>
public sealed class AssembledControlTests
{
    [Fact]
    public void Toggle_Assembly_Root_Is_Reused_Across_Renders()
    {
        var toggle = new ToggleComponent();
        var hostComponent = new ToggleHost(toggle);
        var scheduler = new ManualRecomposerScheduler();
        using var host = new ComponentEngine(hostComponent, new FixedTextShaper(), scheduler: scheduler);

        host.Mount();
        var before = AssemblyRootOf(host.Root!);
        Assert.False(((ToggleState)before.Modifiers.Find<CustomDrawModifierNode>()!.Holder!).Checked);

        hostComponent.SetChecked!(true);
        scheduler.RunFrame();

        var after = AssemblyRootOf(host.Root!);
        Assert.Same(before, after);
        Assert.True(((ToggleState)after.Modifiers.Find<CustomDrawModifierNode>()!.Holder!).Checked);
    }

    /// <summary>回归：Toggle（开关）聚焦时画焦点环（此前完全无环绘制）。</summary>
    [Fact]
    public void Toggle_Draws_FocusRing_When_Focused()
    {
        var toggle = new ToggleComponent();
        var hostComponent = new ToggleHost(toggle);
        var scheduler = new ManualRecomposerScheduler();
        using var host = new ComponentEngine(hostComponent, new FixedTextShaper(), scheduler: scheduler);
        host.Mount();

        var rootNode = AssemblyRootOf(host.Root!);
        Assert.NotNull(rootNode.Modifiers.Find<FocusRingModifierNode>());
        var focusable = rootNode.Modifiers.Find<Focusable>();
        Assert.NotNull(focusable);

        host.Root!.Measure(Constraints.Loose(500, 500), new MeasureContext());
        host.Root.Place(Point.Zero, new PlacementContext());
        var owner = new FocusOwner(host.Root);
        Assert.True(owner.MoveFocus(FocusDirection.Next));

        var list = new DrawList();
        rootNode.Draw(list, new DrawContext());
        Assert.Contains(list.Ops.OfType<StrokeRoundedRectOp>(), op =>
            op.Stroke is SolidColor color && color.Color == ThemeAmbient.Peek.FocusStrokeColorOuter);
    }

    [Fact]
    public void Progress_Self_Owned_Children_Survive_ReRender()
    {
        var progress = new ProgressComponent();
        var hostComponent = new ProgressHost(progress);
        var scheduler = new ManualRecomposerScheduler();
        using var host = new ComponentEngine(hostComponent, new FixedTextShaper(), scheduler: scheduler);

        host.Mount();
        var before = AssemblyRootOf(host.Root!);

        hostComponent.SetTick!(1);
        scheduler.RunFrame();

        var after = AssemblyRootOf(host.Root!);
        Assert.Same(before, after);
        // 不确定型前景弧子层是组装自持的：重渲染后仍在（协调器不得按元素树删改）。
        Assert.Single(after.Children);
        Assert.True(((ProgressState)after.Modifiers.Find<CustomDrawModifierNode>()!.Holder!).IsIndeterminate);
    }

    [Fact]
    public void Registry_Swap_Changes_Control_Implementation()
    {
        // 换肤路径：注册表按槽位换掉实现，入口调用点（Slider(...)) 不变。
        var registry = new ControlRegistry()
            .Register(ControlSlot.Slider, () => new CustomSlider());
        var hostComponent = new SliderHost();
        using var host = new ComponentEngine(
            hostComponent, new FixedTextShaper(),
            scheduler: new ManualRecomposerScheduler(), controls: registry);

        host.Mount();

        Assert.Contains("custom-slider", TextsOf(host.Root!));
    }

    static System.Collections.Generic.List<string> TextsOf(Node root)
    {
        var texts = new System.Collections.Generic.List<string>();
        CollectTexts(root, texts);
        return texts;
    }

    static void CollectTexts(Node node, System.Collections.Generic.List<string> texts)
    {
        if (node is TextNode text)
            texts.Add(text.Text);

        foreach (var child in node.Children)
            CollectTexts(child, texts);
    }

    private sealed class CustomSlider : SliderComponent
    {
        public override Element Render() => new TextElement { Text = "custom-slider" };
    }

    private sealed class SliderHost : Component
    {
        public override Element Render()
        {
            var (value, setValue) = UseState(0.5f);
            _ = setValue;
            return Slider(value, v => { });
        }
    }

    static Node AssemblyRootOf(Node? root)
    {
        // 根组件输出即控件元素：根节点是组件包装节点，组装根是其唯一子节点。
        Assert.NotNull(root);
        Assert.Single(root!.Children);
        return root.Children[0];
    }

    private sealed class ToggleHost(ToggleComponent toggle) : Component
    {
        public Action<bool>? SetChecked;

        public override Element Render()
        {
            var (value, set) = UseState(false);
            SetChecked = set;
            return new ComponentElement<ToggleProps>(
                toggle, new ToggleProps(ToggleKind.Switch, value, false, true, null));
        }
    }

    private sealed class ProgressHost(ProgressComponent progress) : Component
    {
        public Action<int>? SetTick;

        public override Element Render()
        {
            var (tick, set) = UseState(0);
            SetTick = set;
            _ = tick;
            return new ComponentElement<ProgressProps>(
                progress, new ProgressProps(ProgressKind.Circular, null));
        }
    }
}
