using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Reactor.Declarative;
using Controls = Reactor.Declarative.Controls;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>下拉菜单契约：菜单项激活（点击/键盘/禁用）。</summary>
public sealed class DropdownTests
{
    [Fact]
    public void MenuItem_Click_And_Space_Activate_Disabled_Ignores()
    {
        var clicks = 0;
        var (engine1, item) = MakeItem(() => clicks++);
        using var _1 = engine1;
        Layout(engine1.Root!, 120, 36);
        var processor = new PointerInputEventProcessor();

        Send(processor, item, PointerEventType.Press, new Point(60, 18));
        Send(processor, item, PointerEventType.Release, new Point(60, 18));
        Assert.Equal(1, clicks);

        var owner = new FocusOwner(engine1.Root!);
        Assert.True(owner.RequestFocus(item.Modifiers.Find<Focusable>()!));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
        Assert.Equal(2, clicks);

        var disabledClicks = 0;
        var (engine2, disabled) = MakeItem(() => disabledClicks++, enabled: false);
        using var _2 = engine2;
        Layout(disabled, 120, 36);
        Send(processor, disabled, PointerEventType.Press, new Point(60, 18));
        Send(processor, disabled, PointerEventType.Release, new Point(60, 18));
        Assert.Equal(0, disabledClicks);
    }

    static (ComponentEngine Engine, ContainerNode Node) MakeItem(Action onClick, bool enabled = true)
    {
        var engine = new ComponentEngine(
            new MenuItemHost(onClick, enabled), new FixedTextShaper(),
            scheduler: new ManualRecomposerScheduler());
        engine.Mount();
        return (engine, FindDropdownMenuItem(engine.Root!));
    }

    static ContainerNode FindDropdownMenuItem(Node root)
    {
        if (root.Modifiers.Find<KeyActivateModifierNode>()?.Holder is Controls.ControlRenders.DropdownMenuItemSlot)
            return (ContainerNode)root;

        foreach (var child in root.Children)
        {
            try { return FindDropdownMenuItem(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("菜单项组装根未找到。");
    }

    private sealed record MenuItemHost(Action onClick, bool enabled) : Element, IComposableElement, IHasDelegatesElement
    {

        public override Element? Render(RenderContext ctx) =>
            new Controls.DropdownMenuItem(onClick, Enabled: enabled, LeadingIcon: new Box { Modifier = new SizeElement(40, 16) }, Children: new Element[] { });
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
