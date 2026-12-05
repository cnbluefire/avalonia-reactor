using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class HitTestTests
{
    [Fact]
    public void HitTest_Returns_Deepest_Node()
    {
        var first = new FixedNode(new Size(50, 50));
        var second = new FixedNode(new Size(50, 50));
        var root = new ContainerNode(new ColumnLayout()).Add(first, second);

        root.Measure(Constraints.Tight(100, 100), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var hit = root.HitTest(new Point(10, 10), new HitTestContext());

        Assert.Same(first, hit);
    }

    [Fact]
    public void Higher_ZIndex_Wins_When_Nodes_Overlap()
    {
        var bottom = new FixedNode(new Size(100, 100));
        var top = new FixedNode(new Size(100, 100)) { ZIndex = 1 };
        var root = new ContainerNode(new BoxLayout()).Add(bottom, top);

        root.Measure(Constraints.Tight(100, 100), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var hit = root.HitTest(new Point(10, 10), new HitTestContext());

        Assert.Same(top, hit);
    }

    [Fact]
    public void Clip_Excludes_Points_Outside()
    {
        var child = new FixedNode(new Size(200, 200));
        var root = new ContainerNode(new BoxLayout()).Add(child);
        root.Modifiers.Add(new Clip());
        root.Measure(Constraints.Tight(50, 50), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        Assert.NotNull(root.HitTest(new Point(10, 10), new HitTestContext()));
        Assert.Null(root.HitTest(new Point(100, 100), new HitTestContext()));
    }

    [Fact]
    public void HitTestVisible_False_Returns_Null()
    {
        var node = new FixedNode(new Size(50, 50)) { IsHitTestVisible = false };
        node.Measure(Constraints.Tight(50, 50), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        Assert.Null(node.HitTest(new Point(10, 10), new HitTestContext()));
    }

    [Fact]
    public void HitTester_Uses_Context()
    {
        var node = new FixedNode(new Size(50, 50));
        node.Measure(Constraints.Tight(50, 50), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var tester = new HitTester();

        Assert.Same(node, tester.HitTest(node, new Point(10, 10)));
        Assert.Null(tester.HitTest(node, new Point(100, 100)));
    }
}
