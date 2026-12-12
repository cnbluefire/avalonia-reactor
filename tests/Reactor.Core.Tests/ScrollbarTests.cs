using System;
using System.Threading.Tasks;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>
/// 滚动条契约：滑块几何（WinUI 尺寸，展开态有效轴长扣除两端 12px 箭头按钮）、
/// 绘制（轨道+双箭头+滑块）、滑块拖动比例、轨道翻页、箭头步进连发、Auto 收缩/展开。
/// </summary>
public sealed class ScrollbarTests
{
    [Fact]
    public void Thumb_Geometry_Follows_Offset_And_Min_Length()
    {
        var state = new ScrollState { MaxValue = 900 };
        var (engine, node) = MountScrollbar(state);
        using var _ = engine;

        // Visible 恒展开：有效轴长 72（100−24 按钮行−4 端部间隙）、总量 972：长度 max(30, 72²/972≈5.3)=30；
        // 偏移 0 → 起点 14（按钮 12+间隙 2）；450 → 72*450/972+14 ≈ 47.33；到底 900 → 钳到 14+(72−30)=56。
        Near((14d, 30d), DrawOf(node).GetThumbGeometry(100));

        state.ScrollTo(450);
        Near((47.33d, 30d), DrawOf(node).GetThumbGeometry(100));

        state.ScrollTo(900);
        Near((56d, 30d), DrawOf(node).GetThumbGeometry(100));
    }

    [Fact]
    public void No_Scrollable_Range_Thumb_Fills_Track()
    {
        var state = new ScrollState();
        var (engine, node) = MountScrollbar(state);
        using var _ = engine;

        // 展开态：铺满两按钮之间扣除端部间隙后的有效轴长 (14, 72)。
        Near((14d, 72d), DrawOf(node).GetThumbGeometry(100));
    }

