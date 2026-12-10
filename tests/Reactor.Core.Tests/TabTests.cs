using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>标签契约：激活触发、选中语义与指示条、禁用、行选择组。</summary>
public sealed class TabTests
{
    [Fact]
    public void Pointer_Click_Activates_And_Release_Outside_Does_Not()
    {
        var clicks = 0;
        var node = MakeTab(selected: false, onClick: () => clicks++);
        Layout(node, 72, 34);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(36, 17));
        Send(processor, node, PointerEventType.Release, new Point(36, 17));
        Assert.Equal(1, clicks);

        Send(processor, node, PointerEventType.Press, new Point(36, 17));
        Send(processor, node, PointerEventType.Release, new Point(300, 17));
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void Keyboard_Space_Activates_When_Focused()
    {
        var clicks = 0;
        var node = MakeTab(selected: false, onClick: () => clicks++);
        Layout(node, 72, 34);

        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Space, KeyEventType.KeyDown)));
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void Disabled_Ignores_Pointer_And_Keyboard()
    {
        var clicks = 0;
        var node = MakeTab(selected: false, onClick: () => clicks++, enabled: false);
        Layout(node, 72, 34);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(36, 17));
        Send(processor, node, PointerEventType.Release, new Point(36, 17));
        Assert.Equal(0, clicks);

        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
        Assert.Equal(0, clicks);
    }

    [Fact]
    public void Selected_Syncs_Semantics_And_Draws_Bottom_Indicator()
    {
        var node = MakeTab(selected: true, onClick: null);
        Layout(node, 72, 34);

        var semantics = node.Modifiers.Find<Semantics>()!;
        Assert.Equal(SemanticsRole.Tab, semantics.Role);
        Assert.True(semantics.Configuration.Get(SemanticsProperties.Selected));

        var fills = DrawOps(node).OfType<FillRoundedRectOp>().ToList();
        var indicator = Assert.Single(fills);
        Assert.Equal(3, indicator.Rect.Height);
        Assert.Equal(31, indicator.Rect.Y);

        TabControl.Update(node, selected: false, onClick: null, enabled: true);
        Assert.False(semantics.Configuration.Get(SemanticsProperties.Selected));
        Assert.DoesNotContain(DrawOps(node).OfType<FillRoundedRectOp>(), f => f.Rect.Height == 3);
    }

    [Fact]
    public void TabRow_Measures_Row_And_Marks_Selectable_Group()
    {
        var row = TabRowControl.Create(spacing: 4);
        row.Add(MakeTab(true, null), MakeTab(false, null));

        row.Measure(Constraints.Loose(500, 100), new MeasureContext());

        // 每标签宽 = 内容 40 + 左右内边距 32 = 72；总宽 72*2 + 间距 4。
        Assert.Equal(148, row.Size.Width);

        var semantics = row.Modifiers.Find<Semantics>()!;
        Assert.True(semantics.SelectableGroup);
    }

    static ContainerNode MakeTab(bool selected, System.Action? onClick, bool enabled = true)
    {
        var tab = TabControl.Create(selected, onClick, enabled);
        tab.Add(new ContainerNode(new FixedSize(40, 10)));
        return tab;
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
