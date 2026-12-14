using Reactor.Core;
using Xunit;
using Point = Reactor.Core.Point;

namespace Reactor.Core.Tests;

/// <summary>Row/Column 权重分配（Compose 口径）与 Box/Row/Column 逐子项自身对齐回退规则。</summary>
public sealed class AlignmentWeightTests
{
    private static FixedNode Weighted(Size desired, float weight, bool fill = true)
    {
        var node = new FixedNode(desired);
        node.Modifiers.AddPinned(new WeightPlacement { Weight = weight, Fill = fill });
        return node;
    }

    [Fact]
    public void Row_Weight_Fills_Remaining_Bounded()
    {
        var a = new FixedNode(new Size(50, 10));
        var w = Weighted(new Size(10, 10), 1);
        var b = new FixedNode(new Size(50, 10));
        var row = new ContainerNode(new RowLayout()).Add(a, w, b);

        row.Measure(Constraints.Loose(300, 100), new MeasureContext());
        row.Place(Point.Zero, new PlacementContext());

        Assert.Equal(new Size(200, 10), w.ArrangedSize);
        Assert.Equal(new Point(50, 0), w.Position);
        Assert.Equal(new Point(250, 0), b.Position);
    }

    [Fact]
    public void Row_Weights_Split_Proportionally_With_Spacing()
    {
        var w1 = Weighted(new Size(0, 10), 1);
        var w2 = Weighted(new Size(0, 10), 2);
        var row = new ContainerNode(new RowLayout(spacing: 10)).Add(w1, w2);

        row.Measure(Constraints.Loose(310, 100), new MeasureContext());
        row.Place(Point.Zero, new PlacementContext());

        // 剩余 300（扣 1 个间距 10）按 1:2 分 → 100 / 200。
        Assert.Equal(100, w1.ArrangedSize.Width);
        Assert.Equal(200, w2.ArrangedSize.Width);
        Assert.Equal(new Point(110, 0), w2.Position);
    }

    [Fact]
    public void Row_Weight_FillFalse_Keeps_Desired_Size()
    {
        var w = Weighted(new Size(30, 10), 1, fill: false);
        var b = new FixedNode(new Size(50, 10));
        var row = new ContainerNode(new RowLayout()).Add(w, b);

        row.Measure(Constraints.Loose(300, 100), new MeasureContext());
        row.Place(Point.Zero, new PlacementContext());

        Assert.Equal(30, w.ArrangedSize.Width);
        Assert.Equal(new Point(30, 0), b.Position);
    }

    /// <summary>排列期拉伸再分配：量测按 300 界分配后被父槽拉到 500，加权子项吃多出的 200，
    /// 其后兄弟随之贴右缘（选择头被容器拉宽时箭头跟随的既有契约，如 ComboBox 面板跟随拉伸宽）。</summary>
    [Fact]
    public void Row_Weight_Redistributes_ArrangeStretch()
    {
        var a = new FixedNode(new Size(50, 10));
        var w = Weighted(new Size(10, 10), 1);
        var b = new FixedNode(new Size(50, 10));
        var row = new ContainerNode(new RowLayout()).Add(a, w, b);

        row.Measure(Constraints.Loose(300, 100), new MeasureContext());
        row.ArrangeAt(0, 0, new Size(500, 10));

        Assert.Equal(new Size(400, 10), w.ArrangedSize);
        Assert.Equal(new Point(450, 0), b.Position);
    }

    [Fact]
    public void Row_Weight_Ignored_When_MainAxis_Infinite()
    {
        var w = Weighted(new Size(30, 10), 1);
        var b = new FixedNode(new Size(50, 10));
        var row = new ContainerNode(new RowLayout()).Add(w, b);

        row.Measure(Constraints.Loose(double.PositiveInfinity, 100), new MeasureContext());
        row.Place(Point.Zero, new PlacementContext());

        Assert.Equal(30, w.ArrangedSize.Width);
        Assert.Equal(new Point(30, 0), b.Position);
        Assert.Equal(80, row.MeasuredSize.Width);
    }

