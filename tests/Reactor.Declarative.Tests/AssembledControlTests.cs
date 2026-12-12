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
        var hostComponent = new ToggleHost();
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
        var hostComponent = new ToggleHost();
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
        var hostComponent = new ProgressHost();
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


    static Node AssemblyRootOf(Node? root)
    {
        // 根为宿主包装节点，控件生成元素包装节点在内层，组装根再往里一级：
        // 按绘制持有者类型深度查找（ToggleState/ProgressState 只挂在组装根上）。
        Assert.NotNull(root);
        return FindAssembly(root!);
    }

    static Node FindAssembly(Node node)
    {
        if (node.Modifiers.Find<CustomDrawModifierNode>()?.Holder is ToggleState or ProgressState)
            return node;

        foreach (var child in node.Children)
        {
            try { return FindAssembly(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("控件组装根未找到。");
    }

    private sealed record ToggleHost : Element
    {
        public Action<bool>? SetChecked;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (value, set) = ctx.UseState(false);
            SetChecked = set;
            return new Controls.Toggle(ToggleKind.Switch, value, false, true, null);
        }
    }

    private sealed record ProgressHost : Element
    {
        public Action<int>? SetTick;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (tick, set) = ctx.UseState(0);
            SetTick = set;
            _ = tick;
            return new Controls.Progress(ProgressKind.Circular, null);
        }
    }
}
