using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>下拉菜单契约：菜单项激活、菜单落位锚点下方、本体只占锚点尺寸。</summary>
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

    [Fact]
    public void Dropdown_Occupies_Only_Anchor_And_Menu_Sits_Below_It()
    {
        var dropdown = new DropdownMenuNode();
        var anchor = new ContainerNode(new FixedSize(100, 32));
        var anchorMod = new PopupAnchorModifierNode();
        anchor.Modifiers.Add(anchorMod);
        anchorMod.ContentRoot.Add(new ContainerNode(new FixedSize(120, 90)));
        dropdown.Add(anchor);

        dropdown.Measure(Constraints.Loose(400, 300), new MeasureContext());
        dropdown.Place(Point.Zero, new PlacementContext());

        Assert.Equal(100, dropdown.Size.Width);
        Assert.Equal(32, dropdown.Size.Height);
        // 内容不在宿主树量测；内容根独立量测得内容尺寸。
        var popupRoot = anchorMod.ContentRoot;
        Assert.Equal(new Size(0, 0), popupRoot.Children[0].Size);
        popupRoot.Measure(Constraints.Loose(400, 300), new MeasureContext());
        Assert.Equal(new Size(120, 90), popupRoot.MeasuredSize);
        // 落位由统一放置计算给出：贴锚点下沿（y=32）、内容宽 120。
        var rect = anchorMod.ComputePlacement(
            anchorMod.ResolveAnchorBounds(), new Rect(0, 0, 400, 300), popupRoot.MeasuredSize, null);
        Assert.Equal(32, rect.Y);
        Assert.Equal(120, rect.Width);
    }

    [Fact]
    public void Dropdown_Without_Menu_Measures_As_Anchor()
    {
        var dropdown = new DropdownMenuNode();
        dropdown.Add(new ContainerNode(new FixedSize(80, 24)));

        dropdown.Measure(Constraints.Loose(400, 300), new MeasureContext());

        Assert.Equal(80, dropdown.Size.Width);
        Assert.Equal(24, dropdown.Size.Height);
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
        if (root.Modifiers.Find<KeyActivateModifierNode>()?.Holder is DropdownMenuItemComponent)
            return (ContainerNode)root;

        foreach (var child in root.Children)
        {
            try { return FindDropdownMenuItem(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("菜单项组装根未找到。");
    }

    private sealed class MenuItemHost(Action onClick, bool enabled) : Component
    {
        public override Element Render() =>
            DropdownMenuItem(onClick, enabled,
                new ContainerElement { Modifier = new SizeElement(40, 16) });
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
