using System;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>右键菜单契约：右键点位开锚、左键不开、点项激活并关闭、外点关闭。</summary>
public sealed class ContextMenuTests
{
    [Fact]
    public async Task RightPress_Opens_At_Click_Point_And_Item_Activates()
    {
        Activated = null;
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new Host(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        Send(processor, root, PointerEventType.Press, new Point(50, 30), PointerButtons.Secondary);
        scheduler.RunFrame();
        Layout(root);

        var popup = Find<PopupNode>(root);
        Assert.Single(popup.Children);
        // 面板贴在点击点（50, 30）。
        Assert.Equal(50, popup.Children[0].Position.X);
        Assert.Equal(30, popup.Children[0].Position.Y);

        // 首项中心：(50+10, 30+18)。
        Click(processor, root, new Point(60, 48));
        scheduler.RunFrame();

        Assert.Equal("甲", Activated);
        // 面板离场动画保留 167ms，推进时钟后才摘除。
        await AdvancePastExit(clock, scheduler);
        Assert.Empty(popup.Children);
    }

    [Fact]
    public async Task LeftPress_Does_Not_Open_And_OutsidePress_Closes()
    {
        Activated = null;
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new Host(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        Click(processor, root, new Point(50, 30));
        scheduler.RunFrame();
        Assert.Empty(Find<PopupNode>(root).Children);

        Send(processor, root, PointerEventType.Press, new Point(50, 30), PointerButtons.Secondary);
        scheduler.RunFrame();
        Layout(root);
        Assert.Single(Find<PopupNode>(root).Children);

        Send(processor, root, PointerEventType.Press, new Point(400, 400), PointerButtons.Primary);
        scheduler.RunFrame();

        await AdvancePastExit(clock, scheduler);
        Assert.Empty(Find<PopupNode>(root).Children);
        Assert.Null(Activated);
    }

    /// <summary>推进手动帧钟越过离场保留时长（167ms），期间反复跑调度帧让协调器摘除离场节点。</summary>
    static async Task AdvancePastExit(ManualFrameClock clock, ManualRecomposerScheduler scheduler)
    {
        for (var i = 0; i < 10; i++)
        {
            clock.Advance(50_000_000);
            scheduler.RunFrame();
            await Task.Delay(1);
        }
    }

    static void Layout(Node root)
    {
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    static void Click(PointerInputEventProcessor processor, Node root, Point position)
    {
        Send(processor, root, PointerEventType.Press, position, PointerButtons.Primary);
        Send(processor, root, PointerEventType.Release, position, PointerButtons.Primary);
    }

    static void Send(
        PointerInputEventProcessor processor, Node root, PointerEventType type, Point position, PointerButtons buttons) =>
        processor.Process(root, new PointerEvent(
            type,
            new[]
            {
                new PointerInputChange(
                    1, position, position,
                    pressed: type == PointerEventType.Press,
                    previousPressed: type == PointerEventType.Release),
            },
            buttons));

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

    private static string? Activated;

    private sealed class Host : Component
    {
        public override Element Render() =>
            ContextMenu(
                new ContainerElement
                {
                    Layout = LayoutKind.Box,
                    Modifier = new SizeElement(200, 100),
                    Children = new Element[] { new TextElement { Text = "右键此处" } },
                },
                new Element[]
                {
                    DropdownMenuItem(() => Activated = "甲", content: new TextElement { Text = "甲" }),
                    DropdownMenuItem(() => Activated = "乙", content: new TextElement { Text = "乙" }),
                });
    }
}
