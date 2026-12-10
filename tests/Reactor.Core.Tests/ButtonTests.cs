using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>按钮契约：激活触发、禁用、三变体绘制、按下态底色、语义角色。</summary>
public sealed class ButtonTests
{
    [Fact]
    public void Pointer_Click_Activates_And_Release_Outside_Does_Not()
    {
        var clicks = 0;
        var node = MakeButton(onClick: () => clicks++);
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
        var node = MakeButton(onClick: () => clicks++);
        Layout(node, 120, 40);

        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Space, KeyEventType.KeyDown)));
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void Disabled_Ignores_Pointer_And_Keyboard()
    {
        var clicks = 0;
        var node = MakeButton(onClick: () => clicks++, enabled: false);
        Layout(node, 120, 40);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(60, 20));
        Send(processor, node, PointerEventType.Release, new Point(60, 20));
        Assert.Equal(0, clicks);

        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
    }

    [Fact]
    public void Variants_Draw_Differently()
    {
        var filled = MakeButton(variant: ButtonVariant.Filled);
        Layout(filled, 120, 40);
        var filledFill = Assert.Single(DrawOps(filled).OfType<FillRoundedRectOp>());
        Assert.Equal(Color.FromRgb(0x00, 0x78, 0xD4), SolidOf(filledFill.Fill));
        Assert.DoesNotContain(DrawOps(filled).OfType<StrokeRoundedRectOp>(), s => s.Width == 1);

        var outlined = MakeButton(variant: ButtonVariant.Outlined);
        Layout(outlined, 120, 40);
        Assert.DoesNotContain(DrawOps(outlined).OfType<FillRoundedRectOp>(), f => SolidOf(f.Fill) is { A: 255, R: 0 });
        var stroke = Assert.Single(DrawOps(outlined).OfType<StrokeRoundedRectOp>());
        Assert.Equal(1, stroke.Width);
        Assert.Equal(Color.FromRgb(0x00, 0x78, 0xD4), SolidOf(stroke.Stroke));

        var text = MakeButton(variant: ButtonVariant.Text);
        Layout(text, 120, 40);
        Assert.Empty(DrawOps(text).OfType<FillRoundedRectOp>());
        Assert.Empty(DrawOps(text).OfType<StrokeRoundedRectOp>());
    }

    [Fact]
    public void Pressed_Filled_Button_Darkens_Background()
    {
        var node = MakeButton(variant: ButtonVariant.Filled);
        Layout(node, 120, 40);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(60, 20));

        var fill = Assert.Single(DrawOps(node).OfType<FillRoundedRectOp>());
        // accent 向黑色插值 15%：B = 212 * 0.85 ≈ 180。
        Assert.Equal(180, SolidOf(fill.Fill).B);
        Assert.NotEqual(Color.FromRgb(0x00, 0x78, 0xD4), SolidOf(fill.Fill));
    }

    [Fact]
    public void Semantics_Role_Is_Button()
    {
        var node = MakeButton();
        var semantics = node.Modifiers.Find<Semantics>()!;
        Assert.Equal(SemanticsRole.Button, semantics.Role);
    }

    static ButtonNode MakeButton(
        ButtonVariant variant = ButtonVariant.Filled,
        System.Action? onClick = null,
        bool enabled = true)
    {
        var button = new ButtonNode(variant, onClick, enabled);
        button.Add(new ContainerNode(new FixedSize(40, 16)));
        return button;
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
