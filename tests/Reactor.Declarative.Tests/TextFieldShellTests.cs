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
        Assert.Contains(before.OfType<FillRoundedRectOp>(), op =>
            op.Fill is SolidColor color && color.Color == theme.ControlFillColorInputActive);
        Assert.Contains(before.OfType<StrokeRoundedRectOp>(), op =>
            op.Stroke is SolidColor color && color.Color == theme.ControlStrokeColorDefault);
        Assert.DoesNotContain(before.OfType<FillRoundedRectOp>(), op =>
            op.Fill is SolidColor color && color.Color == theme.AccentFillColorDefault && op.Rect.Height == 2);

        var owner = new FocusOwner(root);
        Assert.True(owner.MoveFocus(FocusDirection.Next));

        var after = DrawOps(root);
        Assert.Contains(after.OfType<FillRoundedRectOp>(), op =>
            op.Fill is SolidColor color && color.Color == theme.AccentFillColorDefault && op.Rect.Height == 2);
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
            return ctx.TextField(value, _ => { }, placeholder: placeholder);
        }
    }
}
