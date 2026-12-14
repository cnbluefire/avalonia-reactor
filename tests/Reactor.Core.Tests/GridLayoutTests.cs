using Reactor.Core;
using Xunit;
using Point = Reactor.Core.Point;

namespace Reactor.Core.Tests;

/// <summary>
/// GridLayout 与 Avalonia Grid 算法的对齐回归：场景与期望移植自
/// Avalonia.Controls.UnitTests/GridTests.cs（非 SharedSize 用例），
/// 子项用固定尺寸节点充当 Avalonia 测试里的空 Border。
/// </summary>
public sealed class GridLayoutTests
{
    private static FixedNode Cell(int row, int column, Size desired, int rowSpan = 1, int columnSpan = 1)
    {
        var node = new FixedNode(desired);
        node.Modifiers.AddPinned(new GridCellPlacement
        {
            Row = row,
            Column = column,
            RowSpan = rowSpan,
            ColumnSpan = columnSpan,
        });
        return node;
    }

    private static ContainerNode GridPage(
        GridTrack[]? rows, GridTrack[]? columns, double rowSpacing, double columnSpacing, params Node[] children)
    {
        var grid = new ContainerNode(new GridLayout(rows, columns, rowSpacing, columnSpacing));
        foreach (var child in children)
            grid.Add(child);
        return grid;
    }

    /// <summary>移植 Layout_EmptyColumnRow_LayoutLikeANormalPanel：无定义时单格填满安排尺寸。</summary>
    [Fact]
    public void EmptyDefinitions_SingleStarCell_FillsArrangeSize()
    {
        var child = new FixedNode(new Size(0, 0));
        var grid = GridPage(null, null, 0, 0, child);

        grid.Measure(Constraints.Loose(double.PositiveInfinity, double.PositiveInfinity), new MeasureContext());
        grid.ArrangeAt(0, 0, new Size(600, 200));

        Assert.Equal(new Size(600, 200), child.ArrangedSize);
        Assert.Equal(new Point(0, 0), child.Position);
    }

    /// <summary>移植 Layout_PixelRowColumn_BoundsCorrect。</summary>
    [Fact]
    public void PixelTracks_BoundsCorrect()
    {
        var rowChildren = new[] { Cell(0, 0, new Size(0, 0)), Cell(1, 0, new Size(0, 0)), Cell(2, 0, new Size(0, 0)) };
        var rowGrid = GridPage(
            new[] { GridTrack.Pixel(100), GridTrack.Pixel(200), GridTrack.Pixel(300) }, null, 0, 0, rowChildren);
        rowGrid.Measure(Constraints.Loose(double.PositiveInfinity, double.PositiveInfinity), new MeasureContext());
        rowGrid.ArrangeAt(0, 0, new Size(0, 600));
        Assert.Equal(new[] { 100.0, 200, 300 }, rowChildren.Select(c => c.ArrangedSize.Height).ToArray());

        var colChildren = new[] { Cell(0, 0, new Size(0, 0)), Cell(0, 1, new Size(0, 0)), Cell(0, 2, new Size(0, 0)) };
        var colGrid = GridPage(null,
            new[] { GridTrack.Pixel(50), GridTrack.Pixel(100), GridTrack.Pixel(150) }, 0, 0, colChildren);
        colGrid.Measure(Constraints.Loose(double.PositiveInfinity, double.PositiveInfinity), new MeasureContext());
        colGrid.ArrangeAt(0, 0, new Size(300, 0));
        Assert.Equal(new[] { 50.0, 100, 150 }, colChildren.Select(c => c.ArrangedSize.Width).ToArray());
    }

    /// <summary>移植 Layout_StarRowColumn_BoundsCorrect。</summary>
    [Fact]
    public void StarTracks_BoundsCorrect()
    {
        var rowChildren = new[] { Cell(0, 0, new Size(0, 0)), Cell(1, 0, new Size(0, 0)), Cell(2, 0, new Size(0, 0)) };
        var rowGrid = GridPage(
            new[] { GridTrack.Star(1), GridTrack.Star(2), GridTrack.Star(3) }, null, 0, 0, rowChildren);
        rowGrid.Measure(Constraints.Loose(double.PositiveInfinity, 600), new MeasureContext());
        rowGrid.ArrangeAt(0, 0, new Size(0, 600));
        Assert.Equal(new[] { 100.0, 200, 300 }, rowChildren.Select(c => c.ArrangedSize.Height).ToArray());

        var colChildren = new[] { Cell(0, 0, new Size(0, 0)), Cell(0, 1, new Size(0, 0)), Cell(0, 2, new Size(0, 0)) };
        var colGrid = GridPage(null,
            new[] { GridTrack.Star(1), GridTrack.Star(1), GridTrack.Star(2) }, 0, 0, colChildren);
        colGrid.Measure(Constraints.Loose(600, double.PositiveInfinity), new MeasureContext());
        colGrid.ArrangeAt(0, 0, new Size(600, 0));
        Assert.Equal(new[] { 150.0, 150, 300 }, colChildren.Select(c => c.ArrangedSize.Width).ToArray());
    }

