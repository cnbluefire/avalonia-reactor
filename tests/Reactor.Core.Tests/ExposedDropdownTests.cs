using System;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>下拉选择头契约：量测、点击/键盘展开意图、语义展开动作、禁用。</summary>
public sealed class ExposedDropdownTests
{
    [Fact]
    public void Measure_Uses_Desired_Width_And_Text_Height()
    {
        var node = new ExposedDropdownAnchorNode(new FixedTextShaper(), "AB");
        node.Measure(Constraints.Loose(500, 100), new MeasureContext());
        Assert.Equal(200, node.Size.Width);
        Assert.Equal(32, node.Size.Height);

        var narrow = new ExposedDropdownAnchorNode(new FixedTextShaper(), "AB", width: 100);
        narrow.Measure(Constraints.Loose(500, 100), new MeasureContext());
        Assert.Equal(100, narrow.Size.Width);
    }

    [Fact]
    public void Click_Toggles_And_Release_Outside_Does_Not()
    {
        var toggles = 0;
        var node = new ExposedDropdownAnchorNode(new FixedTextShaper(), "值", onToggleExpand: () => toggles++);
        Layout(node, 200, 32);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(100, 16));
        Send(processor, node, PointerEventType.Release, new Point(100, 16));
        Assert.Equal(1, toggles);

        Send(processor, node, PointerEventType.Press, new Point(100, 16));
        Send(processor, node, PointerEventType.Release, new Point(400, 16));
        Assert.Equal(1, toggles);
    }

    [Fact]
    public void Keyboard_Space_And_Down_Open_When_Closed()
    {
        var toggles = 0;
        var node = new ExposedDropdownAnchorNode(new FixedTextShaper(), "值", onToggleExpand: () => toggles++);
        Layout(node, 200, 32);
        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Space, KeyEventType.KeyDown)));
        Assert.Equal(1, toggles);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Down, KeyEventType.KeyDown)));
        Assert.Equal(2, toggles);

        node.Expanded = true;
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Down, KeyEventType.KeyDown)));
        Assert.Equal(2, toggles);
    }

    [Fact]
    public void Disabled_Ignores_Click_And_Keys()
    {
        var toggles = 0;
        var node = new ExposedDropdownAnchorNode(
            new FixedTextShaper(), "值", onToggleExpand: () => toggles++, enabled: false);
        Layout(node, 200, 32);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(100, 16));
        Send(processor, node, PointerEventType.Release, new Point(100, 16));
        Assert.Equal(0, toggles);

        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Space, KeyEventType.KeyDown)));
        Assert.Equal(0, toggles);
    }

    [Fact]
    public void Semantics_Expanded_And_Directional_Actions_Follow_State()
    {
        var toggles = 0;
        var node = new ExposedDropdownAnchorNode(new FixedTextShaper(), "值", onToggleExpand: () => toggles++);
        var semantics = node.Modifiers.Find<Semantics>()!;

        Assert.Equal(SemanticsRole.DropDownList, semantics.Role);
        Assert.False(semantics.Expanded);

        semantics.Configuration.Get(SemanticsProperties.OnExpand)!();
        Assert.Equal(1, toggles);
        semantics.Configuration.Get(SemanticsProperties.OnCollapse)!();
        Assert.Equal(1, toggles);

        node.Expanded = true;
        Assert.True(semantics.Expanded);
        semantics.Configuration.Get(SemanticsProperties.OnExpand)!();
        Assert.Equal(1, toggles);
        semantics.Configuration.Get(SemanticsProperties.OnCollapse)!();
        Assert.Equal(2, toggles);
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
