using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>简单控件族回归：按钮族、单选组、分割线/卡片/徽章/信息条/导航条族、评分、几何形状、展开器与翻页。</summary>
public sealed class SimpleControlsTests
{
    static (ComponentEngine Engine, ManualRecomposerScheduler Scheduler) Mount(Element root, MonotonicFrameClock? clock = null)
    {
        var scheduler = new ManualRecomposerScheduler();
        var engine = new ComponentEngine(root, new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();
        return (engine, scheduler);
    }

    static void Layout(Node root)
    {
        root.Measure(Constraints.Loose(600, 600), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    static Point CenterOf(Node node) =>
        new(node.Position.X + node.ArrangedSize.Width / 2, node.Position.Y + node.ArrangedSize.Height / 2);

    static void Send(PointerInputEventProcessor processor, Node root, PointerEventType type, Point position)
    {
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

    static void Click(PointerInputEventProcessor processor, Node root, Point position)
    {
        Send(processor, root, PointerEventType.Press, position);
        Send(processor, root, PointerEventType.Release, position);
    }

    static T Find<T>(Node root) where T : Node
    {
        if (root is T typed)
            return typed;

        foreach (var child in root.Children)
        {
            try { return Find<T>(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException($"未找到 {typeof(T).Name}。");
    }

    static TextNode FindText(Node root, string value)
    {
        if (root is TextNode text && text.Text == value)
            return text;

        foreach (var child in root.Children)
        {
            try { return FindText(child, value); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException($"未找到文本 {value}。");
    }

    static PopupAnchorModifierNode FindPopupAnchor(Node root)
    {
        if (root.Modifiers.Find<PopupAnchorModifierNode>() is { } anchor)
            return anchor;

        foreach (var child in root.Children)
        {
            try { return FindPopupAnchor(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("未找到 PopupAnchorModifierNode。");
    }

    static List<DrawOp> DrawOps(Node node)
    {
        var list = new DrawList();
        node.Draw(list, new DrawContext());
        return list.Ops.ToList();
    }

    [Fact]
    public void HyperlinkButton_Click_Fires()
    {
        Clicks = 0;
        var (engine, scheduler) = Mount(new HyperlinkHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        Click(new PointerInputEventProcessor(), root, CenterOf(FindText(root, "链接")));
        scheduler.RunFrame();
        Assert.Equal(1, Clicks);
    }

    [Fact]
    public void ToggleButton_Click_Toggles_Callback()
    {
        CheckedValues.Clear();
        var (engine, scheduler) = Mount(new ToggleButtonHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "切换")));
        scheduler.RunFrame();
        Click(processor, root, CenterOf(FindText(root, "切换")));
        scheduler.RunFrame();

        Assert.Equal(new[] { true, false }, CheckedValues);
    }

    [Fact]
    public async Task RepeatButton_Repeats_While_Held()
    {
        Clicks = 0;
        var clock = new ManualFrameClock();
        var (engine, scheduler) = Mount(new RepeatHost(), clock);
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        var point = CenterOf(FindText(root, "按住"));
        Send(processor, root, PointerEventType.Press, point);
        Assert.Equal(1, Clicks);

        for (var i = 0; i < 20; i++)
        {
            clock.Advance(50_000_000);
            scheduler.RunFrame();
            await Task.Delay(1);
        }

        Assert.True(Clicks >= 3, $"held repeat should fire repeatedly, got {Clicks}");
        Send(processor, root, PointerEventType.Release, point);
    }

    [Fact]
    public void DropDownButton_Opens_Content_And_SecondClick_Closes()
    {
        var (engine, scheduler) = Mount(new DropDownHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "下拉")));
        scheduler.RunFrame();
        Layout(root);

        var anchor = FindPopupAnchor(root);
        Assert.Single(anchor.ContentRoot.Children);
        FindText(anchor.ContentRoot, "面板内容");

        Click(processor, root, CenterOf(FindText(root, "下拉")));
        scheduler.RunFrame();
        Layout(root);
        Assert.Empty(anchor.ContentRoot.Children);
    }

    [Fact]
    public void SplitButton_PrimaryClick_Fires_And_ChevronOpens()
    {
        Clicks = 0;
        var (engine, scheduler) = Mount(new SplitHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "主操作")));
        scheduler.RunFrame();
        Assert.Equal(1, Clicks);
        Assert.ThrowsAny<Exception>(() => FindPopupAnchor(root).ContentRoot!.Children.Single());

        // 箭头段：根最右区中心（模板箭头列宽 35 + 分割列 1，根量测宽即按钮总宽）。
        var chevronPoint = new Point(root.ArrangedSize.Width - 17, root.ArrangedSize.Height / 2);
        Click(processor, root, chevronPoint);
        scheduler.RunFrame();
        Layout(root);
        var anchor = FindPopupAnchor(root);
        Assert.Single(anchor.ContentRoot.Children);
    }

    /// <summary>§7.3 SplitButton 模板回归：箭头列固定 35、分割列 1；默认态两段各填 ControlFillColorDefault、无悬停底。</summary>
    [Fact]
    public void SplitButton_TemplateSegments_DrawDefaultFills()
    {
        var (engine, _) = Mount(new SplitHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        static IEnumerable<Node> Walk(Node n)
        {
            yield return n;
            foreach (var c in n.Children)
                foreach (var d in Walk(c))
                    yield return d;
        }

        var nodes = Walk(root).ToList();
        Assert.Contains(nodes, n => Math.Abs(n.ArrangedSize.Width - 35) < 0.01);
        Assert.Contains(nodes, n => Math.Abs(n.ArrangedSize.Width - 1) < 0.01);

        var theme = ThemeAmbient.Current;
        var fills = DrawOps(root).OfType<FillRoundedRectOp>().ToList();
        Assert.Equal(2, fills.Count(op => op.Fill is SolidColor s && s.Color == theme.ControlFillColorDefault));
        Assert.DoesNotContain(fills, op => op.Fill is SolidColor s && s.Color == theme.ControlFillColorSecondary);
    }

    [Fact]
    public void RadioButtons_Selects()
    {
        Selected = -1;
        var (engine, scheduler) = Mount(new RadioButtonsHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        Click(new PointerInputEventProcessor(), root, CenterOf(FindText(root, "乙")));
        scheduler.RunFrame();
        Assert.Equal(1, Selected);
    }

    [Fact]
    public void PasswordBox_Masks_Semantics_Text()
    {
        var (engine, _) = Mount(new PasswordHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var input = Find<TextInputNode>(root);
        var semantics = input.Modifiers.Find<Semantics>()!;
        Assert.True(semantics.Configuration.TryGet(SemanticsProperties.Text, out var shown));
        Assert.Equal("••••••", shown);
    }

    [Fact]
    public void Divider_Measures_Thickness()
    {
        var (engine, _) = Mount(new DividerHost());
        using var _ = engine;
        var root = engine.Root!;
        root.Measure(Constraints.Loose(200, 100), new MeasureContext());
        Assert.Equal(1, root.MeasuredSize.Height);
    }

    [Fact]
    public void Card_And_IconButton_Click_Fire()
    {
        Clicks = 0;
        var (engine, scheduler) = Mount(new CardHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "卡片")));
        scheduler.RunFrame();
        Assert.Equal(1, Clicks);

        Click(processor, root, CenterOf(FindText(root, "图")));
        scheduler.RunFrame();
        Assert.Equal(2, Clicks);
    }

    [Fact]
    public void Badge_And_PersonPicture_Measure()
    {
        var (engine, _) = Mount(new BadgeHost());
        using var _ = engine;
        var root = engine.Root!;
        root.Measure(Constraints.Loose(200, 100), new MeasureContext());
        Assert.Equal(18, root.MeasuredSize.Height);
        Assert.True(root.MeasuredSize.Width > 18);
    }

    [Fact]
    public void InfoBar_Close_Requests_Hide()
    {
        Closed = false;
        var (engine, scheduler) = Mount(new InfoBarHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);
        FindText(root, "标题");

        Click(new PointerInputEventProcessor(), root, CenterOf(FindText(root, "✕")));
        scheduler.RunFrame();
        Layout(root);

        Assert.True(Closed);
        Assert.Throws<InvalidOperationException>(() => FindText(root, "标题"));
    }

    [Fact]
    public void Breadcrumb_And_Selector_And_Segmented_Selections()
    {
        Selected = -1;
        var (engine, scheduler) = Mount(new BreadcrumbHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "乙")));
        scheduler.RunFrame();
        Assert.Equal(1, Selected);

        Selected = -1;
        Click(processor, root, CenterOf(FindText(root, "二")));
        scheduler.RunFrame();
        Assert.Equal(1, Selected);

        Selected = -1;
        Click(processor, root, CenterOf(FindText(root, "段B")));
        scheduler.RunFrame();
        Assert.Equal(1, Selected);
    }

    /// <summary>选择条键盘（§7.3 SelectorBar/perf2026）：默认样式与 Segmented 项可聚焦、Enter 选中（TabRow 同模式早已有）。</summary>
    [Fact]
    public void SelectorBar_Keyboard_Enter_Selects()
    {
        Selected = -1;
        var (engine, scheduler) = Mount(new BreadcrumbHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var owner = new FocusOwner(root);
        // 聚焦序：默认样式 一→二→三→Segmented 段A→段B（面包屑项不可聚焦）。
        Assert.True(owner.MoveFocus(FocusDirection.Next));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
        scheduler.RunFrame();
        Assert.Equal(0, Selected);

        Assert.True(owner.MoveFocus(FocusDirection.Next));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
        scheduler.RunFrame();
        Assert.Equal(1, Selected);

        Assert.True(owner.MoveFocus(FocusDirection.Next));
        Assert.True(owner.MoveFocus(FocusDirection.Next));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
        scheduler.RunFrame();
        Assert.Equal(0, Selected);
    }

    [Fact]
    public void Rating_Click_And_Keyboard()
    {
        var (engine, scheduler) = Mount(new RatingHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Click(processor, root, new Point(2 * 28 + 12, 12));
        scheduler.RunFrame();
        Assert.Equal(3f, RatingHost.LastValue);

        var owner = new FocusOwner(root);
        Assert.True(owner.MoveFocus(FocusDirection.Next));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Right, KeyEventType.KeyDown, KeyboardModifiers.None)));
        Assert.Equal(4f, RatingHost.LastValue);
    }

    [Fact]
    public void Shapes_Draw_Ops()
    {
        var (engine, _) = Mount(new ShapesHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var ops = DrawOps(root);
        Assert.Contains(ops.OfType<FillRoundedRectOp>(), op => op.Fill is SolidColor c && c.Color == Color.Hex(0xFF0000));
        Assert.Contains(ops.OfType<FillPathOp>(), _ => true);
        Assert.Contains(ops.OfType<StrokePathOp>(), _ => true);
    }

    [Fact]
    public void Expander_Toggles_Content()
    {
        var (engine, scheduler) = Mount(new ExpanderHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);
        Assert.Throws<InvalidOperationException>(() => FindText(root, "内容区"));

        Click(new PointerInputEventProcessor(), root, CenterOf(FindText(root, "展开头")));
        scheduler.RunFrame();
        Layout(root);
        FindText(root, "内容区");
    }

    [Fact]
    public void NavigationBar_Selects_And_Pager_Shows_Page()
    {
        Selected = -1;
        var (engine, scheduler) = Mount(new NavigationHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        Click(new PointerInputEventProcessor(), root, CenterOf(FindText(root, "第二")));
        scheduler.RunFrame();
        Assert.Equal(1, Selected);
        Find<PagerNode>(root);
        FindText(root, "页一");
    }

    /// <summary>键盘选中（§7.3 NavigationBar）：Tab 聚焦后 Enter 选中当前项，Tab 移焦再 Enter 切换。</summary>
    [Fact]
    public void NavigationBar_Keyboard_Enter_Selects()
    {
        Selected = -1;
        var (engine, scheduler) = Mount(new NavigationHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var owner = new FocusOwner(root);
        Assert.True(owner.MoveFocus(FocusDirection.Next));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
        scheduler.RunFrame();
        Assert.Equal(0, Selected);

        Assert.True(owner.MoveFocus(FocusDirection.Next));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
        scheduler.RunFrame();
        Assert.Equal(1, Selected);
    }

    static int Clicks;
    static int Selected = -1;
    static bool Closed;
    static readonly List<bool> CheckedValues = new();

    private sealed record HyperlinkHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            ctx.HyperlinkButton(() => Clicks++, children: new Element[]
            {
                new Text { Value = "链接" },
            });
    }

    private sealed record ToggleButtonHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (value, setValue) = ctx.UseState(false);
            return ctx.ToggleButton(value, v =>
            {
                CheckedValues.Add(v);
                setValue(v);
            }, children: new Element[] { new Text { Value = "切换" } });
        }
    }

    private sealed record RepeatHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            ctx.RepeatButton(() => Clicks++, delayMillis: 100, intervalMillis: 50,
                children: new Element[] { new Text { Value = "按住" } });
    }

    private sealed record DropDownHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            ctx.DropDownButton(content: new Text { Value = "面板内容" },
                children: new Element[] { new Text { Value = "下拉" } });
    }

    private sealed record SplitHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            ctx.SplitButton(() => Clicks++, content: new Text { Value = "菜单内容" },
                children: new Element[] { new Text { Value = "主操作" } });
    }

    private sealed record RadioButtonsHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (selected, setSelected) = ctx.UseState(0);
            return ctx.RadioButtons(new[] { "甲", "乙", "丙" }, selected, i =>
            {
                Selected = i;
                setSelected(i);
            }, header: "组头");
        }
    }

