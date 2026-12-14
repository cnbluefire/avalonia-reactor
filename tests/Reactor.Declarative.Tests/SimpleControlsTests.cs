using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;
using Reactor.Declarative.Controls;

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

    /// <summary>横向 Divider 在列内交叉轴自拉伸：量测宽为 0 但排列宽必须横贯列宽（修复前 0，整条看不见）。</summary>
    [Fact]
    public void HorizontalDivider_Stretches_To_Column_Width()
    {
        var (engine, _) = Mount(new DividerColumnHost());
        using var _ = engine;
        var root = engine.Root!;
        root.Measure(Constraints.Loose(800, 600), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var divider = FindBackground(root);
        Assert.Equal(1, divider.ArrangedSize.Height);
        Assert.Equal(652, divider.ArrangedSize.Width); // 样例盒定宽 700 − 左右内边距 24×2
        Assert.Equal(divider.Parent!.ArrangedSize.Width, divider.ArrangedSize.Width);
    }

    /// <summary>竖向 Divider 在行内交叉轴自拉伸：排列高必须纵贯行高（修复前 0）。</summary>
    [Fact]
    public void VerticalDivider_Stretches_To_Row_Height()
    {
        var (engine, _) = Mount(new DividerRowHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var divider = FindBackground(root);
        Assert.Equal(1, divider.ArrangedSize.Width);
        Assert.True(divider.ArrangedSize.Height > 1, $"竖向 Divider 应纵贯行高，实际高={divider.ArrangedSize.Height}");
        Assert.Equal(divider.Parent!.ArrangedSize.Height, divider.ArrangedSize.Height);
    }

    static Node FindBackground(Node root)
    {
        if (root.Modifiers.Find<Background>() is not null)
            return root;

        foreach (var child in root.Children)
        {
            try { return FindBackground(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("未找到带 Background 的节点。");
    }

    private sealed record DividerColumnHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            // Gallery 样例区形态：Stretch 盒（内边距 24）内 Column[上方/Divider/下方]。
            new Box {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Modifier = Modifier.Empty
                    .Then(new SizeElement(700, null))
                    .Then(new PaddingElement(new Thickness(24, 24, 24, 24))),
                Children = new Element[]
                {
                    new Column {
                        Spacing = 4,
                        Children = new Element[]
                        {
                            new Text { Value = "上方" },
                            new Divider(),
                            new Text { Value = "下方" },
                        }},
                }};
    }

    private sealed record DividerRowHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new Box {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Modifier = Modifier.Empty
                    .Then(new SizeElement(700, null))
                    .Then(new PaddingElement(new Thickness(24, 24, 24, 24))),
                Children = new Element[]
                {
                    new Row {
                        Spacing = 8,
                        Children = new Element[]
                        {
                            new Text { Value = "左" },
                            new Divider(Vertical: true),
                            new Text { Value = "右" },
                        }},
                }};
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

    /// <summary>默认样式选中 pill 为胶囊：16×3、圆角 = 高的一半（模板限幅后的满圆端），此前半径 1 看不出圆角。</summary>
    [Fact]
    public void SelectorBar_DefaultPill_IsCapsule()
    {
        var (engine, _) = Mount(new BreadcrumbHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var theme = ThemeAmbient.Current;
        var ops = DrawOps(root);
        var pill = Assert.Single(ops.OfType<FillRoundedRectOp>(), op =>
            op.Rect.Height == 3 && op.Fill is SolidColor c && c.Color == theme.AccentFillColorDefault);
        Assert.Equal(16, pill.Rect.Width, 2);
        Assert.Equal(1.5, pill.Radius.TopLeft, 0.01);
        Assert.Equal(1.5, pill.Radius.BottomRight, 0.01);
    }

    /// <summary>Segmented 选中填充对标 ToggleButton 状态表：选中 AccentFillColorDefault、
    /// 未选中 ControlFillColorDefault。此前选中误用未选中悬停色 ControlFillColorSecondary，
    /// 亮色下（F9@50% 叠 #F3F3F3 底）与未选中几乎同色、选中不可见。</summary>
    [Fact]
    public void SelectorBar_Segmented_Selected_UsesAccentFill()
    {
        var (engine, _) = Mount(new BreadcrumbHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);
        var theme = ThemeAmbient.Current;

        Color FillOf(string label)
        {
            var node = FindText(root, label).Parent!;
            var list = new DrawList();
            node.Draw(list, new DrawContext());
            var op = Assert.Single(list.Ops.OfType<FillRoundedRectOp>());
            return Assert.IsType<SolidColor>(op.Fill).Color;
        }

        Assert.Equal(theme.AccentFillColorDefault, FillOf("段A"));
        Assert.Equal(theme.ControlFillColorDefault, FillOf("段B"));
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

        // 局部坐标须平移至根坐标（绘制空间是根坐标）：Polygon 点 (10,25) 所在节点
        // 在行内 x≈96，落点应为 (106,25)；Path 首点 (0,30) 节点 x≈134 → (134,30)。
        // 此前直接用局部点绘制，形状跑到窗口左上角、在预期位置完全不可见。
        static IEnumerable<(double X, double Y)> PointsOf(IReadOnlyList<PathNode> path)
        {
            foreach (var node in path)
            {
                switch (node)
                {
                    case PathNode.MoveTo m: yield return (m.X, m.Y); break;
                    case PathNode.LineTo l: yield return (l.X, l.Y); break;
                    case PathNode.CurveTo c: yield return (c.X1, c.Y1); yield return (c.X2, c.Y2); yield return (c.X3, c.Y3); break;
                    case PathNode.QuadTo q: yield return (q.X1, q.Y1); yield return (q.X2, q.Y2); break;
                }
            }
        }

        var strokePaths = ops.OfType<StrokePathOp>().Select(op => op.PathData).ToList();
        Assert.Contains(strokePaths, path => PointsOf(path).Any(p => Math.Abs(p.X - 106) < 0.01 && Math.Abs(p.Y - 25) < 0.01));
        Assert.Contains(strokePaths, path => PointsOf(path).Any(p => Math.Abs(p.X - 134) < 0.01 && Math.Abs(p.Y - 30) < 0.01));

        // 椭圆须用三次贝塞尔（kappa 系数）而非二次：首段控制点 y = cy - ry*0.5523，
        // 二次误用 kappa 会让 45° 处内陷约 0.18*ry（此前画出的怪形状）。
        var ellipseFill = ops.OfType<FillPathOp>().Select(op => op.PathData)
            .First(path => path.OfType<PathNode.CurveTo>().Any());
        Assert.DoesNotContain(ellipseFill, node => node is PathNode.QuadTo);
        var firstCurve = ellipseFill.OfType<PathNode.CurveTo>().First();
        Assert.Equal(15 - 15 * 0.5522848, firstCurve.Y1, 0.01);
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

        // 无图标时胶囊留空：不生成「第」单字兜底图标节点（此前胶囊里一个首字、其余在胶囊外，与标签重复）。
        var texts = new List<string>();
        void Collect(Node n)
        {
            if (n is TextNode tn)
                texts.Add(tn.Text);
            foreach (var c in n.Children)
                Collect(c);
        }

        Collect(root);
        Assert.DoesNotContain("第", texts);
        Assert.Contains("第一", texts);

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

    /// <summary>标签必须在胶囊里：三项标签 TextNode 的 bounds 全部被各自胶囊节点包含，
    /// 且胶囊下内边距齐备（修复前胶囊只包图标 56×32、标签成列在其下方，必然出界）。</summary>
    [Fact]
    public void NavigationBar_Labels_Are_Inside_Capsules()
    {
        var (engine, _) = Mount(new NavigationBarIconsHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        foreach (var labelText in new[] { "第一", "第二", "第三" })
        {
            var label = FindText(root, labelText);
            // 标签 → 内容列 → 胶囊盒（祖先链上两级）。
            var capsule = label.Parent!.Parent!;
            var capX = capsule.Position.X;
            var capY = capsule.Position.Y;
            var capRight = capX + capsule.ArrangedSize.Width;
            var capBottom = capY + capsule.ArrangedSize.Height;
            var labRight = label.Position.X + label.ArrangedSize.Width;
            var labBottom = label.Position.Y + label.ArrangedSize.Height;

            Assert.True(label.Position.X >= capX && label.Position.Y >= capY &&
                        labRight <= capRight && labBottom <= capBottom,
                $"{labelText} 应在胶囊内：label=({label.Position.X:0},{label.Position.Y:0},{label.ArrangedSize.Width:0}x{label.ArrangedSize.Height:0}) capsule=({capX:0},{capY:0},{capsule.ArrangedSize.Width:0}x{capsule.ArrangedSize.Height:0})");
            // 下内边距 6（容差）+ 上方图标区（16图标+2间距+6上内边距）：标签不贴胶囊下缘、胶囊确实包了图标行。
            Assert.True(capBottom - labBottom >= 4, $"{labelText} 下方应留胶囊内边距，实际 {capBottom - labBottom:0.0}");
            Assert.True(label.Position.Y - capY >= 18, $"{labelText} 应在图标行之下（距胶囊顶 ≥18），实际 {label.Position.Y - capY:0.0}");
        }
    }

    static int Clicks;
    static int Selected = -1;
    static bool Closed;
    static readonly List<bool> CheckedValues = new();

    private sealed record HyperlinkHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new HyperlinkButton(() => Clicks++, Children: new Element[]
            {
                new Text { Value = "链接" },
            });
    }

    private sealed record ToggleButtonHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (value, setValue) = ctx.UseState(false);
            return new ToggleButton(value, v =>
            {
                CheckedValues.Add(v);
                setValue(v);
            }, Children: new Element[] { new Text { Value = "切换" } });
        }
    }

    private sealed record RepeatHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new RepeatButton(() => Clicks++, DelayMillis: 100, IntervalMillis: 50,
                Children: new Element[] { new Text { Value = "按住" } });
    }

    private sealed record DropDownHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new DropDownButton(Content: new Text { Value = "面板内容" }, Children: new Element[] { new Text { Value = "下拉" } });
    }

    private sealed record SplitHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new SplitButton(() => Clicks++, Content: new Text { Value = "菜单内容" }, Children: new Element[] { new Text { Value = "主操作" } });
    }

    private sealed record RadioButtonsHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (selected, setSelected) = ctx.UseState(0);
            return new RadioButtons(new[] { "甲", "乙", "丙" }, selected, i =>
            {
                Selected = i;
                setSelected(i);
            }, Header: "组头");
        }
    }

    private sealed record PasswordHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new PasswordBox("secret", _ => { });
    }

    private sealed record DividerHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) => new Divider();
    }

    private sealed record CardHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new Row {
                Spacing = 12,
                Children = new Element[]
                {
                    new Card(CardVariant.Outlined, () => Clicks++, Children: new Element[]
                    {
                        new Text { Value = "卡片" },
                    }),
                    new IconButton(() => Clicks++, Children: new Element[]
                    {
                        new Text { Value = "图" },
                    }),
                }};
    }

    private sealed record BadgeHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new Badge(Content: "99");
    }

    private sealed record InfoBarHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(true);
            return new InfoBar(InfoBarSeverity.Success, "标题", Message: "消息",
                IsOpen: open,
                OnCloseRequest: () =>
                {
                    Closed = true;
                    setOpen(false);
                });
        }
    }

    private sealed record BreadcrumbHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new Column {
                Spacing = 8,
                Children = new Element[]
                {
                    new BreadcrumbBar(new[] { "甲", "乙", "丙" }, i => Selected = i),
                    new SelectorBar(new[] { "一", "二", "三" }, 0, i => Selected = i),
                    new SelectorBar(new[] { "段A", "段B" }, 0, i => Selected = i, Style: SelectorBarStyle.Segmented),
                }};
    }

    private sealed record RatingHost : Element, IComposableElement, IHasDelegatesElement
    {
        public static float LastValue;

        public override Element? Render(RenderContext ctx)
        {
            var (value, setValue) = ctx.UseState(2f);
            return new RatingControl(value, v =>
            {
                LastValue = v;
                setValue(v);
            });
        }
    }

    private sealed record ShapesHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new Row {
                Spacing = 8,
                Children = new Element[]
                {
                    new Rectangle(40, 30, Fill: Color.Hex(0xFF0000)),
                    new Ellipse(40, 30, Fill: Color.Hex(0x00FF00)),
                    new Polygon(
                        new Point[] { new(10, 25), new(20, 5), new(30, 25) },
                        Stroke: Color.Hex(0x0000FF), StrokeWidth: 2),
                    new global::Reactor.Declarative.Controls.Path("M0,30 L15,5 L30,30", 30, 30, Stroke: Color.Hex(0xFFFFFF), StrokeWidth: 2),
                }};
    }

    private sealed record ExpanderHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (expanded, setExpanded) = ctx.UseState(false);
            return new Expander("展开头", new Text { Value = "内容区" }, expanded, setExpanded);
        }
    }

    private sealed record NavigationBarIconsHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (selected, _) = ctx.UseState(2);
            return new NavigationBar(new[] { "第一", "第二", "第三" },
                Icons: new Element?[]
                {
                    new Icon(IconImages.NavHome16),
                    new Icon(IconImages.NavSearch16),
                    new Icon(IconImages.NavSettings16),
                },
                selected, _ => { });
        }
    }

    private sealed record NavigationHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (selected, setSelected) = ctx.UseState(0);
            var pagerState = ctx.UseMemo(() => new PagerState());
            return new Column {
                Spacing = 8,
                Children = new Element[]
                {
                    new NavigationBar(new[] { "第一", "第二", "第三" }, Icons: null, selected, i =>
                    {
                        Selected = i;
                        setSelected(i);
                    }),
                    new Box {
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
                        }},
                }};
        }
    }
}