    /// <summary>移植 Layout_MixPixelStarRowColumn_BoundsCorrect。</summary>
    [Fact]
    public void MixPixelStarTracks_BoundsCorrect()
    {
        var rowChildren = new[] { Cell(0, 0, new Size(0, 0)), Cell(1, 0, new Size(0, 0)), Cell(2, 0, new Size(0, 0)) };
        var rowGrid = GridPage(
            new[] { GridTrack.Star(1), GridTrack.Star(2), GridTrack.Pixel(150) }, null, 0, 0, rowChildren);
        rowGrid.Measure(Constraints.Loose(double.PositiveInfinity, 600), new MeasureContext());
        rowGrid.ArrangeAt(0, 0, new Size(0, 600));
        Assert.Equal(new[] { 150.0, 300, 150 }, rowChildren.Select(c => c.ArrangedSize.Height).ToArray());

        var colChildren = new[] { Cell(0, 0, new Size(0, 0)), Cell(0, 1, new Size(0, 0)), Cell(0, 2, new Size(0, 0)) };
        var colGrid = GridPage(null,
            new[] { GridTrack.Star(1), GridTrack.Star(2), GridTrack.Pixel(150) }, 0, 0, colChildren);
        colGrid.Measure(Constraints.Loose(600, double.PositiveInfinity), new MeasureContext());
        colGrid.ArrangeAt(0, 0, new Size(600, 0));
        Assert.Equal(new[] { 150.0, 300, 150 }, colChildren.Select(c => c.ArrangedSize.Width).ToArray());
    }

    /// <summary>移植 Layout_StarRowColumnWithMinLength_BoundsCorrect。</summary>
    [Fact]
    public void StarTracksWithMin_BoundsCorrect()
    {
        var rowChildren = new[] { Cell(0, 0, new Size(0, 0)), Cell(1, 0, new Size(0, 0)), Cell(2, 0, new Size(0, 0)) };
        var rowGrid = GridPage(
            new[]
            {
                new GridTrack(GridTrackKind.Star, 1) { Min = 200 },
                GridTrack.Star(1),
                GridTrack.Star(1),
            }, null, 0, 0, rowChildren);
        rowGrid.Measure(Constraints.Loose(double.PositiveInfinity, 300), new MeasureContext());
        rowGrid.ArrangeAt(0, 0, new Size(0, 300));
        Assert.Equal(new[] { 200.0, 50, 50 }, rowChildren.Select(c => c.ArrangedSize.Height).ToArray());

        var colChildren = new[] { Cell(0, 0, new Size(0, 0)), Cell(0, 1, new Size(0, 0)), Cell(0, 2, new Size(0, 0)) };
        var colGrid = GridPage(null,
            new[]
            {
                new GridTrack(GridTrackKind.Star, 1) { Min = 200 },
                GridTrack.Star(1),
                GridTrack.Star(1),
            }, 0, 0, colChildren);
        colGrid.Measure(Constraints.Loose(300, double.PositiveInfinity), new MeasureContext());
        colGrid.ArrangeAt(0, 0, new Size(300, 0));
        Assert.Equal(new[] { 200.0, 50, 50 }, colChildren.Select(c => c.ArrangedSize.Width).ToArray());
    }

    /// <summary>移植 Layout_StarRowColumnWithMaxLength_BoundsCorrect。</summary>
    [Fact]
    public void StarTracksWithMax_BoundsCorrect()
    {
        var rowChildren = new[] { Cell(0, 0, new Size(0, 0)), Cell(1, 0, new Size(0, 0)), Cell(2, 0, new Size(0, 0)) };
        var rowGrid = GridPage(
            new[]
            {
                new GridTrack(GridTrackKind.Star, 1) { Max = 200 },
                GridTrack.Star(1),
                GridTrack.Star(1),
            }, null, 0, 0, rowChildren);
        rowGrid.Measure(Constraints.Loose(double.PositiveInfinity, 800), new MeasureContext());
        rowGrid.ArrangeAt(0, 0, new Size(0, 800));
        Assert.Equal(new[] { 200.0, 300, 300 }, rowChildren.Select(c => c.ArrangedSize.Height).ToArray());

        var colChildren = new[] { Cell(0, 0, new Size(0, 0)), Cell(0, 1, new Size(0, 0)), Cell(0, 2, new Size(0, 0)) };
        var colGrid = GridPage(null,
            new[]
            {
                new GridTrack(GridTrackKind.Star, 1) { Max = 200 },
                GridTrack.Star(1),
                GridTrack.Star(1),
            }, 0, 0, colChildren);
        colGrid.Measure(Constraints.Loose(800, double.PositiveInfinity), new MeasureContext());
        colGrid.ArrangeAt(0, 0, new Size(800, 0));
        Assert.Equal(new[] { 200.0, 300, 300 }, colChildren.Select(c => c.ArrangedSize.Width).ToArray());
    }

