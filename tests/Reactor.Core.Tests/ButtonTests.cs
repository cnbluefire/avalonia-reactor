using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>按钮契约：激活触发、禁用、三变体绘制、按下态底色、语义角色。</summary>
public sealed class ButtonTests
{
    [Fact]
    public void Pointer_Click_Activates_And_Release_Outside_Does_Not()
    {
        var clicks = 0;
        var (engine, node) = MakeButton(onClick: () => clicks++);
        using var _ = engine;
        Layout(node, 120, 40);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(60, 20));
        Send(processor, node, PointerEventType.Release, new Point(60, 20));
        Assert.Equal(1, clicks);

        Send(processor, node, PointerEventType.Press, new Point(60, 20));
        Send(processor, node, PointerEventType.Release, new Point(300, 20));
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void Keyboard_Space_Activates_When_Focused()
    {
        var clicks = 0;
        var (engine, node) = MakeButton(onClick: () => clicks++);
        using var _ = engine;
        Layout(engine.Root!, 120, 40);

        var owner = new FocusOwner(engine.Root!);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Space, KeyEventType.KeyDown)));
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void Disabled_Ignores_Pointer_And_Keyboard()
    {
        var clicks = 0;
        var (engine, node) = MakeButton(onClick: () => clicks++, enabled: false);
        using var _ = engine;
        Layout(engine.Root!, 120, 40);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(60, 20));
        Send(processor, node, PointerEventType.Release, new Point(60, 20));
        Assert.Equal(0, clicks);

        var owner = new FocusOwner(engine.Root!);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
    }

    [Fact]
    public void Variants_Draw_Differently()
    {
        // WinUI 资源口径（默认 Dark 主题）：Filled=AccentFill 三级 + OnAccent 描边，
        // Outlined=ControlFill 三级 + ControlStroke 描边，Text=Subtle 常态透明无边。
        var theme = UiTheme.Dark();

        var (e1, filled) = MakeButton(variant: ButtonVariant.Filled);
        using var _1 = e1;
        Layout(filled, 120, 40);
        var filledFill = Assert.Single(DrawOps(filled).OfType<FillRoundedRectOp>());
        Assert.Equal(theme.AccentFillColorDefault, SolidOf(filledFill.Fill));
        var filledStroke = Assert.Single(DrawOps(filled).OfType<StrokeRoundedRectOp>());
        Assert.Equal(1, filledStroke.Width);
        Assert.Equal(theme.ControlStrokeColorOnAccentDefault, SolidOf(filledStroke.Stroke));

        var (e2, outlined) = MakeButton(variant: ButtonVariant.Outlined);
        using var _2 = e2;
        Layout(outlined, 120, 40);
        var outlinedFill = Assert.Single(DrawOps(outlined).OfType<FillRoundedRectOp>());
        Assert.Equal(theme.ControlFillColorDefault, SolidOf(outlinedFill.Fill));
        var stroke = Assert.Single(DrawOps(outlined).OfType<StrokeRoundedRectOp>());
        Assert.Equal(1, stroke.Width);
        Assert.Equal(theme.ControlStrokeColorDefault, SolidOf(stroke.Stroke));

        var (e3, text) = MakeButton(variant: ButtonVariant.Text);
        using var _3 = e3;
        Layout(text, 120, 40);
        Assert.Empty(DrawOps(text).OfType<FillRoundedRectOp>());
        Assert.Empty(DrawOps(text).OfType<StrokeRoundedRectOp>());
    }

    [Fact]
    public void Pressed_Filled_Button_Uses_Tertiary_Background()
    {
        var (engine, node) = MakeButton(variant: ButtonVariant.Filled);
        using var _ = engine;
        Layout(node, 120, 40);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(60, 20));

        var fill = Assert.Single(DrawOps(node).OfType<FillRoundedRectOp>());
        // WinUI AccentButton 按下态 = AccentFillColorTertiary（Default 的 80% 不透明度）。
        Assert.Equal(UiTheme.Dark().AccentFillColorTertiary, SolidOf(fill.Fill));
        Assert.NotEqual(UiTheme.Dark().AccentFillColorDefault, SolidOf(fill.Fill));
    }

    [Fact]
    public void Semantics_Role_Is_Button()
    {
        var (engine, node) = MakeButton();
        using var _ = engine;
        var semantics = node.Modifiers.Find<Semantics>()!;
        Assert.Equal(SemanticsRole.Button, semantics.Role);
    }

    static (ComponentEngine Engine, ContainerNode Node) MakeButton(
        ButtonVariant variant = ButtonVariant.Filled,
        Action? onClick = null,
        bool enabled = true)
    {
        var engine = new ComponentEngine(
            new ButtonHost(variant, onClick, enabled), new FixedTextShaper(),
            scheduler: new ManualRecomposerScheduler());
        engine.Mount();
        return (engine, FindButton(engine.Root!));
    }

    static ContainerNode FindButton(Node root)
    {
        if (root.Modifiers.Find<KeyActivateModifierNode>()?.Holder is Controls.ButtonState)
            return (ContainerNode)root;

        foreach (var child in root.Children)
        {
            try { return FindButton(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("按钮组装根未找到。");
    }

    private sealed record ButtonHost(ButtonVariant variant, Action? onClick, bool enabled) : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx) =>
            ctx.Button(variant, onClick, enabled, false,
                new ContainerElement { Modifier = new SizeElement(40, 16) });
    }

    static Color SolidOf(Brush brush) => Assert.IsType<SolidColor>(brush).Color;

    static List<DrawOp> DrawOps(Node node)
    {
        var list = new DrawList();
        node.Draw(list, new DrawContext());
        return new List<DrawOp>(list.Ops);
    }

    static void Layout(Node node, double width, double height)
    {
        node.Measure(Constraints.Tight(width, height), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
    }

    static void Send(PointerInputEventProcessor processor, Node root, PointerEventType type, Point position) =>
        processor.Process(root, new PointerEvent(
            type,
            new[]
            {
                new PointerInputChange(
                    1, position, position,
                    pressed: type == PointerEventType.Press,
                    previousPressed: type == PointerEventType.Release),
            }));
}
