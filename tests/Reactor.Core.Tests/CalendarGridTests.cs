using System;
using System.Linq;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>月历网格契约：格子生成、点选、翻月、方向键跨月、今天标记、集合语义、禁用。</summary>
public sealed class CalendarGridTests
{
    static readonly DateOnly Today = new(2026, 12, 10);

    [Fact]
    public void Measure_Builds_42_Cells_Week_Monday_First()
    {
        var grid = new CalendarGridNode(new FixedTextShaper(), new DateOnly(2026, 12, 15), Today);
        Layout(grid, 252, 272);

        Assert.Equal(252, grid.Size.Width);
        Assert.Equal(272, grid.Size.Height);
        Assert.Equal(42, grid.Children.Count);

        // 2026-12-01 为周二：首格应为 2026-11-30（周一）。
        var cells = grid.Children.Cast<CalendarGridNode.CalendarDayCellNode>().ToArray();
        Assert.Equal(new DateOnly(2026, 11, 30), cells[0].Date);
        Assert.Equal(new DateOnly(2026, 12, 1), cells[1].Date);
        Assert.True(cells[1].IsInMonth);
        Assert.False(cells[0].IsInMonth);

        var todayCell = cells.Single(c => c.Date == Today);
        Assert.True(todayCell.IsToday);
    }

    [Fact]
    public void Click_Cell_Selects_Date()
    {
        DateOnly? picked = null;
        var grid = new CalendarGridNode(new FixedTextShaper(), new DateOnly(2026, 12, 15), Today,
            d => picked = d);
        Layout(grid, 252, 272);
        var processor = new PointerInputEventProcessor();

        // 2026-12-20 在第 3 行第 7 列（列 6）：中心 x=6*36+18=234，y=56+2*36+18=146。
        Click(processor, grid, new Point(234, 146));
        Assert.Equal(new DateOnly(2026, 12, 20), picked);
    }

    [Fact]
    public void Month_Nav_Buttons_Shift_Month()
    {
        var grid = new CalendarGridNode(new FixedTextShaper(), new DateOnly(2026, 12, 15), Today);
        Layout(grid, 252, 272);
        var processor = new PointerInputEventProcessor();

        // 右翻月钮（标题行右端）：x≈236, y=14。
        Click(processor, grid, new Point(236, 14));
        Assert.Equal(2027, grid.DisplayYear);
        Assert.Equal(1, grid.DisplayMonth);

        // 左翻月钮回到上月。
        Click(processor, grid, new Point(16, 14));
        Assert.Equal(2026, grid.DisplayYear);
        Assert.Equal(12, grid.DisplayMonth);
    }

    [Fact]
    public void Arrow_Keys_Move_And_Cross_Months()
    {
        var grid = new CalendarGridNode(new FixedTextShaper(), new DateOnly(2026, 12, 31), Today);
        Layout(grid, 252, 272);
        var owner = new FocusOwner(grid);
        var cells = grid.Children.Cast<CalendarGridNode.CalendarDayCellNode>().ToArray();
        var dec31 = cells.Single(c => c.Date == new DateOnly(2026, 12, 31));

        Assert.True(owner.RequestFocus(dec31.Focusable));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Right, KeyEventType.KeyDown)));

        // 跨月：宿主在事件后重新布局，延迟落位在此完成。
        Layout(grid, 252, 272);

        // 跨到 2027-01-01：翻月并聚焦该格。
        Assert.Equal(2027, grid.DisplayYear);
        Assert.Equal(1, grid.DisplayMonth);
        var jan1 = grid.Children.Cast<CalendarGridNode.CalendarDayCellNode>()
            .Single(c => c.Date == new DateOnly(2027, 1, 1));
        Assert.True(jan1.Focusable.IsFocused,
            $"jan1 placed={jan1.IsPlaced} focusedOwner={owner.FocusedNode?.GetType().Name} focusedDate={(owner.FocusedNode as CalendarGridNode.CalendarDayCellNode)?.Date}");

        // 向下走一周。
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Down, KeyEventType.KeyDown)));
        var jan8 = grid.Children.Cast<CalendarGridNode.CalendarDayCellNode>()
            .Single(c => c.Date == new DateOnly(2027, 1, 8));
        Assert.True(jan8.Focusable.IsFocused);
    }

    [Fact]
    public void Space_Selects_Focused_Cell()
    {
        DateOnly? picked = null;
        var grid = new CalendarGridNode(new FixedTextShaper(), new DateOnly(2026, 12, 15), Today,
            d => picked = d);
        Layout(grid, 252, 272);
        var owner = new FocusOwner(grid);
        var cells = grid.Children.Cast<CalendarGridNode.CalendarDayCellNode>().ToArray();

        Assert.True(owner.RequestFocus(cells[10].Focusable));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Space, KeyEventType.KeyDown)));
        Assert.Equal(cells[10].Date, picked);
    }

    [Fact]
    public void Disabled_Ignores_Click_And_Keys()
    {
        var picks = 0;
        var grid = new CalendarGridNode(new FixedTextShaper(), new DateOnly(2026, 12, 15), Today,
            _ => picks++, enabled: false);
        Layout(grid, 252, 272);
        var processor = new PointerInputEventProcessor();

        Click(processor, grid, new Point(234, 146));
        Assert.Equal(0, picks);

        var owner = new FocusOwner(grid);
        var cells = grid.Children.Cast<CalendarGridNode.CalendarDayCellNode>().ToArray();
        Assert.True(owner.RequestFocus(cells[10].Focusable));
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Space, KeyEventType.KeyDown)));
        Assert.Equal(0, picks);
    }

    [Fact]
    public void Semantics_Collection_And_Selected()
    {
        var grid = new CalendarGridNode(new FixedTextShaper(), new DateOnly(2026, 12, 15), Today);
        Layout(grid, 252, 272);

        var semantics = grid.Modifiers.Find<Semantics>()!;
        Assert.Equal(new CollectionInfo(6, 7), semantics.CollectionInfo);
        Assert.Equal(true, semantics.SelectableGroup);

        var cells = grid.Children.Cast<CalendarGridNode.CalendarDayCellNode>().ToArray();
        var selected = cells.Single(c => c.Selected);
        Assert.Equal(new DateOnly(2026, 12, 15), selected.Date);
        Assert.Equal(1, cells.Count(c => c.Selected));
    }

    static void Click(PointerInputEventProcessor processor, Node root, Point position)
    {
        Send(processor, root, PointerEventType.Press, position);
        Send(processor, root, PointerEventType.Release, position);
    }

    static void Layout(Node node, double width, double height)
    {
        node.Measure(Constraints.Tight(width, height), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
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
}
