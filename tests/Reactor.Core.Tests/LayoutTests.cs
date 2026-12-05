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
