using System;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>可编辑下拉头契约：内嵌编辑回写、箭头展开意图、↓/Enter 拦截、禁用、语义。</summary>
public sealed class EditableDropdownTests
{
    [Fact]
    public void Editing_Field_Reports_Value_Changes()
    {
        string? changed = null;
        EditableDropdownAnchorNode node = null!;
        node = new EditableDropdownAnchorNode(new FixedTextShaper(), "AB",
            v =>
            {
                changed = v;
                node.Value = v;
            });
        Layout(node, 200, 32);

        var processor = new PointerInputEventProcessor();
        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Field.Modifiers.Find<Focusable>()!));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.End, KeyEventType.KeyDown)));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Unknown, KeyEventType.KeyDown, text: "C")));

        Assert.Equal("ABC", changed);
        Assert.Equal("ABC", node.Value);
    }

    [Fact]
    public void Chevron_Click_Toggles_And_Field_Click_Does_Not()
    {
        var toggles = 0;
        var node = new EditableDropdownAnchorNode(new FixedTextShaper(), "AB", onToggleExpand: () => toggles++);
        Layout(node, 200, 32);
        var processor = new PointerInputEventProcessor();

        // 文本区点击只定光标，不展开。
        Send(processor, node, PointerEventType.Press, new Point(30, 16));
        Send(processor, node, PointerEventType.Release, new Point(30, 16));
        Assert.Equal(0, toggles);

        // 箭头区（右端 12px 内边距 + 字形宽约 8）：x=195 落入。
        Send(processor, node, PointerEventType.Press, new Point(195, 16));
        Assert.True(toggles == 0, $"afterPress={toggles}");
        Send(processor, node, PointerEventType.Release, new Point(195, 16));
        Assert.True(toggles == 1, $"afterRelease={toggles}");

        // 界外抬起不展开。
        Send(processor, node, PointerEventType.Press, new Point(195, 16));
        Send(processor, node, PointerEventType.Release, new Point(400, 16));
        Assert.True(toggles == 1, $"toggles={toggles}");
    }

    [Fact]
    public void Down_Opens_When_Closed_And_Enter_Submits()
    {
        var toggles = 0;
        var done = 0;
        var node = new EditableDropdownAnchorNode(new FixedTextShaper(), "AB",
            onToggleExpand: () => toggles++) { OnDone = () => done++ };
        Layout(node, 200, 32);
        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Field.Modifiers.Find<Focusable>()!));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Down, KeyEventType.KeyDown)));
        Assert.Equal(1, toggles);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
        Assert.Equal(1, done);

        // 展开后 ↓ 放行（不重复触发）。
        node.Expanded = true;
        owner.DispatchKeyEvent(new KeyEvent(Key.Down, KeyEventType.KeyDown));
        Assert.Equal(1, toggles);
    }

    [Fact]
    public void Disabled_Ignores_Editing_And_Chevron()
    {
        var toggles = 0;
        string? changed = null;
        var node = new EditableDropdownAnchorNode(new FixedTextShaper(), "AB",
            v => changed = v, onToggleExpand: () => toggles++, enabled: false);
        Layout(node, 200, 32);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(195, 16));
        Send(processor, node, PointerEventType.Release, new Point(195, 16));
        Assert.Equal(0, toggles);

        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Field.Modifiers.Find<Focusable>()!));
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Unknown, KeyEventType.KeyDown, text: "X")));
        Assert.Null(changed);
    }

    [Fact]
    public void Semantics_DropDownList_With_EditableText_And_Directional_Actions()
    {
        var toggles = 0;
        var node = new EditableDropdownAnchorNode(new FixedTextShaper(), "AB",
            onToggleExpand: () => toggles++);
        var semantics = node.Modifiers.Find<Semantics>()!;

        Assert.Equal(SemanticsRole.DropDownList, semantics.Role);
        Assert.Equal("AB", semantics.EditableText);
        Assert.False(semantics.Expanded);

        semantics.Configuration.Get(SemanticsProperties.OnExpand)!();
        Assert.Equal(1, toggles);

        node.Expanded = true;
        Assert.True(semantics.Expanded);
        semantics.Configuration.Get(SemanticsProperties.OnCollapse)!();
        Assert.Equal(2, toggles);

        node.Value = "CD";
        Assert.Equal("CD", semantics.EditableText);
        Assert.Equal("CD", node.Field.Value);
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
