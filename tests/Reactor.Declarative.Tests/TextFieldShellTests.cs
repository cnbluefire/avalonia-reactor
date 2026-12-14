using System;
using System.Linq;
using Reactor.Core;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>样式壳 TextField 契约：边框/底色/聚焦下边由函数组件绘制，占位符叠加与最小高归壳层。</summary>
public sealed class TextFieldShellTests
{
    [Fact]
    public void Placeholder_Contributes_Measured_Size_And_MinHeight()
    {
        var engine = Mount(new TextFieldHost("", "PH"));
        using var _ = engine;
        var root = engine.Root!;
        root.Measure(Constraints.Loose(200, 100), new MeasureContext());

        // 占位 "PH" 两字符 × 8 + 两侧内边距 16 = 32；高触发壳层最小高 32（TextControlThemeMinHeight）。
        // 外层依次是宿主包装与 TextField 包装，组装根在内层：取最内层容器量测尺寸经包装 Box 汇总即根尺寸。
        Assert.Equal(32, root.MeasuredSize.Width);
        Assert.Equal(32, root.MeasuredSize.Height);
    }

    [Fact]
    public void Chrome_Draws_Border_And_Focus_Underline()
    {
        var engine = Mount(new TextFieldHost("hi", "PH"));
        using var _ = engine;
        var root = engine.Root!;
        root.Measure(Constraints.Loose(200, 100), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var theme = ThemeAmbient.Peek;
        var before = DrawOps(root);
        // 模板状态底（§7.3）：未聚焦为 ControlFillColorDefault，InputActive 仅聚焦态。
        Assert.Contains(before.OfType<FillRoundedRectOp>(), op =>
            op.Fill is SolidColor color && color.Color == theme.ControlFillColorDefault);
        Assert.DoesNotContain(before.OfType<FillRoundedRectOp>(), op =>
            op.Fill is SolidColor color && color.Color == theme.ControlFillColorInputActive);
        Assert.Contains(before.OfType<StrokeRoundedRectOp>(), op =>
            op.Stroke is SolidColor color && color.Color == theme.ControlStrokeColorDefault);
        Assert.DoesNotContain(before.OfType<StrokeRoundedRectOp>(), op =>
            op.Stroke is SolidColor color && color.Color == theme.AccentFillColorDefault && op.Width == 2);

        var owner = new FocusOwner(root);
        Assert.True(owner.MoveFocus(FocusDirection.Next));

        var after = DrawOps(root);
        Assert.Contains(after.OfType<FillRoundedRectOp>(), op =>
            op.Fill is SolidColor color && color.Color == theme.ControlFillColorInputActive);
        // 聚焦底边（WinUI BorderElement 口径）：裁底部 2px 条 + 内缩圆角路径描边随弧收尾。
        Assert.Contains(after.OfType<StrokeRoundedRectOp>(), op =>
            op.Stroke is SolidColor color && color.Color == theme.AccentFillColorDefault && op.Width == 2 &&
            op.Radius == new CornerRadius(3, 3, 3, 3));
        Assert.Contains(after.OfType<PushClipOp>(), op => op.Rect.Height == 2);
    }

    /// <summary>壳拉高时输入节点填满内容区高度（命中区完整、空白处点击可聚焦；文本居中由输入节点内部承担）。</summary>
    [Fact]
    public void Input_Fills_Shell_Height_When_Shell_Is_Taller()
    {
        var engine = Mount(new TextFieldHost("hi", "PH"));
        using var _ = engine;
        var root = engine.Root!;
        root.Measure(Constraints.Tight(200, 60), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var input = Find<TextInputNode>(root);
        // 内容区高 60-(5+6)=49，节点填满之（空文本亦然，见 Core 侧空行高兜底）。
        Assert.Equal(49, input.Size.Height, 1);
    }

    /// <summary>PasswordBox 回归（§7.3）：眼钮切换掩码（模板 RevealButton），文本值不变；再点复原。</summary>
    [Fact]
    public void PasswordReveal_Toggles_Mask()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(new PasswordHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        Layout(root);

        var field = Find<TextInputNode>(root);
        Assert.True(field.Password);

        // 眼钮在字段右侧 32 宽区（壳右内边距 6）：点其中心。
        var processor = new PointerInputEventProcessor();
        var eyePoint = new Point(root.ArrangedSize.Width - 22, root.ArrangedSize.Height / 2);
        Click(processor, root, eyePoint);
        scheduler.RunFrame();
        Layout(root);
        Assert.False(Find<TextInputNode>(root).Password);
        Assert.Equal("secret", Find<TextInputNode>(root).Value);

        Click(processor, root, eyePoint);
        scheduler.RunFrame();
        Layout(root);
        Assert.True(Find<TextInputNode>(root).Password);
    }

    static void Layout(Node root)
    {
        root.Measure(Constraints.Loose(400, 200), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    static void Click(PointerInputEventProcessor processor, Node root, Point position)
    {
        processor.Process(root, new PointerEvent(
            PointerEventType.Press,
            new[] { new PointerInputChange(1, position, position, pressed: true, previousPressed: false) }));
        processor.Process(root, new PointerEvent(
            PointerEventType.Release,
            new[] { new PointerInputChange(1, position, position, pressed: false, previousPressed: true) }));
    }

    static T Find<T>(Node root) where T : Node
    {
        if (root is T typed)
            return typed;

        foreach (var child in root.Children)
        {
            try { return Find<T>(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException($"未找到 {typeof(T).Name}。");
    }

    static ComponentEngine Mount(TextFieldHost host)
    {
        var engine = new ComponentEngine(host, new FixedTextShaper(), scheduler: new ManualRecomposerScheduler());
        engine.Mount();
        return engine;
    }

    static System.Collections.Generic.List<DrawOp> DrawOps(Node node)
    {
        var list = new DrawList();
        node.Draw(list, new DrawContext());
        return list.Ops.ToList();
    }

    private sealed record TextFieldHost(string initial, string placeholder) : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (value, _) = ctx.UseState(initial);
            return new Controls.TextField(value, _ => { }, Placeholder: placeholder);
        }
    }

    private sealed record PasswordHost() : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (value, _) = ctx.UseState("secret");
            return new Controls.PasswordBox(value, _ => { });
        }
    }
}