    /// <summary>移植 Calculates_Colspan_Correctly（列宽断言改为由子项位置/总宽推导；
    /// 原用例首子项 Avalonia Border 的显式 Width 居中是 Layoutable 属性行为，不属 Grid 算法本身）。</summary>
    [Fact]
    public void Colspan_Correctly()
    {
        var spanChild = Cell(0, 0, new Size(100, 25), columnSpan: 3);
        var rowChild = Cell(1, 0, new Size(150, 25));
        var cornerChild = Cell(1, 2, new Size(50, 25));
        var grid = GridPage(
            new[] { GridTrack.Auto, GridTrack.Auto },
            new[] { GridTrack.Auto, GridTrack.Pixel(4), GridTrack.Auto },
            0, 0, spanChild, rowChild, cornerChild);

        grid.Measure(Constraints.Loose(double.PositiveInfinity, double.PositiveInfinity), new MeasureContext());
        // 第二次量测同样稳定（原用例回归点）。
        grid.Measure(Constraints.Loose(double.PositiveInfinity, double.PositiveInfinity), new MeasureContext());
        Assert.Equal(new Size(204, 50), grid.MeasuredSize);

        grid.ArrangeAt(0, 0, grid.MeasuredSize);
        Assert.Equal(new Point(0, 25), rowChild.Position);
        Assert.Equal(new Size(150, 25), rowChild.ArrangedSize);
        Assert.Equal(new Point(154, 25), cornerChild.Position);
        Assert.Equal(new Size(50, 25), cornerChild.ArrangedSize);
        Assert.Equal(new Point(0, 0), spanChild.Position);
        Assert.Equal(new Size(204, 25), spanChild.ArrangedSize);
    }

    /// <summary>用户点名场景：无定义单格时子项靠右/靠下对齐直接生效，不需要星号列；未声明对齐默认拉满。</summary>
    [Fact]
    public void SingleCellChildren_AlignRightBottom_AndStretchDefault()
    {
        var fill = new FixedNode(new Size(20, 10));
        var corner = new FixedNode(new Size(20, 10));
        corner.Modifiers.AddPinned(new AlignPlacement
        {
            Horizontal = HorizontalAlignment.Right,
            Vertical = VerticalAlignment.Bottom,
        });
        var grid = GridPage(null, null, 0, 0, fill, corner);

        grid.Measure(Constraints.Loose(200, 100), new MeasureContext());
        grid.ArrangeAt(0, 0, new Size(200, 100));

        Assert.Equal(new Size(200, 100), fill.ArrangedSize);
        Assert.Equal(new Point(180, 90), corner.Position);
        Assert.Equal(new Size(20, 10), corner.ArrangedSize);
    }

    /// <summary>星轨道在量测约束无限时按 Auto 对待：期望尺寸取内容宽之和。</summary>
    [Fact]
    public void StarTracks_SizeToContent_WhenInfinite()
    {
        var a = Cell(0, 0, new Size(50, 10));
        var b = Cell(0, 1, new Size(30, 10));
        var grid = GridPage(null, new[] { GridTrack.Star(1), GridTrack.Star(1) }, 0, 0, a, b);

        grid.Measure(Constraints.Loose(double.PositiveInfinity, double.PositiveInfinity), new MeasureContext());

        Assert.Equal(80, grid.MeasuredSize.Width);
    }

    /// <summary>超界放置按 Avalonia 钳制到最后一轨，而非自动扩轨道。</summary>
    [Fact]
    public void PlacementBeyondDefinitions_IsClamped()
    {
        var child = Cell(0, 5, new Size(20, 10));
        var grid = GridPage(null, new[] { GridTrack.Pixel(10), GridTrack.Pixel(10) }, 0, 0, child);

        grid.Measure(Constraints.Loose(100, 100), new MeasureContext());
        grid.ArrangeAt(0, 0, new Size(20, 10));

        Assert.Equal(new Point(10, 0), child.Position);
        Assert.Equal(new Size(10, 10), child.ArrangedSize);
    }

    /// <summary>行/列间距独立生效（Avalonia 的 RowSpacing/ColumnSpacing）。</summary>
    [Fact]
    public void RowAndColumnSpacing_AreIndependent()
    {
        var a = Cell(0, 0, new Size(0, 0));
        var b = Cell(0, 1, new Size(0, 0));
        var c = Cell(1, 0, new Size(0, 0));
        var grid = GridPage(
            new[] { GridTrack.Pixel(10), GridTrack.Pixel(10) },
            new[] { GridTrack.Pixel(10), GridTrack.Pixel(10) },
            rowSpacing: 7, columnSpacing: 5, a, b, c);

        grid.Measure(Constraints.Loose(100, 100), new MeasureContext());
        grid.ArrangeAt(0, 0, new Size(25, 27));

        Assert.Equal(new Point(15, 0), b.Position);
        Assert.Equal(new Point(0, 17), c.Position);
    }
}