    [Fact]
    public void Column_Weight_Fills_Remaining_Bounded()
    {
        var a = new FixedNode(new Size(10, 50));
        var w = Weighted(new Size(10, 10), 1);
        var b = new FixedNode(new Size(10, 50));
        var column = new ContainerNode(new ColumnLayout()).Add(a, w, b);

        column.Measure(Constraints.Loose(100, 300), new MeasureContext());
        column.Place(Point.Zero, new PlacementContext());

        Assert.Equal(new Size(10, 200), w.ArrangedSize);
        Assert.Equal(new Point(0, 250), b.Position);
    }

    [Fact]
    public void SpacerNode_Weight_Fills_Remaining()
    {
        var a = new FixedNode(new Size(50, 10));
        var spacer = new SpacerNode();
        var b = new FixedNode(new Size(50, 10));
        var row = new ContainerNode(new RowLayout()).Add(a, spacer, b);

        row.Measure(Constraints.Loose(300, 100), new MeasureContext());
        row.Place(Point.Zero, new PlacementContext());

        Assert.Equal(200, spacer.ArrangedSize.Width);
        Assert.Equal(new Point(250, 0), b.Position);
    }

    [Fact]
    public void SpacerNode_ZeroWeight_Measures_Zero()
    {
        var spacer = new SpacerNode { Weight = 0 };
        var b = new FixedNode(new Size(50, 10));
        var row = new ContainerNode(new RowLayout()).Add(spacer, b);

        row.Measure(Constraints.Loose(300, 100), new MeasureContext());
        row.Place(Point.Zero, new PlacementContext());

        Assert.Equal(0, spacer.ArrangedSize.Width);
        Assert.Equal(new Point(0, 0), b.Position);
    }

    [Fact]
    public void Box_PerChildAlign_Overrides_ContentFallback()
    {
        var plain = new FixedNode(new Size(20, 10));
        var corner = new FixedNode(new Size(20, 10));
        corner.Modifiers.AddPinned(new AlignPlacement
        {
            Horizontal = HorizontalAlignment.Right,
            Vertical = VerticalAlignment.Bottom,
        });
        var box = new ContainerNode(new BoxLayout
        {
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        }).Add(plain, corner);

        box.Measure(Constraints.Tight(200, 100), new MeasureContext());
        box.Place(Point.Zero, new PlacementContext());

        // 无修饰器子项回退内容对齐（居中）；有修饰器子项按自身（右下）。
        Assert.Equal(new Point(90, 45), plain.Position);
        Assert.Equal(new Point(180, 90), corner.Position);
    }

    [Fact]
    public void Column_CrossAxis_PerChildAlign_WithinStretchContent()
    {
        var left = new FixedNode(new Size(20, 10));
        var right = new FixedNode(new Size(20, 10));
        right.Modifiers.AddPinned(new AlignPlacement { Horizontal = HorizontalAlignment.Right });
        var column = new ContainerNode(new ColumnLayout
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        }).Add(left, right);

        column.Measure(Constraints.Tight(200, 100), new MeasureContext());
        column.Place(Point.Zero, new PlacementContext());

        Assert.Equal(new Point(0, 0), left.Position);
        Assert.Equal(200, left.ArrangedSize.Width);
        Assert.Equal(new Point(180, 10), right.Position);
        Assert.Equal(20, right.ArrangedSize.Width);
    }

    [Fact]
    public void Row_CrossAxis_PerChildAlign_WithinStretchContent()
    {
        var bottom = new FixedNode(new Size(10, 20));
        bottom.Modifiers.AddPinned(new AlignPlacement { Vertical = VerticalAlignment.Bottom });
        var row = new ContainerNode(new RowLayout
        {
            VerticalContentAlignment = VerticalAlignment.Stretch,
        }).Add(bottom);

        row.Measure(Constraints.Tight(200, 100), new MeasureContext());
        row.Place(Point.Zero, new PlacementContext());

        Assert.Equal(new Point(0, 80), bottom.Position);
        Assert.Equal(20, bottom.ArrangedSize.Height);
    }
}
