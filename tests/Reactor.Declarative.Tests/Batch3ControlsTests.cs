using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Xunit;
using Reactor.Declarative.Controls;

namespace Reactor.Declarative.Tests;

/// <summary>第三批简单控件回归：NumberBox/CalendarDatePicker/GridView/SplitView/Chip 家族/UniformGrid/TitleBar/ColorPicker。</summary>
public sealed class Batch3ControlsTests
{
    static (ComponentEngine Engine, ManualRecomposerScheduler Scheduler) Mount(Element root)
    {
        var scheduler = new ManualRecomposerScheduler();
        var engine = new ComponentEngine(root, new FixedTextShaper(), scheduler: scheduler);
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

    static void LayoutPopup(Node contentRoot)
    {
        contentRoot.Measure(Constraints.Loose(600, 600), new MeasureContext());
        contentRoot.Place(Point.Zero, new PlacementContext());
    }

    static float LastNumber;
    static int GridSelected = -1;
    static bool FilterSelected;
    static int ChipClicks;
    static int ChipCloses;
    static DateOnly? CalendarPicked;
    static int TitleBarCloses;
    static Color PickerColor;

    // —— NumberBox ——

    [Fact]
    public void NumberBox_StepButton_Steps_Value()
    {
        LastNumber = 10;
        var (engine, scheduler) = Mount(new NumberBoxHost(NumberBoxSpinButtonPlacementMode.Compact));
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        var node = Find<NumericUpDownNode>(root);
        Assert.Equal(NumberBoxSpinButtonPlacementMode.Compact, node.SpinButtonPlacementMode);
        Assert.NotNull(FindText(root, "数量"));

        // Compact 上钮中心：右端 32 宽竖排上半（上边距 1、钮高 (H-6)/2）。
        var upCenter = new Point(
            node.Position.X + node.ArrangedSize.Width - 16,
            node.Position.Y + 1 + (node.ArrangedSize.Height - 6) / 4);
        var processor = new PointerInputEventProcessor();
        Send(processor, root, PointerEventType.Move, upCenter);
        Click(processor, root, upCenter);
        scheduler.RunFrame();

        Assert.Equal(11, LastNumber);
    }

    [Fact]
    public void NumberBox_Inline_Step_After_Hover()
    {
        LastNumber = 10;
        var (engine, scheduler) = Mount(new NumberBoxHost(NumberBoxSpinButtonPlacementMode.Inline));
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        var node = Find<NumericUpDownNode>(root);
        Assert.Equal(NumberBoxSpinButtonPlacementMode.Inline, node.SpinButtonPlacementMode);

        // Inline 上钮并排左钮（距右 4+32+4、钮宽 32、高满）：先 Move 热区浮现，再按压步进。
        var upCenter = new Point(
            node.Position.X + node.ArrangedSize.Width - 72 + 16,
            node.Position.Y + node.ArrangedSize.Height / 2);
        var processor = new PointerInputEventProcessor();
        Send(processor, root, PointerEventType.Move, upCenter);
        Click(processor, root, upCenter);
        scheduler.RunFrame();

        Assert.Equal(11, LastNumber);
    }

    [Fact]
    public void NumberBox_Hidden_Has_No_Spin_Area()
    {
        LastNumber = 10;
        var (engine, scheduler) = Mount(new NumberBoxHost(NumberBoxSpinButtonPlacementMode.Hidden));
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        var node = Find<NumericUpDownNode>(root);
        Assert.Equal(NumberBoxSpinButtonPlacementMode.Hidden, node.SpinButtonPlacementMode);

        // 右侧原 Compact 上钮位置点击不应步进。
        var processor = new PointerInputEventProcessor();
        var upCenter = new Point(
            node.Position.X + node.ArrangedSize.Width - 56,
            node.Position.Y + node.ArrangedSize.Height / 2);
        Click(processor, root, upCenter);
        scheduler.RunFrame();
        Assert.Equal(10, LastNumber);
    }

    private sealed record NumberBoxHost(NumberBoxSpinButtonPlacementMode Mode) : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (value, setValue) = ctx.UseState(10f);
            LastNumber = value;
            return new NumberBox(value, v =>
            {
                LastNumber = v;
                setValue(v);
            }, Header: "数量", SpinButtonPlacementMode: Mode, Width: 180);
        }
    }

    // —— CalendarDatePicker ——

    [Fact]
    public void CalendarDatePicker_Select_Closes_And_Reports()
    {
        CalendarPicked = null;
        var (engine, scheduler) = Mount(new CalendarDatePickerHost());
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "2026-01-01")));
        scheduler.RunFrame();
        Layout(root);

        var anchor = FindPopupAnchor(root);
        Assert.Single(anchor.ContentRoot.Children);
        LayoutPopup(anchor.ContentRoot);

        var grid = Find<CalendarGridNode>(anchor.ContentRoot);
        var cell = grid.Children.Cast<CalendarGridNode.CalendarDayCellNode>()
            .Single(c => c.Date == new DateOnly(2026, 1, 15));
        Click(processor, anchor.ContentRoot, CenterOf(cell));
        scheduler.RunFrame();

        Assert.Equal(new DateOnly(2026, 1, 15), CalendarPicked);
        Assert.Empty(anchor.ContentRoot.Children);
    }

    private sealed record CalendarDatePickerHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (expanded, setExpanded) = ctx.UseState(false);
            var (date, setDate) = ctx.UseState<DateOnly?>(new DateOnly(2026, 1, 1));
            return new CalendarDatePicker(
                date, expanded,
                () => setExpanded(!expanded),
                picked =>
                {
                    CalendarPicked = picked;
                    setDate(picked);
                },
                Today: new DateOnly(2026, 1, 15));
        }
    }

    // —— GridView ——

    [Fact]
    public void GridView_Click_Selects_Item()
    {
        GridSelected = -1;
        var (engine, scheduler) = Mount(new GridViewHost());
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        Assert.NotNull(Find<LazyGridNode>(root));
        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "项4")));
        scheduler.RunFrame();

        Assert.Equal(4, GridSelected);
    }

    private sealed record GridViewHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (selected, setSelected) = ctx.UseState(0);
            var items = new Element[9];
            for (var i = 0; i < 9; i++)
                items[i] = new Text { Value = $"项{i}" };
            return new Box {
                Modifier = Modifier.Empty.Then(new SizeElement(300, 240)),
                Children = new Element[]
                {
                    new GridView(items, selected, index =>
                    {
                        GridSelected = index;
                        setSelected(index);
                    }, Columns: 3),
                }};
        }
    }

    // —— SplitView ——

    [Theory]
    [InlineData(SplitViewDisplayMode.Inline, true, 320)]
    [InlineData(SplitViewDisplayMode.CompactInline, false, 48)]
    [InlineData(SplitViewDisplayMode.Overlay, true, 320)]
    [InlineData(SplitViewDisplayMode.CompactOverlay, false, 48)]
    public void SplitView_Pane_Widths_Per_Mode(SplitViewDisplayMode mode, bool open, double expectedWidth)
    {
        var (engine, _) = Mount(new SplitViewHost(mode, open));
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        var paneLabel = FindText(root, "PANE");
        Assert.Equal(expectedWidth, paneLabel.Parent!.ArrangedSize.Width);

        if (mode is SplitViewDisplayMode.Overlay && open)
        {
            // 覆盖模式窗格不推挤内容：内容标签与根左对齐。
            Assert.Equal(0, FindText(root, "CONTENT").Position.X);
        }
    }

    [Fact]
    public void SplitView_Inline_Closed_Has_No_Pane()
    {
        var (engine, _) = Mount(new SplitViewHost(SplitViewDisplayMode.Inline, false));
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        Assert.Throws<InvalidOperationException>(() => FindText(root, "PANE"));
        Assert.NotNull(FindText(root, "CONTENT"));
    }

    private sealed record SplitViewHost(SplitViewDisplayMode Mode, bool Open) : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new Box {
                Modifier = Modifier.Empty.Then(new SizeElement(600, 300)),
                Children = new Element[]
                {
                    new SplitView(
                        new Text { Value = "PANE" },
                        new Text { Value = "CONTENT" },
                        Open, DisplayMode: Mode),
                }};
    }

    // —— Chips ——

    [Fact]
    public void FilterChip_Click_Toggles()
    {
        FilterSelected = false;
        var (engine, scheduler) = Mount(new FilterChipHost());
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "筛选")));
        scheduler.RunFrame();

        Assert.True(FilterSelected);
    }

    [Fact]
    public void InputChip_Close_Click_Does_Not_Invoke_Body_Click()
    {
        ChipClicks = 0;
        ChipCloses = 0;
        var (engine, scheduler) = Mount(new InputChipHost());
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        // 关闭钮：右侧 24 宽区（右内边距 8），字形为矢量绘制无文本节点，按几何定位。
        var closePoint = new Point(root.ArrangedSize.Width - 20, root.ArrangedSize.Height / 2);
        Click(processor, root, closePoint);
        scheduler.RunFrame();

        Assert.Equal(1, ChipCloses);
        Assert.Equal(0, ChipClicks);
    }

    /// <summary>§7.3 Chip 语义回归：FilterChip 选中时对勾为矢量字形（无文本 ✓ 节点）、语义 Selected 置位、底为强调色。</summary>
    [Fact]
    public void FilterChip_Selected_Check_Is_Glyph_With_Selected_Semantics()
    {
        var (engine, _) = Mount(new FilterChipSelectedHost());
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        Assert.ThrowsAny<Exception>(() => FindText(root, "✓"));

        static bool Walk(Node n) =>
            n.Modifiers.Find<Semantics>() is { } s && s.Configuration.Get(SemanticsProperties.Selected)
            || n.Children.Any(Walk);
        Assert.True(Walk(root));

        var list = new DrawList();
        root.Draw(list, new DrawContext());
        Assert.Contains(list.Ops.OfType<FillRoundedRectOp>(),
            op => op.Fill is SolidColor c && c.Color == ThemeAmbient.Current.AccentFillColorDefault);
    }

    private sealed record FilterChipSelectedHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new FilterChip("筛选", true, _ => { });
    }

    private sealed record FilterChipHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (selected, setSelected) = ctx.UseState(false);
            return new FilterChip("筛选", selected, value =>
            {
                FilterSelected = value;
                setSelected(value);
            });
        }
    }

    private sealed record InputChipHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new InputChip("标签",
                OnClick: () => ChipClicks++,
                OnClose: () => ChipCloses++);
    }

    // —— UniformGrid ——

    [Fact]
    public void UniformGrid_Arranges_In_Rows()
    {
        var (engine, _) = Mount(new UniformGridHost());
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        var first = FindText(root, "格0");
        var second = FindText(root, "格1");
        var third = FindText(root, "格2");
        Assert.True(second.Position.X > first.Position.X);
        Assert.True(third.Position.Y > first.Position.Y);
        Assert.Equal(first.Position.Y, second.Position.Y);
    }

    private sealed record UniformGridHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new UniformGrid(
                new Element[]
                {
                    new Text { Value = "格0" },
                    new Text { Value = "格1" },
                    new Text { Value = "格2" },
                    new Text { Value = "格3" },
                },
                Columns: 2, Width: 200, Height: 100);
    }

    // —— TitleBar ——

    [Fact]
    public void TitleBar_Close_Button_Invokes()
    {
        TitleBarCloses = 0;
        var (engine, scheduler) = Mount(new TitleBarHost());
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        Assert.NotNull(FindText(root, "我的应用"));
        Assert.NotNull(FindText(root, "副标题"));

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "✕")));
        scheduler.RunFrame();

        Assert.Equal(1, TitleBarCloses);
    }

    private sealed record TitleBarHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new TitleBar(
                "我的应用", "副标题",
                ShowCaptionButtons: true,
                OnClose: () => TitleBarCloses++);
    }

    // —— ColorPicker ——

    [Fact]
    public void ColorPicker_Hsv_Roundtrip()
    {
        var cases = new[]
        {
            Color.FromRgb(255, 0, 0),
            Color.FromRgb(0, 255, 0),
            Color.FromRgb(0, 0, 255),
            Color.FromRgb(128, 64, 32),
            Color.FromRgb(0, 0, 0),
            Color.FromRgb(255, 255, 255),
        };
        foreach (var color in cases)
        {
            var (h, s, v) = ColorPickerHsv.FromRgb(color);
            var back = ColorPickerHsv.ToRgb(h, s, v, 255);
            Assert.Equal(color.R, back.R);
            Assert.Equal(color.G, back.G);
            Assert.Equal(color.B, back.B);
        }
    }

    [Fact]
    public void ColorPicker_Spectrum_Press_Changes_Color()
    {
        PickerColor = Color.FromRgb(255, 0, 0);
        var (engine, scheduler) = Mount(new ColorPickerHost());
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        var spectrum = FindByArrangedSize(root, 256, 160);
        var processor = new PointerInputEventProcessor();
        Click(processor, root, new Point(
            spectrum.Position.X + 200,
            spectrum.Position.Y + 40));
        scheduler.RunFrame();

        // 红基底 hue=0、高饱和中高明度：R 高、G≈B 低。
        Assert.True(PickerColor.R > 150, $"R={PickerColor.R}");
        Assert.True(Math.Abs(PickerColor.G - PickerColor.B) <= 2, $"G={PickerColor.G} B={PickerColor.B}");
        Assert.True(PickerColor.G < 120, $"G={PickerColor.G}");
    }

    static Node FindByArrangedSize(Node root, double width, double height)
    {
        if (root.ArrangedSize.Width.Equals(width) && root.ArrangedSize.Height.Equals(height))
            return root;

        foreach (var child in root.Children)
        {
            try { return FindByArrangedSize(child, width, height); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException($"未找到尺寸 {width}x{height} 的节点。");
    }

    // —— NavigationView（WinUI 左窗格家族） ——

    static string? NavInvoked;
    static string? NavSelected;
    static bool NavPaneOpen;
    static readonly List<bool> NavPaneValues = new();

    static void LayoutWidth(Node root, double width)
    {
        root.Measure(Constraints.Loose(width, 600), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    static double AncestorWidth(Node node, double width)
    {
        for (Node? current = node; current is not null; current = current.Parent)
        {
            if (current.ArrangedSize.Width.Equals(width))
                return width;
        }

        return -1;
    }

    static Focusable? FindFocusableUp(Node node)
    {
        for (Node? current = node; current is not null; current = current.Parent)
        {
            if (current.Modifiers.Find<Focusable>() is { } focusable)
                return focusable;
        }

        return null;
    }

    [Fact]
    public void NavigationView_Auto_Expanded_At_Wide()
    {
        NavPaneValues.Clear();
        var (engine, scheduler) = Mount(new NavAutoHost());
        using var _engine = engine;
        var root = engine.Root!;
        LayoutWidth(root, 1200);
        scheduler.RunFrame();
        scheduler.RunFrame();
        LayoutWidth(root, 1200);

        var label = FindText(root, "Alpha");
        Assert.Equal(320, AncestorWidth(label, 320));
    }

    [Fact]
    public void NavigationView_Auto_Compact_At_Mid_Closes_Pane_Initially()
    {
        NavPaneValues.Clear();
        var (engine, scheduler) = Mount(new NavAutoHost());
        using var _engine = engine;
        var root = engine.Root!;
        LayoutWidth(root, 800);
        scheduler.RunFrame();
        LayoutWidth(root, 800);

        Assert.Contains(false, NavPaneValues);
        Assert.Throws<InvalidOperationException>(() => FindText(root, "Alpha"));
        // 紧凑列图标回退首字母可见，窗格宽 48。
        var icon = FindText(root, "A");
        Assert.Equal(48, AncestorWidth(icon, 48));
    }

    [Fact]
    public void NavigationView_Auto_Minimal_At_Narrow_Toggle_Opens_Overlay()
    {
        NavPaneValues.Clear();
        NavPaneOpen = false;
        var (engine, scheduler) = Mount(new NavAutoHost());
        using var _engine = engine;
        var root = engine.Root!;
        LayoutWidth(root, 500);
        scheduler.RunFrame();
        scheduler.RunFrame();
        LayoutWidth(root, 500);

        Assert.Throws<InvalidOperationException>(() => FindText(root, "Alpha"));

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(Find<VectorImageNode>(root)));
        scheduler.RunFrame();
        LayoutWidth(root, 500);

        Assert.True(NavPaneOpen);
        Assert.NotNull(FindText(root, "Alpha"));
    }

    [Fact]
    public void NavigationView_Group_Expands_And_Selects()
    {
        NavInvoked = null;
        NavSelected = null;
        var (engine, scheduler) = Mount(new NavGroupHost());
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        Assert.Throws<InvalidOperationException>(() => FindText(root, "子项一"));

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "分组")));
        scheduler.RunFrame();
        Layout(root);

        Assert.Equal("group", NavSelected);
        Assert.NotNull(FindText(root, "子项一"));

        Click(processor, root, CenterOf(FindText(root, "子项一")));
        scheduler.RunFrame();

        Assert.Equal("child1", NavSelected);
        Assert.Equal("child1", NavInvoked);
    }

    [Fact]
    public void NavigationView_Settings_Item_Invokes_Sentinel_Tag()
    {
        NavInvoked = null;
        var (engine, scheduler) = Mount(new NavSettingsHost());
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        // 设置项图标为抠取字形的矢量图节点（非文本回退）。
        Assert.NotNull(Find<VectorImageNode>(root));

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "Settings")));
        scheduler.RunFrame();

        Assert.Equal(NavigationViewTags.Settings, NavInvoked);
    }

    [Fact]
    public void NavigationView_ArrowKeys_Move_Focus()
    {
        var (engine, scheduler) = Mount(new NavAutoHost());
        using var _engine = engine;
        var root = engine.Root!;
        var owner = new FocusOwner(root);
        LayoutWidth(root, 1200);
        scheduler.RunFrame();
        scheduler.RunFrame();
        LayoutWidth(root, 1200);

        var first = FindFocusableUp(FindText(root, "Alpha"));
        var second = FindFocusableUp(FindText(root, "Beta"));
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.True(first!.RequestFocus());
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Down, KeyEventType.KeyDown, KeyboardModifiers.None)));
        _ = scheduler;
        Assert.True(second!.IsFocused);
    }

    [Fact]
    public void NavigationView_Row_Stretches_To_Pane_And_Indicator_Is_3x16()
    {
        var (engine, scheduler) = Mount(new NavGroupHost());
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "分组")));
        scheduler.RunFrame();
        Layout(root);

        // 行外框（label 祖先第 2 层）拉伸到窗格宽 320。
        var rowBox = FindText(root, "分组").Parent!.Parent!;
        var chain = new List<string>();
        for (Node? n = FindText(root, "分组"); n is not null; n = n.Parent)
            chain.Add($"{n.GetType().Name} {n.ArrangedSize.Width}x{n.ArrangedSize.Height}");
        Assert.True(rowBox.ArrangedSize.Width.Equals(320), "chain: " + string.Join(" | ", chain));

        // 指示胶囊由绘制层画（3x16、强调色）：选中项（分组）行内应有此填充矩形，
        // 且左缘贴行胶囊背景左缘（rowX+4），不被父 Box 拉宽/移位。
        var list = new DrawList();
        root.Draw(list, new DrawContext());
        var theme = ThemeAmbient.Current;
        var pill = Assert.Single(list.Ops.OfType<FillRoundedRectOp>(), op =>
            op.Fill is SolidColor c && c.Color == theme.AccentFillColorDefault && op.Rect.Width == 3);
        Assert.Equal(16, pill.Rect.Height);
        Assert.Equal(rowBox.Position.X + 4, pill.Rect.X, 1);
    }

    /// <summary>二级项指示胶囊左缘对齐一级图标右边缘（行左+32）；文本位 = 行左 + 4（边距）+ 31（深度缩进）
    /// + 8（折叠图标列）+ 4（Presenter 左距）= 47（无图标列时），与一级文本位 +48 对齐。
    /// 2026-12-15 用户以 WinUI Gallery 截图明确两条对齐线（胶囊↔图标右缘、二级文字↔一级文字）。</summary>
    [Fact]
    public void NavigationView_Depth1_Pill_AtLayoutLeft()
    {
        NavInvoked = null;
        NavSelected = null;
        var (engine, scheduler) = Mount(new NavGroupHost());
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "分组")));
        scheduler.RunFrame();
        Layout(root);
        Click(processor, root, CenterOf(FindText(root, "子项一")));
        scheduler.RunFrame();
        Layout(root);
        Assert.Equal("child1", NavSelected);

        // 子项一的行外框与标签位置。
        var rowBox = FindText(root, "子项一").Parent!.Parent!;
        var label = FindText(root, "子项一");

        var list = new DrawList();
        root.Draw(list, new DrawContext());
        var theme = ThemeAmbient.Current;
        var pill = Assert.Single(list.Ops.OfType<FillRoundedRectOp>(), op =>
            op.Fill is SolidColor c && c.Color == theme.AccentFillColorDefault && op.Rect.Width == 3);

        // 指示胶囊左缘对齐一级图标右边缘（行左 + 4 + 12 + 16 = +32），16 高、半径 1.5；二级项文本位：
        // LayoutRoot 左距 4 + ContentGrid 缩进 31 + 折叠图标列 8 + ContentPresenter 左距 4 = 47（无图标列时）。
        Assert.Equal(rowBox.Position.X + 32, pill.Rect.X, 2);
        Assert.Equal(16, pill.Rect.Height);
        Assert.Equal(1.5, pill.Radius.TopLeft, 0.01);
        Assert.Equal(47, label.Position.X - rowBox.Position.X, 1);
    }

    private sealed record NavAutoHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (selected, setSelected) = ctx.UseState<string?>("alpha");
            var (paneOpen, setPaneOpen) = ctx.UseState(true);
            NavPaneOpen = paneOpen;
            return new Box {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Children = new Element[]
                {
                    new NavigationView(
                        new[]
                        {
                            new NavigationItem("Alpha", Tag: "alpha"),
                            new NavigationItem("Beta", Tag: "beta"),
                        },
                        new Text { Value = "内容" },
                        SelectedTag: selected,
                        OnSelectionChanged: tag => { NavSelected = tag; if (tag is not null) setSelected(tag); },
                        OnItemInvoked: tag => NavInvoked = tag,
                        IsPaneOpen: paneOpen,
                        OnPaneOpenChanged: value =>
                        {
                            NavPaneValues.Add(value);
                            NavPaneOpen = value;
                            setPaneOpen(value);
                        }),
                }};
        }
    }

    private sealed record NavGroupHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (selected, setSelected) = ctx.UseState<string?>(null);
            return new NavigationView(
                new[]
                {
                    new NavigationItem("分组", Tag: "group")
                    {
                        Children = new[]
                        {
                            new NavigationItem("子项一", Tag: "child1"),
                            new NavigationItem("子项二", Tag: "child2"),
                        },
                    },
                },
                new Text { Value = "内容" },
                SelectedTag: selected,
                OnSelectionChanged: tag => { NavSelected = tag; if (tag is not null) setSelected(tag); },
                OnItemInvoked: tag => NavInvoked = tag,
                PaneDisplayMode: NavigationViewPaneDisplayMode.Left);
        }
    }

    private sealed record NavSettingsHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (selected, setSelected) = ctx.UseState<string?>(null);
            return new NavigationView(
                new[] { new NavigationItem("主页", Tag: "home") },
                new Text { Value = "内容" },
                SelectedTag: selected,
                OnSelectionChanged: tag => { if (tag is not null) setSelected(tag); },
                OnItemInvoked: tag => NavInvoked = tag,
                IsSettingsVisible: true,
                PaneDisplayMode: NavigationViewPaneDisplayMode.Left);
        }
    }

    private sealed record ColorPickerHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (color, setColor) = ctx.UseState(Color.FromRgb(255, 0, 0));
            PickerColor = color;
            return new ColorPicker(color, next =>
            {
                PickerColor = next;
                setColor(next);
            });
        }
    }
}