    [Fact]
    public void Draw_Emits_Track_And_Thumb()
    {
        var state = new ScrollState { MaxValue = 900 };
        state.ScrollTo(450);
        var (engine, node) = MountScrollbar(state);
        using var _ = engine;
        node.Measure(Constraints.Tight(12, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var list = new DrawList();
        node.Draw(list, new DrawContext());

        // 轨道 → 上箭头 → 下箭头 → 滑块。
        Assert.Equal(4, list.Ops.Count);
        var track = Assert.IsType<FillRoundedRectOp>(list.Ops[0]);
        Assert.IsType<FillPathOp>(list.Ops[1]);
        Assert.IsType<FillPathOp>(list.Ops[2]);
        var thumb = Assert.IsType<FillRoundedRectOp>(list.Ops[3]);
        Assert.Equal(new Rect(0, 0, 12, 100), track.Rect);
        // 展开滑块两侧内缩 2（宽 8）、两头圆头，轴向起点含按钮行 12+间隙 2。
        Assert.Equal(2, thumb.Rect.X);
        Assert.Equal(8, thumb.Rect.Width);
        Assert.Equal(30, thumb.Rect.Height);
        Assert.True(Math.Abs(thumb.Rect.Y - 47.33) < 0.1, $"thumb.Y={thumb.Rect.Y}");
    }

    [Fact]
    public void Dragging_Thumb_Moves_Offset_Proportionally()
    {
        var state = new ScrollState { MaxValue = 900 };
        state.ScrollTo(450);
        var (engine, node) = MountScrollbar(state);
        using var _ = engine;
        Layout(node);
        var processor = new PointerInputEventProcessor();

        // 滑块在 ≈47.3..77.3，按住中心 62 下拖 10px：比例 总量/有效轴长=972/72=13.5 → 偏移 +135。
        Send(processor, node, PointerEventType.Press, new Point(6, 62), pressed: true, previousPressed: false);
        Send(processor, node, PointerEventType.Move, new Point(6, 72), pressed: true, previousPressed: true);

        Assert.True(Math.Abs(state.Offset - 585) < 0.5, $"offset={state.Offset}");
    }

    [Fact]
    public void Dragging_Thumb_Under_Loose_Constraints_Moves_Offset()
    {
        // 生产布局是松约束（行排量子节点）：内容段必须拿到期望的紧尺寸，
        // 否则指针段为 0 尺寸、命中不到滚动条（悬停不展开、拖不动）。
        var state = new ScrollState { MaxValue = 900 };
        state.ScrollTo(450);
        var (engine, node) = MountScrollbar(state);
        using var _ = engine;
        node.Measure(Constraints.Loose(500, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        Assert.Equal(new Size(12, 100), node.Size);

        var processor = new PointerInputEventProcessor();
        Send(processor, node, PointerEventType.Press, new Point(6, 62), pressed: true, previousPressed: false);
        Send(processor, node, PointerEventType.Move, new Point(6, 72), pressed: true, previousPressed: true);

        Assert.True(Math.Abs(state.Offset - 585) < 0.5, $"offset={state.Offset}");
    }

    [Fact]
    public async Task Track_Click_Pages_With_Animation()
    {
        var clock = new ManualFrameClock();
        var state = new ScrollState { MaxValue = 900 };
        state.ScrollTo(450);
        var (engine, node) = MountScrollbar(state, clock: clock);
        using var _ = engine;
        Layout(node);
        var processor = new PointerInputEventProcessor();

        // 点滑块下方轨道（82：滑块尾 ≈77.3 与下箭头 88 之间）：朝下翻一页（+100 → 550，200ms 补间）。
        Send(processor, node, PointerEventType.Press, new Point(6, 82), pressed: true, previousPressed: false);

        for (var i = 0; i < 40 && state.IsScrollInProgress; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(550, state.Offset);

        // 再点滑块上方轨道（20：上箭头 12 与滑块起点 ≈47.3 之间）：朝上翻一页回 450。
        Send(processor, node, PointerEventType.Press, new Point(6, 20), pressed: true, previousPressed: false);

        for (var i = 0; i < 40 && state.IsScrollInProgress; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(450, state.Offset);
    }

    [Fact]
    public void Horizontal_Thumb_Lies_Along_X()
    {
        var state = new ScrollState { MaxValue = 900 };
        state.ScrollTo(450);
        var (engine, node) = MountScrollbar(state, ScrollOrientation.Horizontal);
        using var _ = engine;
        node.Measure(Constraints.Tight(100, 12), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var list = new DrawList();
        node.Draw(list, new DrawContext());

        Assert.Equal(4, list.Ops.Count);
        var thumb = Assert.IsType<FillRoundedRectOp>(list.Ops[3]);
        Assert.Equal(2, thumb.Rect.Y);
        Assert.Equal(8, thumb.Rect.Height);
        Assert.Equal(30, thumb.Rect.Width);
        Assert.True(Math.Abs(thumb.Rect.X - 47.33) < 0.1, $"thumb.X={thumb.Rect.X}");
    }

    [Fact]
    public void Auto_Collapses_When_Not_Scrollable_Visible_Does_Not()
    {
        var (e1, auto) = MountScrollbar(new ScrollState(), visibility: ScrollbarVisibility.Auto);
        using var _1 = e1;
        auto.Measure(Constraints.Loose(500, 500), new MeasureContext());
        Assert.Equal(new Size(0, 0), auto.MeasuredSize);

        var (e2, visible) = MountScrollbar(new ScrollState(), visibility: ScrollbarVisibility.Visible);
        using var _2 = e2;
        visible.Measure(Constraints.Loose(500, 500), new MeasureContext());
        Assert.Equal(new Size(12, 500), visible.MeasuredSize);
    }

    [Fact]
    public void Hidden_Collapses_And_Draws_Nothing()
    {
        var state = new ScrollState { MaxValue = 900 };
        var (engine, node) = MountScrollbar(state, visibility: ScrollbarVisibility.Hidden);
        using var _ = engine;
        node.Measure(Constraints.Loose(500, 500), new MeasureContext());
        Assert.Equal(new Size(0, 0), node.MeasuredSize);

        node.Measure(Constraints.Tight(12, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        var list = new DrawList();
        node.Draw(list, new DrawContext());
        Assert.Empty(list.Ops);
    }

    [Fact]
    public async Task Auto_Stays_Contracted_While_Scrolling_And_Expands_On_Hover()
    {
        var clock = new ManualFrameClock();
        var state = new ScrollState { MaxValue = 900 };
        var (engine, node) = MountScrollbar(state, clock: clock, visibility: ScrollbarVisibility.Auto);
        using var engineOwner = engine;
        Layout(node);

        // 空闲收缩态（TouchIndicator 的 PanningThumb）：2px 细线、距右边缘 2（x=12−2−2=8），
        // 轴向行程两端让出按钮行各 12（y 从 12 起、不顶头尾），无轨道无箭头。
        var idle = new DrawList();
        node.Draw(idle, new DrawContext());
        Assert.Equal(0f, DrawOf(node).ExpandFraction);
        var idleThumb = Assert.Single(idle.Ops.OfType<FillRoundedRectOp>());
        Assert.Equal(new Rect(8, 12, 2, 30), idleThumb.Rect);
        Assert.DoesNotContain(idle.Ops, op => op is StrokePathOp);

        // 滚动本身不展开（WinUI 行为：内容滚动时只有细线滑块移动，展开仅由悬停触发）。
        _ = state.Animatable.AnimateTo(450, new TweenSpec<float>(200), clock);
        for (var i = 0; i < 20; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(450f, state.Offset);
        Assert.Equal(0f, DrawOf(node).ExpandFraction);
        var scrolling = new DrawList();
        node.Draw(scrolling, new DrawContext());
        var scrollingThumb = Assert.Single(scrolling.Ops.OfType<FillRoundedRectOp>());
        Assert.Equal(2, scrollingThumb.Rect.Width);

        // 悬停才展开：轨道 + 双箭头（共 4 条指令）+ 满幅滑块。
        DrawOf(node).SetHovered(true);
        for (var i = 0; i < 40 && DrawOf(node).ExpandFraction < 1f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(1f, DrawOf(node).ExpandFraction);
        var shown = new DrawList();
        node.Draw(shown, new DrawContext());
        Assert.Equal(4, shown.Ops.Count);

        DrawOf(node).SetHovered(false);
        for (var i = 0; i < 300 && DrawOf(node).ExpandFraction > 0.01f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        // 离开悬停 2 秒后收缩回细线（不是消失）。
        Assert.True(DrawOf(node).ExpandFraction <= 0.01f, $"离开悬停 2 秒后应收缩，实际 {DrawOf(node).ExpandFraction}");
        var contracted = new DrawList();
        node.Draw(contracted, new DrawContext());
        var contractedThumb = Assert.Single(contracted.Ops.OfType<FillRoundedRectOp>());
        Assert.True(Math.Abs(contractedThumb.Rect.Width - 2) < 0.1, $"收缩滑块宽={contractedThumb.Rect.Width}");
        Assert.DoesNotContain(contracted.Ops, op => op is StrokePathOp);
    }

    [Fact]
    public async Task Auto_Expands_On_Hover_And_Contracts_After()
    {
        var clock = new ManualFrameClock();
        var state = new ScrollState { MaxValue = 900 };
        var (engine, node) = MountScrollbar(state, clock: clock, visibility: ScrollbarVisibility.Auto);
        using var _ = engine;
        Layout(node);

        DrawOf(node).SetHovered(true);
        for (var i = 0; i < 40 && DrawOf(node).ExpandFraction < 1f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(1f, DrawOf(node).ExpandFraction);

        DrawOf(node).SetHovered(false);
        for (var i = 0; i < 300 && DrawOf(node).ExpandFraction > 0.01f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.True(DrawOf(node).ExpandFraction <= 0.01f, $"离开悬停 2 秒后应收缩，实际 {DrawOf(node).ExpandFraction}");
    }

    [Fact]
    public async Task Arrow_Button_Steps_Then_Repeats_When_Held()
    {
        var clock = new ManualFrameClock();
        var state = new ScrollState { MaxValue = 900 };
        state.ScrollTo(450);
        var (engine, node) = MountScrollbar(state, clock: clock);
        using var _ = engine;
        Layout(node);
        var processor = new PointerInputEventProcessor();

        // 按下下箭头（y 88..100）：立即步进 +48 → 498（直接落点）。
        Send(processor, node, PointerEventType.Press, new Point(6, 95), pressed: true, previousPressed: false);
        Assert.Equal(498, state.Offset);

        // 按住不放：400ms 后开始连发，再步进至少一次（→546）。
        for (var i = 0; i < 60 && state.Offset < 545; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.True(state.Offset >= 545, $"按住连发后 offset={state.Offset}（应 ≥546）");

        // 松手停连发：此后偏移不再变化。
        Send(processor, node, PointerEventType.Release, new Point(6, 95), pressed: false, previousPressed: true);
        var settled = state.Offset;
        for (var i = 0; i < 20; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(settled, state.Offset);
        Assert.Equal(-1, DrawOf(node).PressedButton);
    }

    [Fact]
    public void Arrow_At_Limit_Draws_Disabled()
    {
        var state = new ScrollState { MaxValue = 900 };
        var (engine, node) = MountScrollbar(state);
        using var _ = engine;
        Layout(node);

        var list = new DrawList();
        node.Draw(list, new DrawContext());
        var chevrons = list.Ops.OfType<FillPathOp>().ToList();
        Assert.Equal(2, chevrons.Count);
        // 偏移 0：上箭头禁用色；下箭头常态色。
        var theme = ThemeAmbient.Peek;
        Assert.Equal(
            theme.ControlStrongFillColorDisabled,
            Assert.IsType<SolidColor>(chevrons[0].Fill).Color);
        Assert.Equal(
            theme.ControlStrongFillColorDefault,
            Assert.IsType<SolidColor>(chevrons[1].Fill).Color);
    }

    static (ComponentEngine Engine, ContainerNode Node) MountScrollbar(
        ScrollState state,
        ScrollOrientation orientation = ScrollOrientation.Vertical,
        ManualFrameClock? clock = null,
        ScrollbarVisibility visibility = ScrollbarVisibility.Visible)
    {
        var engine = new ComponentEngine(
            new ScrollbarHost(state, orientation, visibility), new FixedTextShaper(),
            scheduler: new ManualRecomposerScheduler(), frameClock: clock);
        engine.Mount();
        return (engine, FindScrollbar(engine.Root!));
    }

    static ContainerNode FindScrollbar(Node root)
    {
        if (root.Modifiers.Find<CustomDrawModifierNode>()?.Holder is ScrollbarState)
            return (ContainerNode)root;

        foreach (var child in root.Children)
        {
            try { return FindScrollbar(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("滚动条组装根未找到。");
    }

    private sealed record ScrollbarHost(
        ScrollState state, ScrollOrientation orientation, ScrollbarVisibility visibility) : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx) => ctx.Scrollbar(state, orientation, visibility: visibility);
    }

    static void Near((double Start, double Length) expected, (double Start, double Length) actual)
    {
        Assert.True(Math.Abs(expected.Start - actual.Start) < 0.1, $"Start: 期望 {expected.Start}，实际 {actual.Start}");
        Assert.True(Math.Abs(expected.Length - actual.Length) < 0.1, $"Length: 期望 {expected.Length}，实际 {actual.Length}");
    }

    static ScrollbarState DrawOf(Node node) => ((ScrollbarState)node.Modifiers.Find<CustomDrawModifierNode>()!.Holder!);

    static void Layout(Node node)
    {
        node.Measure(Constraints.Tight(12, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
    }

    static void Send(
        PointerInputEventProcessor processor,
        Node root,
        PointerEventType type,
        Point position,
        bool pressed,
        bool previousPressed) =>
        processor.Process(
            root,
            new PointerEvent(
                type,
                new[]
                {
                    new PointerInputChange(
                        1, position, position,
                        pressed: pressed,
                        previousPressed: previousPressed),
                }));
}
