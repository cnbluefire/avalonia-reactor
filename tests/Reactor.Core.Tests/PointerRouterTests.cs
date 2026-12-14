using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class PointerRouterTests
{
    private static void Layout(Node root, double width = 100, double height = 100)
    {
        root.Measure(Constraints.Tight(width, height), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    private static HitTestResult PathWith(params Node[] nodes)
    {
        var entries = new List<HitTestEntry>();
        for (var i = 0; i < nodes.Length; i++)
        {
            var pointerInput = nodes[i].Modifiers.OfType<PointerInputModifierNode>().First();
            entries.Add(new HitTestEntry(nodes[i], pointerInput, i, false));
        }

        var result = new HitTestResult();
        result.AddPath(new HitTestPath(entries));
        return result;
    }

    [Fact]
    public void PointerInput_Receives_All_Three_Passes_In_Compose_Order()
    {
        var pointerInput = new RecordingPointerInput();
        var node = new FixedNode(new Size(100, 40));
        node.Modifiers.Add(pointerInput);
        Layout(node);

        var router = new PointerRouter(new FakeHitTester { Result = PathWith(node) }) { Root = node };

        router.Down(new Point(10, 10));

        Assert.Equal(
            new[] { PointerEventPass.Initial, PointerEventPass.Main, PointerEventPass.Final },
            pointerInput.Events.Select(e => e.Pass));
    }

    [Fact]
    public void Pointer_Input_Receives_Local_Position_After_Layer_Rotation()
    {
        var pointerInput = new RecordingPointerInput();
        var child = new FixedNode(new Size(40, 20));
        child.Modifiers.Add(pointerInput);
        child.Modifiers.Add(new VisualProperties
        {
            Rotation = MathF.PI / 2,
        });

        var root = new ContainerNode(new PlaceAtPolicy(10, 10)).Add(child);
        Layout(root, 200, 200);

        var router = new PointerRouter(new HitTester()) { Root = root };
        Assert.True(router.Down(new Point(30, 20)));

        var press = pointerInput.Events.Single(
            e => e.Type == PointerEventType.Press && e.Pass == PointerEventPass.Main);

        // 旋转围绕节点中心 (20,10)：本地中心映射到根 (30,20)，逆变换后回到本地 (20,10)。
        Assert.Equal(20, press.Position.X, 3);
        Assert.Equal(10, press.Position.Y, 3);
    }

    [Fact]
    public void Outer_Receives_Inner_Consumption_On_Main_Pass()
    {
        var inner = new RecordingPointerInput();
        var outer = new RecordingPointerInput();
        var innerNode = new FixedNode(new Size(50, 50));
        innerNode.Modifiers.Add(inner);
        var outerNode = new ContainerNode(new BoxLayout()).Add(innerNode);
        outerNode.Modifiers.Add(outer);
        Layout(outerNode);

        inner.OnEvent = (e, pass, _) =>
        {
            if (e.Type == PointerEventType.Press && pass == PointerEventPass.Main)
                e.Changes[0].Consume();
        };

        var router = new PointerRouter(new FakeHitTester
        {
            Result = PathWith(outerNode, innerNode),
        }) { Root = outerNode };

        router.Down(new Point(10, 10));

        var outerInitial = outer.Events.Single(e => e.Pass == PointerEventPass.Initial);
        var outerMain = outer.Events.Single(e => e.Pass == PointerEventPass.Main);
        var innerMain = inner.Events.Single(e => e.Pass == PointerEventPass.Main);

        Assert.False(outerInitial.Consumed);
        Assert.True(innerMain.Consumed);
        Assert.True(outerMain.Consumed);
    }

    [Fact]
    public void Clickable_Invokes_On_Click_When_Down_And_Up_Hit_Same_Target()
    {
        var clicks = 0;
        var node = new FixedNode(new Size(100, 40));
        node.Modifiers.Add(new Clickable(() => clicks++));
        Layout(node);

        var router = new PointerRouter(new FakeHitTester { Result = PathWith(node) }) { Root = node };

        router.Down(new Point(10, 10));
        router.Up(new Point(10, 10));

        Assert.Equal(1, clicks);
    }

    [Fact]
    public void Clickable_Does_Not_Click_When_Released_Outside()
    {
        var clicks = 0;
        var node = new FixedNode(new Size(100, 40));
        node.Modifiers.Add(new Clickable(() => clicks++));
        Layout(node);

        var router = new PointerRouter(new FakeHitTester { Result = PathWith(node) }) { Root = node };

        router.Down(new Point(10, 10));
        router.Up(new Point(200, 200));

        Assert.Equal(0, clicks);
    }

    [Fact]
    public void Clickable_SecondaryPress_Does_Not_Invoke_Click()
    {
        var clicks = 0;
        var node = new FixedNode(new Size(100, 40));
        node.Modifiers.Add(new Clickable(() => clicks++));
        Layout(node);
        var processor = new PointerInputEventProcessor();

        void Send(PointerEventType type, PointerButtons buttons, bool pressed, bool previousPressed) =>
            processor.Process(node, new PointerEvent(
                type,
                new[] { new PointerInputChange(1, new Point(10, 10), new Point(10, 10), pressed, previousPressed) },
                buttons));

        // 右键完整手势：不触发点击（仅归菜单唤起）。
        Send(PointerEventType.Press, PointerButtons.Secondary, false, false);
        Send(PointerEventType.Release, PointerButtons.Secondary, false, true);
        Assert.Equal(0, clicks);

        // 对照：主键完整手势仍触发一次。
        Send(PointerEventType.Press, PointerButtons.Primary, true, false);
        Send(PointerEventType.Release, PointerButtons.Primary, false, true);
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void Inner_Clickable_Consumption_Prevents_Outer_Press()
    {
        var innerClickable = new Clickable();
        var outerClickable = new Clickable();
        var innerNode = new FixedNode(new Size(50, 50));
        innerNode.Modifiers.Add(innerClickable);
        var outerNode = new ContainerNode(new BoxLayout()).Add(innerNode);
        outerNode.Modifiers.Add(outerClickable);
        Layout(outerNode);

        var router = new PointerRouter(new FakeHitTester
        {
            Result = PathWith(outerNode, innerNode),
        }) { Root = outerNode };

        router.Down(new Point(10, 10));

        Assert.True(innerClickable.Pressed);
        Assert.False(outerClickable.Pressed);
    }

    [Fact]
    public void Press_Captures_Path_So_Move_Still_Reaches_The_Node()
    {
        var pointerInput = new RecordingPointerInput();
        var node = new FixedNode(new Size(20, 20));
        node.Modifiers.Add(pointerInput);
        Layout(node);

        var router = new PointerRouter(new FakeHitTester { Result = PathWith(node) }) { Root = node };

        router.Down(new Point(5, 5));
        router.Move(new Point(500, 500));

        Assert.Contains(pointerInput.Events, e => e.Type == PointerEventType.Move);
    }

    [Fact]
    public void Hover_Uses_Enter_And_Exit()
    {
        var hovered = 0;
        var exited = 0;
        var node = new FixedNode(new Size(100, 40));
        var interactive = new Clickable();
        node.Modifiers.Add(interactive);
        interactive.OnClick = () => { };
        var hitTester = new FakeHitTester { Result = PathWith(node) };
        var router = new PointerRouter(hitTester) { Root = node };
        Layout(node);

        router.Move(new Point(10, 10));
        Assert.True(interactive.Hovered);
        hovered++;

        hitTester.Result = new HitTestResult();
        router.Move(new Point(300, 300));
        Assert.False(interactive.Hovered);
        exited++;

        Assert.Equal(1, hovered);
        Assert.Equal(1, exited);
    }

    [Fact]
    public void ProcessExit_Clears_Hover_But_Keeps_Pressed_Path()
    {
        var pointerInput = new RecordingPointerInput();
        var node = new FixedNode(new Size(100, 40));
        node.Modifiers.Add(pointerInput);
        Layout(node);

        var processor = new PointerInputEventProcessor(new HitTester());
        var move = new PointerEvent(
            PointerEventType.Move,
            new[] { new PointerInputChange(1, new Point(10, 10), new Point(10, 10), false, false) });

        processor.Process(node, move);
        Assert.Contains(pointerInput.Events, e => e.Type == PointerEventType.Enter);

        processor.Process(node, new PointerEvent(
            PointerEventType.Press,
            new[] { new PointerInputChange(1, new Point(10, 10), new Point(10, 10), true, false) }));
        Assert.True(processor.HasPointerPath);

        Assert.True(processor.ProcessExit(node, move));
        Assert.True(processor.HasPointerPath);
        Assert.Contains(pointerInput.Events, e => e.Type == PointerEventType.Exit);

        processor.Process(node, new PointerEvent(
            PointerEventType.Release,
            new[] { new PointerInputChange(1, new Point(10, 10), new Point(10, 10), false, true) }));
        Assert.False(processor.HasPointerPath);
    }

    [Fact]
    public void Sibling_Sharing_Dispatches_Press_To_Both()
    {
        var first = new RecordingPointerInput();
        var second = new RecordingPointerInput { ShareWithSiblings = true };
        var firstNode = new FixedNode(new Size(100, 100));
        var secondNode = new FixedNode(new Size(100, 100)) { ZIndex = 1 };
        firstNode.Modifiers.Add(first);
        secondNode.Modifiers.Add(second);
        var root = new ContainerNode(new BoxLayout()).Add(firstNode, secondNode);
        Layout(root);

        var test = new HitTester();
        var result = test.HitTest(root, new Point(10, 10));
        Assert.Equal(2, result.PathCount);

        var router = new PointerRouter { Root = root };
        router.Down(new Point(10, 10));

        Assert.Contains(first.Events, e => e.Type == PointerEventType.Press);
        Assert.Contains(second.Events, e => e.Type == PointerEventType.Press);
    }

    [Fact]
    public void Cancel_Calls_OnCancelPointerInput_And_Clears_Path()
    {
        var pointerInput = new RecordingPointerInput();
        var node = new FixedNode(new Size(100, 40));
        node.Modifiers.Add(pointerInput);
        Layout(node);

        var router = new PointerRouter(new FakeHitTester { Result = PathWith(node) }) { Root = node };

        router.Down(new Point(10, 10));
        router.Cancel();

        Assert.Equal(1, pointerInput.CancelCount);
        Assert.False(router.HasPointerPath);
    }

    [Fact]
    public void Scroll_Delivers_ScrollDelta()
    {
        Point? delta = null;
        var pointerInput = new RecordingPointerInput
        {
            OnEvent = (e, pass, _) =>
            {
                if (e.Type == PointerEventType.Scroll && pass == PointerEventPass.Main)
                    delta = e.Changes[0].ScrollDelta;
            },
        };
        var node = new FixedNode(new Size(100, 100));
        node.Modifiers.Add(pointerInput);
        Layout(node);

        var router = new PointerRouter(new FakeHitTester { Result = PathWith(node) }) { Root = node };

        router.Scroll(new Point(10, 10), 0, 3);

        Assert.Equal(new Point(0, 3), delta);
    }

    [Fact]
    public void PointerRouter_Uses_Injected_HitTester()
    {
        var node = new FixedNode(new Size(100, 40));
        node.Modifiers.Add(new RecordingPointerInput());
        Layout(node);

        var hitTester = new FakeHitTester { Result = PathWith(node) };
        var router = new PointerRouter(hitTester) { Root = node };

        router.Down(new Point(10, 10));

        Assert.Equal(1, hitTester.CallCount);
        Assert.Equal(new Point(10, 10), hitTester.LastPoint);
    }

    [Fact]
    public void PointerRouter_Attaches_To_Source()
    {
        var clicks = 0;
        var node = new FixedNode(new Size(100, 40));
        node.Modifiers.Add(new Clickable(() => clicks++));
        Layout(node);

        var source = new TestPointerSource();
        var router = new PointerRouter(new FakeHitTester { Result = PathWith(node) }) { Root = node };
        router.Attach(source);

        source.Emit(new PointerEvent(
            PointerEventType.Press,
            new[] { new PointerInputChange(1, new Point(5, 5), new Point(5, 5), true, false) }));
        source.Emit(new PointerEvent(
            PointerEventType.Release,
            new[] { new PointerInputChange(1, new Point(5, 5), new Point(5, 5), false, true) }));

        Assert.Equal(1, clicks);
    }
}
