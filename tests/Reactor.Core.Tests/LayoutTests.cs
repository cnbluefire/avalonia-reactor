using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class LayoutTests
{
    private static void Layout(Node root, double width, double height)
    {
        root.Measure(Constraints.Tight(width, height), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    [Fact]
    public void Place_At_Same_Position_Skips_Closure_Until_Arrange_Invalidated()
    {
        var policy = new CountingPlacePolicy();
        var child = new FixedNode(new Size(40, 20));
        var root = new ContainerNode(policy).Add(child);

        root.Measure(Constraints.Loose(200, 200), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
        Assert.Equal(1, policy.PlaceCount);

        // 位置未变且子树摆放合法：不重复执行摆放闭包。
        root.Place(Point.Zero, new PlacementContext());
        Assert.Equal(1, policy.PlaceCount);

        // 后代摆放失效冒泡后，下一次摆放重新执行闭包。
        child.InvalidateArrange();
        root.Place(Point.Zero, new PlacementContext());
        Assert.Equal(2, policy.PlaceCount);
    }

    private sealed class CountingPlacePolicy : MeasurePolicy
    {
        public int PlaceCount;

        public override MeasureResult Measure(
            MeasureScope scope,
            IReadOnlyList<Measurable> measurables,
            Constraints constraints)
        {
            var placeable = scope.Measure(
                measurables[0],
                Constraints.Loose(constraints.MaxWidth, constraints.MaxHeight));
            var size = constraints.Constrain(new Size(placeable.Width, placeable.Height));
            return scope.Layout(size.Width, size.Height, s =>
            {
                PlaceCount++;
                s.Place(placeable, 0, 0);
            });
        }
    }

    [Fact]
    public void Child_Growth_Propagates_To_Parent_In_Next_Measure()
    {
        var child = new FixedNode(new Size(50, 20));
        var column = new ContainerNode(new ColumnLayout()).Add(child);

        column.Measure(Constraints.Loose(200, 200), new MeasureContext());
        column.Place(Point.Zero, new PlacementContext());
        Assert.Equal(50, column.Size.Width);

        // 子变大并按契约失效：父同趟量测跟随变大，摆放不被剪枝跳过。
        child.Desired = new Size(80, 20);
        child.InvalidateMeasure();
        column.Measure(Constraints.Loose(200, 200), new MeasureContext());
        column.Place(Point.Zero, new PlacementContext());

        Assert.Equal(80, column.Size.Width);
        Assert.Equal(new Size(80, 20), child.Size);
        Assert.Equal(new Point(0, 0), child.Position);
    }

    [Fact]
    public void Column_Stacks_With_Spacing()
    {
        var column = new ContainerNode(new ColumnLayout(10)).Add(
            new FixedNode(new Size(50, 20)),
            new FixedNode(new Size(50, 30)));

        column.Measure(Constraints.Loose(200, 200), new MeasureContext());
        column.Place(new Point(5, 7), new PlacementContext());

        Assert.Equal(new Size(50, 60), column.Size);
        Assert.Equal(new Point(5, 7), column.Children[0].Position);
        Assert.Equal(new Point(5, 37), column.Children[1].Position);
    }

    [Fact]
    public void Row_Places_With_Spacing()
    {
        var row = new ContainerNode(new RowLayout(8)).Add(
            new FixedNode(new Size(40, 20)),
            new FixedNode(new Size(30, 25)));

        row.Measure(Constraints.Loose(200, 200), new MeasureContext());
        row.Place(new Point(100, 50), new PlacementContext());

        Assert.Equal(new Size(78, 25), row.Size);
        Assert.Equal(new Point(100, 50), row.Children[0].Position);
        Assert.Equal(new Point(148, 50), row.Children[1].Position);
    }

    [Fact]
    public void Box_Aligns_Child()
    {
        var box = new ContainerNode(new BoxLayout
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
        }).Add(new FixedNode(new Size(40, 20)));

        box.Measure(Constraints.Tight(100, 80), new MeasureContext());
        box.Place(Point.Zero, new PlacementContext());

        Assert.Equal(new Point(30, 60), box.Children[0].Position);
    }

    [Fact]
    public void Padding_Deflates_Measure_And_Offsets_Placement()
    {
        var box = new ContainerNode(new Padding(
            Thickness.All(10),
            new ColumnLayout(5))).Add(
            new FixedNode(new Size(50, 20)),
            new FixedNode(new Size(50, 30)));

        box.Measure(Constraints.Loose(200, 200), new MeasureContext());
        box.Place(new Point(100, 200), new PlacementContext());

        Assert.Equal(new Size(70, 75), box.Size);
        Assert.Equal(new Point(110, 210), box.Children[0].Position);
        Assert.Equal(new Point(110, 235), box.Children[1].Position);
    }

    [Fact]
    public void FillMax_Takes_Available_Space()
    {
        var box = new ContainerNode(new FillMax(new BoxLayout()))
            .Add(new FixedNode(new Size(20, 10)));

        box.Measure(Constraints.Tight(120, 90), new MeasureContext());
        box.Place(Point.Zero, new PlacementContext());

        Assert.Equal(new Size(120, 90), box.Size);
    }

    [Fact]
    public void TextNode_Uses_Shaper_And_Caches_Layout()
    {
        var shaper = new FixedTextShaper();
        var text = new TextNode(shaper, "hello", TextStyle.Default with { Color = Color.FromRgb(255, 255, 255) });

        text.Measure(Constraints.Loose(200, 200), new MeasureContext { TextShaper = shaper });
        var first = text.LastLayout;
        text.Measure(Constraints.Loose(200, 200), new MeasureContext { TextShaper = shaper });

        Assert.NotNull(first);
        Assert.Same(first, text.LastLayout);
        Assert.Equal(1, shaper.CreateCount);
        Assert.Equal(new Size(40, 16), text.Size);
    }

    [Fact]
    public void TextNode_Remeasures_When_Text_Changes()
    {
        var shaper = new FixedTextShaper();
        var text = new TextNode(shaper, "a", TextStyle.Default);

        text.Measure(Constraints.Loose(200, 200), new MeasureContext { TextShaper = shaper });
        text.Text = "abc";
        text.Measure(Constraints.Loose(200, 200), new MeasureContext { TextShaper = shaper });

        Assert.Equal(2, shaper.CreateCount);
        Assert.Equal(24, text.Size.Width);
    }
}
