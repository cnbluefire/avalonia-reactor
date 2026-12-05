using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class HitTestTests
{
    private static T WithPointerInput<T>(T node, PointerInputModifierNode pointerInput)
        where T : Node
    {
        node.Modifiers.Add(pointerInput);
        return node;
    }

    private static void Layout(Node root, double width, double height)
    {
        root.Measure(Constraints.Tight(width, height), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    /// <summary>故意让子节点在无界约束下测量，用来测试“父不裁剪时越界子节点仍可命中”。</summary>
    private sealed class OverflowPolicy : MeasurePolicy
    {
        public override MeasureResult Measure(
            MeasureScope scope,
            IReadOnlyList<Measurable> measurables,
            Constraints constraints)
        {
            var placeables = new List<Placeable>();
            var width = 0.0;
            var height = 0.0;

            foreach (var measurable in measurables)
            {
                var placeable = scope.Measure(measurable, Constraints.Infinity);
                placeables.Add(placeable);
                width = Math.Max(width, placeable.Width);
                height = Math.Max(height, placeable.Height);
            }

            var size = constraints.Constrain(new Size(width, height));
            return scope.Layout(size.Width, size.Height, s =>
            {
                foreach (var placeable in placeables)
                    s.Place(placeable, 0, 0);
            });
        }
    }

    [Fact]
    public void HitTest_Returns_Deepest_Pointer_Input()
    {
        var first = WithPointerInput(new FixedNode(new Size(50, 50)), new RecordingPointerInput());
        var second = WithPointerInput(new FixedNode(new Size(50, 50)), new RecordingPointerInput());
        var root = new ContainerNode(new ColumnLayout()).Add(first, second);

        Layout(root, 100, 100);

        var path = Assert.Single(root.HitTest(new Point(10, 10)).Paths);

        Assert.Same(first, path[0].Node);
    }

    [Fact]
    public void Plain_Layout_Node_Is_Not_A_Hit_Target()
    {
        var child = new FixedNode(new Size(50, 50));
        var root = new ContainerNode(new BoxLayout()).Add(child);

        Layout(root, 100, 100);

        Assert.Empty(root.HitTest(new Point(10, 10)).Paths);
    }

    [Fact]
    public void Higher_ZIndex_Wins_When_Nodes_Overlap()
    {
        var bottom = WithPointerInput(new FixedNode(new Size(100, 100)), new RecordingPointerInput());
        var top = WithPointerInput(new FixedNode(new Size(100, 100)) { ZIndex = 1 }, new RecordingPointerInput());
        var root = new ContainerNode(new BoxLayout()).Add(bottom, top);

        Layout(root, 100, 100);

        var path = Assert.Single(root.HitTest(new Point(10, 10)).Paths);

        Assert.Same(top, path[0].Node);
    }

    [Fact]
    public void Sibling_Sharing_Produces_Multiple_Paths()
    {
        var sharing = WithPointerInput(new FixedNode(new Size(100, 100)), new RecordingPointerInput());
        var top = WithPointerInput(new FixedNode(new Size(100, 100)) { ZIndex = 1 }, new RecordingPointerInput
        {
            ShareWithSiblings = true,
        });
        var root = new ContainerNode(new BoxLayout()).Add(sharing, top);

        Layout(root, 100, 100);

        var result = root.HitTest(new Point(10, 10));

        Assert.Equal(2, result.PathCount);
        Assert.Contains(result.Paths, p => ReferenceEquals(p[0].Node, sharing));
        Assert.Contains(result.Paths, p => ReferenceEquals(p[0].Node, top));
    }

    [Fact]
    public void Clip_Excludes_Points_Outside_And_Descendants()
    {
        var child = WithPointerInput(new FixedNode(new Size(200, 200)), new RecordingPointerInput());
        var root = new ContainerNode(new BoxLayout()).Add(child);
        root.Modifiers.Add(new Clip());

        Layout(root, 50, 50);

        Assert.Single(root.HitTest(new Point(10, 10)).Paths);
        Assert.Empty(root.HitTest(new Point(100, 100)).Paths);
    }

    [Fact]
    public void Out_Of_Bounds_Child_Is_Hit_When_Parent_Does_Not_Clip()
    {
        var child = WithPointerInput(new FixedNode(new Size(200, 200)), new RecordingPointerInput());
        var root = new ContainerNode(new OverflowPolicy()).Add(child);

        Layout(root, 50, 50);

        var path = Assert.Single(root.HitTest(new Point(100, 100)).Paths);

        Assert.Same(child, path[0].Node);
    }

    [Fact]
    public void Intercept_Out_Of_Bounds_Child_Keeps_Parent_In_Path()
    {
        var child = WithPointerInput(new FixedNode(new Size(200, 200)), new RecordingPointerInput());
        var root = new ContainerNode(new OverflowPolicy()).Add(child);
        root.Modifiers.Add(new RecordingPointerInput { InterceptOutOfBounds = true });

        Layout(root, 50, 50);

        var path = Assert.Single(root.HitTest(new Point(100, 100)).Paths);

        Assert.Equal(2, path.Count);
        Assert.Same(root, path[0].Node);
        Assert.Same(child, path[1].Node);
    }

    [Fact]
    public void Without_Interception_Out_Of_Bounds_Child_Is_The_Only_Path_Entry()
    {
        var child = WithPointerInput(new FixedNode(new Size(200, 200)), new RecordingPointerInput());
        var root = new ContainerNode(new OverflowPolicy()).Add(child);
        root.Modifiers.Add(new RecordingPointerInput());

        Layout(root, 50, 50);

        var path = Assert.Single(root.HitTest(new Point(100, 100)).Paths);

        Assert.Single(path);
        Assert.Same(child, path[0].Node);
    }

    [Fact]
    public void HitTest_Does_Not_Look_At_Opacity()
    {
        var node = WithPointerInput(
            new FixedNode(new Size(50, 50)) { Opacity = 0 },
            new RecordingPointerInput());

        Layout(node, 50, 50);

        Assert.Single(node.HitTest(new Point(10, 10)).Paths);
    }

    [Fact]
    public void Half_Open_Edge_Hits_Next_Sibling()
    {
        var first = WithPointerInput(new FixedNode(new Size(50, 50)), new RecordingPointerInput());
        var second = WithPointerInput(new FixedNode(new Size(50, 50)), new RecordingPointerInput());
        var root = new ContainerNode(new RowLayout()).Add(first, second);

        Layout(root, 100, 50);

        var path = Assert.Single(root.HitTest(new Point(50, 10)).Paths);

        Assert.Same(second, path[0].Node);
    }

    [Fact]
    public void HitTestVisible_False_Removes_Node_From_Path()
    {
        var node = WithPointerInput(
            new FixedNode(new Size(50, 50)) { IsHitTestVisible = false },
            new RecordingPointerInput());

        Layout(node, 50, 50);

        Assert.Empty(node.HitTest(new Point(10, 10)).Paths);
    }

    [Fact]
    public void Touch_Expands_Hit_Bounds_To_Minimum_Target()
    {
        var node = WithPointerInput(new FixedNode(new Size(10, 10)), new RecordingPointerInput());

        Layout(node, 10, 10);

        Assert.Empty(node.HitTest(new Point(15, 15)).Paths);
        Assert.Single(node.HitTest(new Point(15, 15), new HitTestContext
        {
            IsTouchEvent = true,
            MinimumTouchTargetSize = 48,
        }).Paths);
    }

    [Fact]
    public void HitTester_Returns_Path()
    {
        var node = WithPointerInput(new FixedNode(new Size(50, 50)), new RecordingPointerInput());

        Layout(node, 50, 50);

        var tester = new HitTester();

        Assert.Single(tester.HitTest(node, new Point(10, 10)).Paths);
        Assert.Empty(tester.HitTest(node, new Point(100, 100)).Paths);
    }
}

internal sealed class RecordingPointerInput : PointerInputModifierNode
{
    public bool ShareWithSiblings { get; set; }

    public bool InterceptOutOfBounds { get; set; }

    public List<(PointerEventType Type, PointerEventPass Pass, bool Consumed, Point Position)> Events { get; } = new();

    public int CancelCount { get; private set; }

    public Action<PointerEvent, PointerEventPass, Size>? OnEvent { get; set; }

    public override bool SharePointerInputWithSiblings => ShareWithSiblings;

    public override bool InterceptOutOfBoundsChildEvents => InterceptOutOfBounds;

    public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        OnEvent?.Invoke(pointerEvent, pass, size);

        Events.Add((
            pointerEvent.Type,
            pass,
            pointerEvent.Changes.Count > 0 && pointerEvent.Changes[0].IsConsumed,
            pointerEvent.Position));
    }

    public override void OnCancelPointerInput() => CancelCount++;
}
