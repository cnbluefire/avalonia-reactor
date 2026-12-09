using System;
using System.Linq;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>声明层下拉菜单：合成浮层、菜单项点击选值并关闭。</summary>
public sealed class DropdownTests
{
    [Fact]
    public void Menu_Item_Click_Selects_And_Closes_Menu()
    {
        var scheduler = new ManualRecomposerScheduler();
        var component = new DropdownComponent();
        using var engine = new ComponentEngine(
            component, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var dropdown = Find<DropdownMenuNode>(root);
        var popup = Find<PopupNode>(root);
        Assert.Single(popup.Children);
        var panel = Assert.IsType<ContainerNode>(popup.Children[0]);
        Assert.Equal(2, panel.Children.OfType<MenuItemNode>().Count());

        // 锚点高 32，菜单居其下方；第一项中心约 (30, 32+18)。
        var processor = new PointerInputEventProcessor();
        Send(processor, root, PointerEventType.Press, new Point(30, 50));
        Send(processor, root, PointerEventType.Release, new Point(30, 50));
        scheduler.RunFrame();

        Assert.Equal("甲", DropdownComponent.Choice);
        Assert.Empty(popup.Children);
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

    private static T Find<T>(Node node) where T : Node
    {
        if (node is T match)
            return match;

        foreach (var child in node.Children)
        {
            try
            {
                return Find<T>(child);
            }
            catch (InvalidOperationException)
            {
            }
        }

        throw new InvalidOperationException($"未找到 {typeof(T).Name}。");
    }

    private sealed class DropdownComponent : Component
    {
        public static string? Choice;

        public override Element Render()
        {
            var (open, setOpen) = UseState(true);

            void Pick(string value)
            {
                Choice = value;
                setOpen(false);
            }

            return new DropdownMenuElement
            {
                Expanded = open,
                OnDismissRequest = () => setOpen(false),
                Anchor = new ContainerElement
                {
                    Layout = LayoutKind.Box,
                    Modifier = new SizeElement(100, 32),
                    Children = new Element[] { new TextElement { Text = "锚点" } },
                },
                Items = new Element[]
                {
                    new MenuItemElement
                    {
                        OnClick = () => Pick("甲"),
                        Children = new Element[] { new TextElement { Text = "甲" } },
                    },
                    new MenuItemElement
                    {
                        OnClick = () => Pick("乙"),
                        Children = new Element[] { new TextElement { Text = "乙" } },
                    },
                },
            };
        }
    }
}
