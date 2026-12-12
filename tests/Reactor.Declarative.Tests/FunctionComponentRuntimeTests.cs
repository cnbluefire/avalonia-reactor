using System;
using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>
/// 函数组件运行时纵向切片（§6 迁移）：手工 Composable 元素经协调器展开、
/// 帧按身份保持状态、兄弟帧互不串扰、空展开落空包装、键盘焦点环。
/// </summary>
public sealed class FunctionComponentRuntimeTests
{
    [Fact]
    public void ComposableElement_FrameStateIsolatedAndWrapperReused()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(new CounterHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        Layout(root);

        var column = root.Children[0];
        var wrapperA = column.Children[0];
        var wrapperB = column.Children[1];
        Assert.Equal("A:0", TextOf(wrapperA));
        Assert.Equal("B:0", TextOf(wrapperB));

        // 点 A: 只 A 计数增加(帧隔离), 包装节点复用不换人
        Click(root, new Point(60, 16));
        scheduler.RunFrame();
        Assert.Equal("A:1", TextOf(wrapperA));
        Assert.Equal("B:0", TextOf(wrapperB));
        Assert.Same(wrapperA, column.Children[0]);

        // 再点 A: 槽内状态连续
        Click(root, new Point(60, 16));
        scheduler.RunFrame();
        Assert.Equal("A:2", TextOf(wrapperA));

        // 第三个子元素为空展开: 包装节点存在但无子层
        var wrapperEmpty = column.Children[2];
        Assert.Empty(wrapperEmpty.Children);
    }

    /// <summary>运行时兜底：钩子次序错位（同槽位换种类）抛明确异常，点名槽位与首建/当前种类。</summary>
    [Fact]
    public void HookSlot_KindMismatch_ThrowsClearError()
    {
        var ctx = new RenderContext();
        ctx.BeginRender();
        _ = ctx.UseState(0);

        ctx.BeginRender();
        var error = Assert.Throws<InvalidOperationException>(() => ctx.UseRef(0));
        Assert.Contains("槽位 #0", error.Message);
        Assert.Contains("UseState<Int32>", error.Message);
        Assert.Contains("UseRef<Int32>", error.Message);
    }

    /// <summary>同种类换泛型参数同样属错位（标签含类型名，不走含糊强转失败）。</summary>
    [Fact]
    public void HookSlot_GenericTypeMismatch_ThrowsClearError()
    {
        var ctx = new RenderContext();
        ctx.BeginRender();
        _ = ctx.UseState(0);

        ctx.BeginRender();
        var error = Assert.Throws<InvalidOperationException>(() => ctx.UseState("x"));
        Assert.Contains("UseState<Int32>", error.Message);
        Assert.Contains("UseState<String>", error.Message);
    }

    [Fact]
    public void ComposableElement_KeyboardFocus_DrawsRing()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(new CounterHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        Layout(root);

        var owner = new FocusOwner(root);
        Assert.True(owner.MoveFocus(FocusDirection.Next));

        var expansion = root.Children[0].Children[0];
        var list = new DrawList();
        expansion.Draw(list, new DrawContext());
        Assert.Contains(list.Ops.OfType<StrokeRoundedRectOp>(), op =>
            op.Stroke is SolidColor color && color.Color == ThemeAmbient.Peek.FocusStrokeColorOuter);
    }

    static void Layout(Node root)
    {
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    static string TextOf(Node node)
    {
        var texts = new List<string>();
        CollectTexts(node, texts);
        return Assert.Single(texts);
    }

    static void CollectTexts(Node node, List<string> texts)
    {
        if (node is TextNode textNode)
            texts.Add(textNode.Text);
        foreach (var child in node.Children)
            CollectTexts(child, texts);
    }

    static void Click(Node root, Point position)
    {
        var processor = new PointerInputEventProcessor();
        processor.Process(root, new PointerEvent(
            PointerEventType.Press,
            new[] { new PointerInputChange(1, position, position, pressed: true, previousPressed: false) }));
        processor.Process(root, new PointerEvent(
            PointerEventType.Release,
            new[] { new PointerInputChange(1, position, position, pressed: false, previousPressed: true) }));
    }

    private sealed record CounterHost : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx) =>
            new ContainerElement
            {
                Layout = LayoutKind.Column,
                Children = new Element[]
                {
                    new CounterElement("A"),
                    new CounterElement("B"),
                    new EmptyElement(),
                },
            };
    }

    /// <summary>手工函数组件元素（生成器形态的手写替身）：状态进 ctx 槽，回调捕获当轮值。</summary>
    private sealed record CounterElement(string Label) : Element
    {

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var interaction = ctx.UseInteraction();
            var (count, setCount) = ctx.UseState(0);
            var semantics = new SemanticsConfiguration();
            semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
            return new ContainerElement
            {
                Layout = LayoutKind.Box,
                Modifier = Modifier.Empty
                    .Then(new ClickableElement(() => setCount(count + 1)) { InteractionSource = interaction.Source })
                    .Then(new FocusableElement(existingNode: interaction.Focusable))
                    .Then(new SemanticsElement(semantics))
                    .Then(new FocusRingElement { Source = interaction.Source })
                    .Then(new SizeElement(120, 32)),
                Children = new Element[] { new TextElement { Text = $"{Label}:{count}" } },
            };
        }
    }

    private sealed record EmptyElement : Element
    {

        public override ElementTraits Traits => ElementTraits.Composable;

        public override Element? Render(RenderContext ctx) => null;
    }
}