    private sealed record PasswordHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            ctx.PasswordBox("secret", _ => { });
    }

    private sealed record DividerHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) => ctx.Divider();
    }

    private sealed record CardHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new Container
            {
                Layout = LayoutKind.Row,
                Spacing = 12,
                Children = new Element[]
                {
                    ctx.Card(CardVariant.Outlined, () => Clicks++, children: new Element[]
                    {
                        new Text { Value = "卡片" },
                    }),
                    ctx.IconButton(() => Clicks++, children: new Element[]
                    {
                        new Text { Value = "图" },
                    }),
                },
            };
    }

    private sealed record BadgeHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            ctx.Badge(content: "99");
    }

    private sealed record InfoBarHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(true);
            return ctx.InfoBar(InfoBarSeverity.Success, "标题", message: "消息",
                isOpen: open,
                onCloseRequest: () =>
                {
                    Closed = true;
                    setOpen(false);
                });
        }
    }

    private sealed record BreadcrumbHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new Container
            {
                Layout = LayoutKind.Column,
                Spacing = 8,
                Children = new Element[]
                {
                    ctx.BreadcrumbBar(new[] { "甲", "乙", "丙" }, i => Selected = i),
                    ctx.SelectorBar(new[] { "一", "二", "三" }, 0, i => Selected = i),
                    ctx.SelectorBar(new[] { "段A", "段B" }, 0, i => Selected = i, style: SelectorBarStyle.Segmented),
                },
            };
    }

    private sealed record RatingHost : Element, IComposableElement, IHasDelegatesElement
    {
        public static float LastValue;

        public override Element? Render(RenderContext ctx)
        {
            var (value, setValue) = ctx.UseState(2f);
            return ctx.RatingControl(value, v =>
            {
                LastValue = v;
                setValue(v);
            });
        }
    }

    private sealed record ShapesHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new Container
            {
                Layout = LayoutKind.Row,
                Spacing = 8,
                Children = new Element[]
                {
                    new Controls.Rectangle(40, 30, Fill: Color.Hex(0xFF0000)),
                    new Controls.Ellipse(40, 30, Fill: Color.Hex(0x00FF00)),
                    new Controls.Polygon(
                        new Point[] { new(10, 25), new(20, 5), new(30, 25) },
                        Stroke: Color.Hex(0x0000FF), StrokeWidth: 2),
                    new Controls.Path("M0,30 L15,5 L30,30", 30, 30, Stroke: Color.Hex(0xFFFFFF), StrokeWidth: 2),
                },
            };
    }

    private sealed record ExpanderHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (expanded, setExpanded) = ctx.UseState(false);
            return ctx.Expander("展开头", new Text { Value = "内容区" }, expanded, setExpanded);
        }
    }

    private sealed record NavigationHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (selected, setSelected) = ctx.UseState(0);
            var pagerState = ctx.UseMemo(() => new PagerState());
            return new Container
            {
                Layout = LayoutKind.Column,
                Spacing = 8,
                Children = new Element[]
                {
                    ctx.NavigationBar(new[] { "第一", "第二", "第三" }, icons: null, selected, i =>
                    {
                        Selected = i;
                        setSelected(i);
                    }),
                    new Container
                    {
                        Layout = LayoutKind.Box,
                        Modifier = Modifier.Empty.Then(new SizeElement(160, 60)),
                        Children = new Element[]
                        {
                            new Pager
                            {
                                State = pagerState,
                                PageCount = () => 2,
                                PageContent = i => new Text { Value = i == 0 ? "页一" : "页二" },
                                PageSize = PageSize.Fill,
                            },
                        },
                    },
                },
            };
        }
    }
}
