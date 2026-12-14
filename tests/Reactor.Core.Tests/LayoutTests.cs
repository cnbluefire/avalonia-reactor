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

    /// <summary>纵向权重分配（§7.3 NavView 窗格底部空挡根因的现行解法）：挂 Weight 的子项在量测期
    /// 吃掉剩余高，其后兄弟被排到容器底部（页脚贴底）。</summary>
    [Fact]
    public void Column_Weight_Distributes_Leftover()
    {
        var stretchChild = new ContainerNode(new BoxLayout
        {
            VerticalContentAlignment = VerticalAlignment.Stretch,
        }).Add(new FixedNode(new Size(50, 30)));
        stretchChild.Modifiers.AddPinned(new WeightPlacement { Weight = 1 });
        var column = new ContainerNode(new ColumnLayout()).Add(
            new FixedNode(new Size(50, 30)),
            stretchChild,
            new FixedNode(new Size(50, 30)));

        column.Measure(Constraints.Tight(100, 300), new MeasureContext());
        column.Place(Point.Zero, new PlacementContext());

        Assert.Equal(240, stretchChild.ArrangedSize.Height);
        Assert.Equal(new Point(0, 30), stretchChild.Position);
        Assert.Equal(new Point(0, 270), column.Children[2].Position);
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
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Bottom,
        }).Add(new FixedNode(new Size(40, 20)));

        box.Measure(Constraints.Tight(100, 80), new MeasureContext());
        box.Place(Point.Zero, new PlacementContext());

        Assert.Equal(new Point(30, 60), box.Children[0].Position);
    }

    [Fact]
    public void Padding_Deflates_Measure_And_Offsets_Placement()
    {
        var box = new ContainerNode(new ColumnLayout(5)).Add(
            new FixedNode(new Size(50, 20)),
            new FixedNode(new Size(50, 30)));
        box.Modifiers.Set(new PaddingElement(Thickness.All(10)));

        box.Measure(Constraints.Loose(200, 200), new MeasureContext());
        box.Place(new Point(100, 200), new PlacementContext());

        Assert.Equal(new Size(70, 75), box.Size);
        Assert.Equal(new Point(110, 210), box.Children[0].Position);
        Assert.Equal(new Point(110, 235), box.Children[1].Position);
    }

    [Fact]
    public void Column_Stretch_Arranges_Children_At_Final_Width()
    {
        var column = new ContainerNode(new ColumnLayout { HorizontalContentAlignment = HorizontalAlignment.Stretch }).Add(
            new FixedNode(new Size(50, 20)),
            new FixedNode(new Size(30, 10)));

        column.Measure(Constraints.Loose(200, 200), new MeasureContext());
        // 量测只产期望尺寸（最宽子项 × 累计高），子项期望不变。
        Assert.Equal(new Size(50, 30), column.MeasuredSize);
        Assert.Equal(50, column.Children[0].MeasuredSize.Width);

        // 排列到更宽槽：子项拉伸至最终宽（期望尺寸不变）。
        column.ArrangeAt(0, 0, new Size(120, 30));
        Assert.Equal(120, column.Children[0].Size.Width);
        Assert.Equal(120, column.Children[1].Size.Width);
        Assert.Equal(new Point(0, 20), column.Children[1].Position);
    }

    [Fact]
    public void Grid_AutoAndStarTracks_Distribute_At_Arrange()
    {
        var a = new FixedNode(new Size(30, 10));
        a.Modifiers.AddPinned(new GridCellPlacement { Row = 0, Column = 0 });
        var b = new FixedNode(new Size(10, 10));
        b.Modifiers.AddPinned(new GridCellPlacement { Row = 0, Column = 1 });
        var c = new FixedNode(new Size(10, 10));
        c.Modifiers.AddPinned(new GridCellPlacement { Row = 0, Column = 2 });
        var d = new FixedNode(new Size(10, 10));
        d.Modifiers.AddPinned(new GridCellPlacement { Row = 1, Column = 0, ColumnSpan = 3 });
        var grid = new ContainerNode(new GridLayout(
            rows: new[] { GridTrack.Pixel(20), GridTrack.Star(1) },
            columns: new[] { GridTrack.Auto, GridTrack.Star(2), GridTrack.Star(1) })).Add(a, b, c, d);

        grid.Measure(Constraints.Loose(190, 100), new MeasureContext());
        // Avalonia 语义：期望尺寸是各轨道 MinSize 之和（Auto 30 + 两星内容最小 10+10；Pixel 20 + 星行内容最小 10），
        // 星轨道在量测期只解析为子项约束，填满发生在排列期按最终尺寸重算。
        Assert.Equal(new Size(50, 30), grid.MeasuredSize);

        grid.ArrangeAt(0, 0, new Size(190, 100));
        Assert.Equal(new Point(0, 0), a.Position);
        Assert.Equal(new Size(30, 20), a.Size);
        Assert.Equal(30, b.Position.X);
        Assert.Equal(160.0 * 2 / 3, b.Size.Width, 6);
        Assert.Equal(20, b.Size.Height);
        Assert.Equal(30 + 160.0 * 2 / 3, c.Position.X, 6);
        Assert.Equal(160.0 / 3, c.Size.Width, 6);
        // 跨行列子项占满三列宽、第二行高。
        Assert.Equal(new Point(0, 20), d.Position);
        Assert.Equal(190, d.Size.Width, 6);
        Assert.Equal(80, d.Size.Height);

        // 排列到更宽槽：Star 轨道按最终尺寸重分（Auto 不变）。
        grid.ArrangeAt(0, 0, new Size(290, 100));
        Assert.Equal(30, a.Size.Width);
        Assert.Equal(260.0 * 2 / 3, b.Size.Width, 6);
        Assert.Equal(290, d.Size.Width, 6);
        Assert.Equal(80, d.Size.Height);
    }

    [Fact]
    public void Canvas_RightBottom_Resolve_At_Arrange()
    {
        var anchored = new FixedNode(new Size(40, 20));
        anchored.Modifiers.AddPinned(new CanvasPlacement { Right = 10, Bottom = 5 });
        var atLeftTop = new FixedNode(new Size(30, 10));
        atLeftTop.Modifiers.AddPinned(new CanvasPlacement { Left = 20, Top = 5 });
        var canvas = new ContainerNode(new CanvasLayout()).Add(anchored, atLeftTop);

        canvas.Measure(Constraints.Loose(200, 100), new MeasureContext());
        // 期望尺寸只由 Left/Top 侧贡献（20+30, 5+10）。
        Assert.Equal(new Size(50, 15), canvas.MeasuredSize);

        canvas.ArrangeAt(0, 0, new Size(200, 100));
        Assert.Equal(new Point(150, 75), anchored.Position);
        Assert.Equal(new Point(20, 5), atLeftTop.Position);
        Assert.Equal(new Size(40, 20), anchored.Size);
    }

    [Fact]
    public void Flex_Row_Grow_Distributes_Final_Main_Size()
    {
        var flexing = new FixedNode(new Size(20, 10));
        flexing.Modifiers.AddPinned(new FlexItemPlacement { Grow = 1 });
        var fixedChild = new FixedNode(new Size(30, 15));
        var flex = new ContainerNode(new FlexLayout(FlexDirection.Row)).Add(flexing, fixedChild);

        flex.Measure(Constraints.Loose(200, 100), new MeasureContext());
        // 期望尺寸 = 内容汇总（basis 之和 × 最高交叉尺寸）。
        Assert.Equal(new Size(50, 15), flex.MeasuredSize);

        // 排列到更宽主轴：Grow 子项吃满剩余空间，交叉轴单行拉伸到最终高。
        flex.ArrangeAt(0, 0, new Size(200, 40));
        Assert.Equal(new Size(170, 40), flexing.Size);
        Assert.Equal(new Point(170, 0), fixedChild.Position);
        Assert.Equal(new Size(30, 40), fixedChild.Size);
    }

    [Fact]
    public void Flex_Wrap_Breaks_Lines_At_Final_Width()
    {
        var a = new FixedNode(new Size(60, 10));
        var b = new FixedNode(new Size(60, 20));
        var c = new FixedNode(new Size(60, 15));
        var flex = new ContainerNode(new FlexLayout(FlexDirection.Row, wrap: true)).Add(a, b, c);

        flex.Measure(Constraints.Loose(130, 200), new MeasureContext());
        flex.Place(Point.Zero, new PlacementContext());

        // 每行两项 fit 130（60+60），第三项折第二行；行高取行内最高。
        Assert.Equal(new Point(0, 0), a.Position);
        Assert.Equal(new Point(60, 0), b.Position);
        Assert.Equal(new Point(0, 20), c.Position);
    }

    [Fact]
    public void TextNode_Relayouts_At_Arrange_Width()
    {
        var shaper = new FixedTextShaper();
        var text = new TextNode(shaper, "0123456789", TextStyle.Default with { Color = Color.FromRgb(255, 255, 255) });

        text.Measure(Constraints.Loose(200, 200), new MeasureContext { TextShaper = shaper });
        Assert.Equal(new Size(80, 16), text.LastTextResult!.Size);

        // 排列槽宽变窄：按槽宽重排版（两行），节点最终尺寸仍为槽尺寸、期望尺寸不变。
        text.ArrangeAt(0, 0, new Size(40, 16));
        Assert.Equal(new Size(40, 32), text.LastTextResult.Size);
        Assert.Equal(new Size(80, 16), text.MeasuredSize);
        Assert.Equal(new Size(40, 16), text.Size);

        // 排列回宽：重排回一行。
        text.ArrangeAt(0, 0, new Size(200, 16));
        Assert.Equal(new Size(80, 16), text.LastTextResult.Size);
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
