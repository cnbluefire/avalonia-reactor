using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>开关控件契约：指针/键盘触发、受控回调、动画终点、禁用、语义状态。</summary>
public sealed class ToggleTests
{
    [Fact]
    public async Task Switch_Pointer_Toggles_Via_Callback_And_Animates_To_End()
    {
        var clock = new ManualFrameClock();
        bool? captured = null;
        SwitchNode node = null!;
        node = new SwitchNode(false, v =>
        {
            captured = v;
            node.Checked = v;
        }, clock);
        Layout(node, 52, 32);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(26, 16));
        Send(processor, node, PointerEventType.Release, new Point(26, 16));

        Assert.True(captured);
        Assert.True(node.Checked);

        for (var i = 0; i < 600 && node.AnimValue < 1f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(1f, node.AnimValue);
    }

    [Fact]
    public void Release_Outside_Does_Not_Toggle()
    {
        bool? captured = null;
        var node = new SwitchNode(false, v => captured = v);
        Layout(node, 52, 32);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(26, 16));
        Send(processor, node, PointerEventType.Release, new Point(200, 16));

        Assert.Null(captured);
    }

    [Fact]
    public void Keyboard_Space_Toggles_When_Focused()
    {
        bool? captured = null;
        var node = new CheckboxNode(new FixedTextShaper(), false, v => captured = v);
        Layout(node, 20, 20);

        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Space, KeyEventType.KeyDown)));
        Assert.True(captured);
    }

    [Fact]
    public void Disabled_Ignores_Pointer_And_Keyboard()
    {
        bool? captured = null;
        var node = new SwitchNode(false, v => captured = v) { Enabled = false };
        Layout(node, 52, 32);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(26, 16));
        Send(processor, node, PointerEventType.Release, new Point(26, 16));
        Assert.Null(captured);

        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Space, KeyEventType.KeyDown)));
        Assert.Null(captured);
    }

    [Fact]
    public async Task Checkbox_Checkmark_Appears_After_Check_Animates()
    {
        var clock = new ManualFrameClock();
        CheckboxNode node = null!;
        node = new CheckboxNode(new FixedTextShaper(), false, v => node.Checked = v, clock);
        Layout(node, 20, 20);

        var before = DrawOps(node);
        Assert.DoesNotContain(before, op => op is DrawTextOp);

        node.Checked = true;
        for (var i = 0; i < 600 && node.AnimValue < 1f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        var after = DrawOps(node);
        Assert.Contains(after, op => op is DrawTextOp);
    }

    [Fact]
    public void Semantics_ToggleState_Follows_Checked()
    {
        var node = new RadioButtonNode(false, _ => { });
        var semantics = node.Modifiers.Find<Semantics>();
        Assert.NotNull(semantics);
        Assert.Equal(ToggleableState.Off, semantics!.ToggleableState);
        Assert.Equal(SemanticsRole.RadioButton, semantics.Role);

        node.Checked = true;
        Assert.Equal(ToggleableState.On, semantics.ToggleableState);
        Assert.Equal(1f, node.AnimValue); // 无时钟时直接落终值（构造后切换无时钟）
    }

    [Fact]
    public void Checkbox_Indeterminate_Semantics_Animation_Dash_And_Activation()
    {
        bool? captured = null;
        var node = new CheckboxNode(new FixedTextShaper(), false, v => captured = v);
        Layout(node, 20, 20);
        var semantics = node.Modifiers.Find<Semantics>()!;

        node.Indeterminate = true;
        Assert.Equal(ToggleableState.Indeterminate, semantics.ToggleableState);
        Assert.Equal(0.5f, node.AnimValue);
        Assert.Contains(DrawOps(node).OfType<FillRoundedRectOp>(), f => f.Rect.Height == 3);

        var processor = new PointerInputEventProcessor();
        Send(processor, node, PointerEventType.Press, new Point(10, 10));
        Send(processor, node, PointerEventType.Release, new Point(10, 10));
        Assert.True(captured);

        node.Checked = true;
        Assert.Equal(ToggleableState.Indeterminate, semantics.ToggleableState);

        node.Indeterminate = false;
        Assert.Equal(ToggleableState.On, semantics.ToggleableState);
        Assert.Equal(1f, node.AnimValue);
    }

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
