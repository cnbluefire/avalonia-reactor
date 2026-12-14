using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;
using Reactor.Declarative.Controls;

namespace Reactor.Declarative.Tests;

/// <summary>第二批简单控件回归：ContentDialog/TeachingTip/ListView/ListBox/TreeView/MenuBar/CommandBar/AutoSuggestBox/TabView/Snackbar/CalendarView/NavigationView。</summary>
public sealed class Batch2ControlsTests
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

    static int Clicks;
    static int Selected = -1;
    static string? SelectedTag;
    static int LeafClicks;
    static string? Chosen;
    static bool Closed;

    [Fact]
    public async Task ContentDialog_PrimaryClick_Invokes_And_Closes()
    {
        Clicks = 0;
        Closed = false;
        var clock = new ManualFrameClock();
        var (engine, scheduler) = Mount(new ContentDialogHost(), clock);
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "打开对话框")));
        scheduler.RunFrame();
        Layout(root);

        var anchor = FindPopupAnchor(root);
        Assert.Single(anchor.ContentRoot!.Children);
        LayoutPopup(anchor.ContentRoot);

        Click(processor, anchor.ContentRoot, CenterOf(FindText(anchor.ContentRoot, "确定")));
        scheduler.RunFrame();

        Assert.Equal(1, Clicks);
        Assert.True(Closed);

        // 退场动画期间节点保留（离场规格 167ms），播完由协调器摘除。
        Assert.Single(anchor.ContentRoot.Children);
        for (var i = 0; i < 10; i++)
        {
            clock.Advance(50_000_000);
            scheduler.RunFrame();
            await Task.Delay(1);
        }

        Assert.Empty(anchor.ContentRoot.Children);
    }

    [Fact]
    public void ContentDialog_Escape_Closes()
    {
        Closed = false;
        var (engine, scheduler) = Mount(new ContentDialogHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "打开对话框")));
        scheduler.RunFrame();
        Layout(root);

        var anchor = FindPopupAnchor(root);
        var contentRoot = anchor.ContentRoot!;
        LayoutPopup(contentRoot);

        var owner = new FocusOwner(contentRoot);
        Assert.True(owner.MoveFocus(FocusDirection.Next));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Escape, KeyEventType.KeyDown, KeyboardModifiers.None)));
        scheduler.RunFrame();

        Assert.True(Closed);
    }

    static void LayoutPopup(Node contentRoot)
    {
        contentRoot.Measure(Constraints.Loose(600, 600), new MeasureContext());
        contentRoot.Place(Point.Zero, new PlacementContext());
    }

    [Fact]
    public void TeachingTip_Open_And_Close()
    {
        var (engine, scheduler) = Mount(new TeachingTipHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "锚点")));
        scheduler.RunFrame();
        Layout(root);

        var anchor = FindPopupAnchor(root);
        Assert.Single(anchor.ContentRoot!.Children);
        LayoutPopup(anchor.ContentRoot);
        FindText(anchor.ContentRoot, "教学内容");

        Click(processor, anchor.ContentRoot, CenterOf(FindText(anchor.ContentRoot, "关闭")));
        scheduler.RunFrame();
        Assert.Empty(anchor.ContentRoot.Children);
    }

    /// <summary>§7.3 TeachingTip 模板回归：卡片朝锚侧绘 20×10 三角尾巴（TailPolygon），且尾巴在内容量测界内（装饰边距加高）。</summary>
    [Fact]
    public void TeachingTip_Draws_Tail_Polygon()
    {
        var (engine, scheduler) = Mount(new TeachingTipHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "锚点")));
        scheduler.RunFrame();
        Layout(root);

        var anchor = FindPopupAnchor(root);
        var contentRoot = anchor.ContentRoot!;
        LayoutPopup(contentRoot);

        var list = new DrawList();
        contentRoot.Draw(list, new DrawContext());
        static (double W, double H) BBox(FillPathOp op)
        {
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var node in op.PathData)
            {
                var (x, y) = node switch
                {
                    PathNode.MoveTo m => (m.X, m.Y),
                    PathNode.LineTo l => (l.X, l.Y),
                    _ => (double.NaN, double.NaN),
                };
                if (double.IsNaN(x))
                    continue;
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
            }

            return (maxX - minX, maxY - minY);
        }

        Assert.Contains(list.Ops.OfType<FillPathOp>(), op =>
        {
            var (w, h) = BBox(op);
            return Math.Abs(w - 20) < 0.01 && Math.Abs(h - 10) < 0.01;
        });
    }

    [Fact]
    public void ListView_And_ListBox_Select_Row()
    {
        Selected = -1;
        var (engine, scheduler) = Mount(new ListHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "行乙")));
        scheduler.RunFrame();
        Assert.Equal(1, Selected);

        Click(processor, root, CenterOf(FindText(root, "盒乙")));
        scheduler.RunFrame();
        Assert.Equal(1, Selected);
    }

    /// <summary>§7.3 模板回归：ListView 选中指示器为 3×16 胶囊（非旧实现全高强调条），ListBox（plain）无指示器。</summary>
    [Fact]
    public void ListView_Selected_Draws_Capsule_Pill()
    {
        Selected = -1;
        var (engine, _) = Mount(new ListHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var list = new DrawList();
        root.Draw(list, new DrawContext());
        var theme = ThemeAmbient.Current;
        var fills = list.Ops.OfType<FillRoundedRectOp>().ToList();
        Assert.Single(fills, op => op.Fill is SolidColor c && c.Color == theme.AccentFillColorDefault
            && op.Rect.Width == 3 && op.Rect.Height == 16);
        Assert.DoesNotContain(fills, op => op.Fill is SolidColor c && c.Color == theme.AccentFillColorDefault
            && op.Rect.Height > 20);
    }

    /// <summary>ListViewItem 指示胶囊展示动画（与 SelectorBar pill 同规格、沿 Y 轴）：选中翻转后
    /// 胶囊高度 4→16 + 不透明度渐变（167ms），中段高度介于其间，落定为 16。</summary>
    [Fact]
    public async Task ListView_Pill_RevealAnimatesAlongY()
    {
        Selected = -1;
        var clock = new ManualFrameClock();
        var (engine, scheduler) = Mount(new ListHost(), clock);
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);
        var theme = ThemeAmbient.Current;

        FillRoundedRectOp? Pill()
        {
            var list = new DrawList();
            root.Draw(list, new DrawContext());
            // 动画中段不透明度渐变（<255），按 RGB 匹配强调色。
            var accent = theme.AccentFillColorDefault;
            return list.Ops.OfType<FillRoundedRectOp>().SingleOrDefault(op =>
                op.Fill is SolidColor c && c.Color.R == accent.R && c.Color.G == accent.G && c.Color.B == accent.B
                && op.Rect.Width == 3);
        }

        async Task AdvanceClock(int steps)
        {
            for (var i = 0; i < steps; i++)
            {
                clock.Advance(50_000_000);
                scheduler.RunFrame();
                await Task.Delay(1);
            }
        }

        // 首项初始选中：动画落定后胶囊满高 16。
        await AdvanceClock(12);
        Layout(root);
        Assert.Equal(16, Pill()?.Rect.Height);

        // 切到行乙：翻转瞬间新胶囊尚未展开（进度 0 不画或高 ≤5），旧胶囊即时消失。
        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "行乙")));
        scheduler.RunFrame();
        Layout(root);
        var atFlip = Pill();
        Assert.True(atFlip is null || atFlip.Rect.Height <= 5,
            $"翻转瞬间新胶囊应从小展开，实际高 {atFlip?.Rect.Height}");

        // 中段：高度介于基线与满高之间（Y 轴缩放进行中）。
        await AdvanceClock(2);
        Layout(root);
        var mid = Pill();
        Assert.NotNull(mid);
        Assert.True(mid!.Rect.Height > 5 && mid.Rect.Height < 16,
            $"中段胶囊高度应介于 5 与 16 之间，实际 {mid.Rect.Height}");

        // 落定：满高 16。
        await AdvanceClock(10);
        Layout(root);
        Assert.Equal(16, Pill()?.Rect.Height);
    }

    [Fact]
    public void TreeView_Expand_And_Select()
    {
        PickedHeader = null;
        var (engine, scheduler) = Mount(new TreeHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        Assert.Throws<InvalidOperationException>(() => FindText(root, "子项"));

        var rootText = FindText(root, "根节点");
        var processor = new PointerInputEventProcessor();
        Click(processor, root, new Point(rootText.Position.X - 14, CenterOf(rootText).Y));
        scheduler.RunFrame();
        Layout(root);

        var child = FindText(root, "子项");
        Click(processor, root, CenterOf(child));
        scheduler.RunFrame();
        Assert.Equal("子项", PickedHeader);
    }

    static string? PickedHeader;

    [Fact]
    public void MenuBar_Opens_Leaf_And_CommandBar_Overflow()
    {
        LeafClicks = 0;
        var (engine, scheduler) = Mount(new MenuBarHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "文件")));
        scheduler.RunFrame();
        Layout(root);

        var anchor = FindPopupAnchor(root);
        Assert.Single(anchor.ContentRoot!.Children);
        LayoutPopup(anchor.ContentRoot);
        Click(processor, anchor.ContentRoot, CenterOf(FindText(anchor.ContentRoot, "打开")));
        scheduler.RunFrame();
        Assert.Equal(1, LeafClicks);
    }

    /// <summary>MenuBar 下拉入场滑动（WinUI Flyout PopupThemeTransition）：锚的 EntranceSlide 必须为真
    ///（呈现器据此驱动纵向滑入）。此前菜单经 AttachSelectionPopup 未传 entranceSlide（默认 false），
    /// 下拉改为瞬间出现、无动画（用户 2026-12-15 报）。</summary>
    [Fact]
    public void MenuBar_Dropdown_HasEntranceSlide()
    {
        var (engine, scheduler) = Mount(new MenuBarHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "文件")));
        scheduler.RunFrame();
        Layout(root);

        var anchor = FindPopupAnchor(root);
        Assert.True(anchor.State.EntranceSlide, "MenuBar 下拉锚应开启入场滑动（EntranceSlide）");
    }

    static List<PopupAnchorModifierNode> AllPopupAnchors(Node root)
    {
        var result = new List<PopupAnchorModifierNode>();
        void Walk(Node node)
        {
            if (node.Modifiers.Find<PopupAnchorModifierNode>() is { } anchor)
                result.Add(anchor);
            foreach (var child in node.Children)
                Walk(child);
        }

        Walk(root);
        return result;
    }

    /// <summary>hover-switch（§7.3 MenuBar）：菜单打开时悬停兄弟顶栏即切换展开（OnPointerEntered 语义）。</summary>
    [Fact]
    public void MenuBar_HoverSwitches_Open_Menu()
    {
        LeafClicks = 0;
        var (engine, scheduler) = Mount(new MenuBarHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "文件")));
        scheduler.RunFrame();
        Layout(root);

        var anchors = AllPopupAnchors(root);
        Assert.Equal(2, anchors.Count);
        Assert.Single(anchors[0].ContentRoot!.Children);
        LayoutPopup(anchors[0].ContentRoot!);
        FindText(anchors[0].ContentRoot!, "打开");

        // 悬停移动到兄弟顶栏「编辑」：应切换展开（文件关闭、编辑打开）。
        Send(processor, root, PointerEventType.Move, CenterOf(FindText(root, "编辑")));
        scheduler.RunFrame();
        Layout(root);

        Assert.Empty(anchors[0].ContentRoot!.Children);
        Assert.Single(anchors[1].ContentRoot!.Children);
        LayoutPopup(anchors[1].ContentRoot!);
        FindText(anchors[1].ContentRoot!, "复制");
    }

    /// <summary>顶栏键盘（§7.3 MenuBar）：Down 开菜单、Right 移焦并跟随切换到兄弟菜单。</summary>
    [Fact]
    public void MenuBar_Keyboard_DownOpens_RightMovesAndSwitches()
    {
        LeafClicks = 0;
        var (engine, scheduler) = Mount(new MenuBarHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var owner = new FocusOwner(root);
        Assert.True(owner.MoveFocus(FocusDirection.Next));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Down, KeyEventType.KeyDown, KeyboardModifiers.None)));
        scheduler.RunFrame();
        Layout(root);

        var anchors = AllPopupAnchors(root);
        Assert.Single(anchors[0].ContentRoot!.Children);
        LayoutPopup(anchors[0].ContentRoot!);
        FindText(anchors[0].ContentRoot!, "打开");

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Right, KeyEventType.KeyDown, KeyboardModifiers.None)));
        scheduler.RunFrame();
        Layout(root);

        Assert.Empty(anchors[0].ContentRoot!.Children);
        Assert.Single(anchors[1].ContentRoot!.Children);
        LayoutPopup(anchors[1].ContentRoot!);
        FindText(anchors[1].ContentRoot!, "复制");
    }

    /// <summary>级联：MenuBar 下拉中带子菜单的项悬停延时展开子菜单，点子叶子回写并整菜单关闭。</summary>
    [Fact]
    public async Task MenuBar_Cascade_SubmenuOpens_LeafCloses()
    {
        LeafClicks = 0;
        var clock = new ManualFrameClock();
        var (engine, scheduler) = Mount(new MenuBarHost(), clock);
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "文件")));
        scheduler.RunFrame();
        Layout(root);

        var anchor = FindPopupAnchor(root);
        Assert.Single(anchor.ContentRoot!.Children);
        LayoutPopup(anchor.ContentRoot);
        FindText(anchor.ContentRoot, "导出方式");

        // 悬停父项：延时未到不展开，到期（200ms）子菜单出现在父项锚的配对内容根里。
        Send(processor, anchor.ContentRoot, PointerEventType.Move, CenterOf(FindText(anchor.ContentRoot, "导出方式")));
        scheduler.RunFrame();
        var subAnchor = FindPopupAnchor(anchor.ContentRoot);
        Assert.Empty(subAnchor.ContentRoot!.Children);

        for (var i = 0; i < 10; i++)
        {
            clock.Advance(50_000_000);
            scheduler.RunFrame();
            await Task.Delay(1);
        }

        Assert.Single(subAnchor.ContentRoot.Children);
        LayoutPopup(subAnchor.ContentRoot);
        FindText(subAnchor.ContentRoot, "导出为文本");

        // 点子叶子：回调触发，整条菜单（含顶栏下拉）关闭。
        Click(processor, subAnchor.ContentRoot, CenterOf(FindText(subAnchor.ContentRoot, "导出为文本")));
        scheduler.RunFrame();
        Assert.Equal(1, LeafClicks);
        Layout(root);
        Assert.Empty(anchor.ContentRoot!.Children);
    }

    /// <summary>锚点修饰器条件移除：声明层撤掉 PopupAnchor 描述符后，宿主不再持有锚节点、
    /// 内容根被硬拆除清空（此前描述符消失时协调器直接返回、内容根子层与会话双双成孤儿）。</summary>
    [Fact]
    public void ConditionalAnchor_Removed_ClearsContentRoot()
    {
        var (engine, scheduler) = Mount(new ConditionalAnchorHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var anchor = FindPopupAnchor(root);
        Assert.Single(anchor.ContentRoot!.Children);
        LayoutPopup(anchor.ContentRoot);
        FindText(anchor.ContentRoot, "浮层内容");

        ConditionalAnchorHost.Toggle!();
        scheduler.RunFrame();
        Layout(root);

        // 宿主不再持有锚修饰器，内容根被清空调（OnDetach 的 ForceTeardownContent 收口）。
        Assert.Null(FindText(root, "宿主").Parent!.Modifiers.Find<PopupAnchorModifierNode>());
        Assert.Empty(anchor.ContentRoot!.Children);
    }

    /// <summary>溢出菜单项撑满面板宽：面板 MinWidth 160 顶宽时，项行须横向填满视口槽宽
    /// （此前 FillCrossAxis=false 使项只裹文本宽、悬停胶囊只包半截——与 AutoSuggest 同根）。</summary>
    [Fact]
    public void CommandBar_OverflowItems_FillPanelWidth()
    {
        var (engine, scheduler) = Mount(new CommandBarOverflowHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);
        scheduler.RunFrame();
        Layout(root);
        scheduler.RunFrame();
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Node? overflowButton = null;
        void WalkButton(Node node)
        {
            if (Math.Abs(node.ArrangedSize.Width - 48) < 0.5 && Math.Abs(node.ArrangedSize.Height - 48) < 0.5 &&
                (overflowButton is null || node.Position.X > overflowButton.Position.X))
                overflowButton = node;
            foreach (var child in node.Children)
                WalkButton(child);
        }

        WalkButton(root);
        Assert.NotNull(overflowButton);
        Click(processor, root, CenterOf(overflowButton!));
        scheduler.RunFrame();
        Layout(root);

        var anchors = AllPopupAnchors(root);
        var openAnchors = anchors.Where(a => a.ContentRoot is { Children.Count: > 0 }).ToList();
        Assert.Single(openAnchors);
        var contentRoot = openAnchors[0].ContentRoot!;
        LayoutPopup(contentRoot);

        // decorated → 面板本体（边框/底色层）。
        var panel = contentRoot.Children[0].Children[0];
        Assert.Equal(160, panel.ArrangedSize.Width, 1);

        var rows = new List<Node>();
        void CollectRows(Node node)
        {
            if (node.Modifiers.Find<KeyActivateModifierNode>()?.Holder is ControlRenders.DropdownMenuItemSlot)
                rows.Add(node);
            foreach (var child in node.Children)
                CollectRows(child);
        }

        CollectRows(contentRoot);
        Assert.Equal(2, rows.Count);
        foreach (var row in rows)
            Assert.Equal(panel.ArrangedSize.Width, row.ArrangedSize.Width, 1);
    }

    /// <summary>动态溢出（§7.3 CommandBar）：窄宽下尾部主命令收敛进溢出菜单（次命令在前、溢出主命令在后）。</summary>
    [Fact]
    public void CommandBar_DynamicOverflow_Moves_Trailing_Primary()
    {
        var (engine, scheduler) = Mount(new CommandBarOverflowHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);
        scheduler.RunFrame();
        Layout(root);
        scheduler.RunFrame();
        Layout(root);

        FindText(root, "新建");
        FindText(root, "打开");
        Assert.Throws<InvalidOperationException>(() => FindText(root, "保存"));

        var processor = new PointerInputEventProcessor();
        // 找 48×48 且最靠右的节点（溢出钮）点其中心。
        Node? overflowButton = null;
        void WalkButton(Node node)
        {
            if (Math.Abs(node.ArrangedSize.Width - 48) < 0.5 && Math.Abs(node.ArrangedSize.Height - 48) < 0.5 &&
                (overflowButton is null || node.Position.X > overflowButton.Position.X))
                overflowButton = node;
            foreach (var child in node.Children)
                WalkButton(child);
        }

        WalkButton(root);
        Assert.NotNull(overflowButton);
        Click(processor, root, CenterOf(overflowButton!));
        scheduler.RunFrame();
        Layout(root);

        var anchors = AllPopupAnchors(root);
        var openAnchors = anchors.Where(a => a.ContentRoot is { Children.Count: > 0 }).ToList();
        Assert.Single(openAnchors);
        LayoutPopup(openAnchors[0].ContentRoot!);
        FindText(openAnchors[0].ContentRoot!, "次命令");
        FindText(openAnchors[0].ContentRoot!, "保存");
    }

    /// <summary>主命令状态效果（AppBarButton/AppBarToggleButton 模板）：悬停 Secondary 底、
    /// 按下 Tertiary 底、选中切换项 Accent 底；点击切换项按取反值回调并翻转选中底。</summary>
    [Fact]
    public void CommandBar_PrimaryItem_HoverPressAndCheckedStates()
    {
        LeafClicks = 0;
        ToggleValue = null;
        var (engine, scheduler) = Mount(new CommandBarToggleHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);
        var theme = ThemeAmbient.Current;
        var processor = new PointerInputEventProcessor();

        List<DrawOp> Ops()
        {
            var list = new DrawList();
            root.Draw(list, new DrawContext());
            return list.Ops.ToList();
        }

        bool HasFill(List<DrawOp> ops, Color color) =>
            ops.OfType<FillRoundedRectOp>().Any(op => op.Fill is SolidColor c && c.Color == color);

        var toggleCenter = CenterOf(FindText(root, "粗体"));

        // 未选中常态：无强调底、无悬停底。
        var ops = Ops();
        Assert.False(HasFill(ops, theme.AccentFillColorDefault));
        Assert.False(HasFill(ops, theme.SubtleFillColorSecondary));

        // 悬停：Secondary 底（点击效果反馈）。
        Send(processor, root, PointerEventType.Move, toggleCenter);
        ops = Ops();
        Assert.True(HasFill(ops, theme.SubtleFillColorSecondary),
            "悬停应有 Secondary 底；实际填充: " + string.Join(", ",
                ops.OfType<FillRoundedRectOp>().Select(op => op.Fill is SolidColor sc ? sc.Color.ToString() : op.Fill.GetType().Name)));

        // 按下：Tertiary 底。
        Send(processor, root, PointerEventType.Press, toggleCenter);
        ops = Ops();
        Assert.True(HasFill(ops, theme.SubtleFillColorTertiary), "按下应有 Tertiary 底");

        // 松手点击：OnCheckedChanged 取反回调，重渲染后选中（Accent 底）。
        Send(processor, root, PointerEventType.Release, toggleCenter);
        scheduler.RunFrame();
        Layout(root);
        Assert.Equal(true, ToggleValue);
        ops = Ops();
        Assert.True(HasFill(ops, theme.AccentFillColorDefault), "选中应有 Accent 底");

        // 再点一次：切回未选中，普通项点击仍直达 OnClick。
        Click(processor, root, CenterOf(FindText(root, "粗体")));
        scheduler.RunFrame();
        Layout(root);
        Assert.Equal(false, ToggleValue);

        Click(processor, root, CenterOf(FindText(root, "新建")));
        scheduler.RunFrame();
        Assert.Equal(1, LeafClicks);
    }

    static bool? ToggleValue;

    private sealed record CommandBarToggleHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (bold, setBold) = ctx.UseState(false);
            return new CommandBar(new[]
            {
                new CommandItem("粗体", IsChecked: bold, OnCheckedChanged: v =>
                {
                    ToggleValue = v;
                    setBold(v);
                }),
                new CommandItem("新建", OnClick: () => LeafClicks++),
            });
        }
    }

    private sealed record CommandBarOverflowHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var bar = new CommandBar(
                new[]
                {
                    new CommandItem("新建"),
                    new CommandItem("打开"),
                    new CommandItem("保存"),
                },
                new[] { new CommandItem("次命令") });
            return new Box {
                Modifier = Modifier.Empty.Then(new SizeElement(200, 48)),
                Children = new Element[] { bar }};
        }
    }

    [Fact]
    public void AutoSuggestBox_Filters_And_Chooses()
    {
        Chosen = null;
        var (engine, scheduler) = Mount(new AutoSuggestHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var input = Find<TextInputNode>(root);
        input.OnValueChange!("Ap");
        scheduler.RunFrame();
        Layout(root);

        var anchor = FindPopupAnchor(root);
        Assert.Single(anchor.ContentRoot!.Children);
        LayoutPopup(anchor.ContentRoot);
        FindText(anchor.ContentRoot, "Apple");
        Assert.Throws<InvalidOperationException>(() => FindText(anchor.ContentRoot, "Banana"));

        Click(new PointerInputEventProcessor(), anchor.ContentRoot, CenterOf(FindText(anchor.ContentRoot, "Apple")));
        scheduler.RunFrame();
        Assert.Equal("Apple", Chosen);
    }

    /// <summary>AutoSuggestBox 下拉宽度跟随输入框（WinUI AutoSuggestBox：弹层与文本框同宽）。
    /// 旧实现让菜单项按内容量测，短建议时下拉比输入框窄。</summary>
    [Fact]
    public void AutoSuggestBox_Dropdown_Matches_TextBox_Width()
    {
        Chosen = null;
        var (engine, scheduler) = Mount(new AutoSuggestHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var input = Find<TextInputNode>(root);
        input.OnValueChange!("Ap");
        scheduler.RunFrame();
        Layout(root);

        var anchor = FindPopupAnchor(root);
        Assert.Single(anchor.ContentRoot!.Children);
        var textBoxWidth = anchor.Host!.Size.Width;
        Assert.Equal(320, textBoxWidth, 0);

        LayoutPopup(anchor.ContentRoot);
        var decorated = anchor.ContentRoot.Children[0];
        var panelWidth = decorated.Children[0].Size.Width;
        Assert.Equal(textBoxWidth, panelWidth, 1);
    }

    /// <summary>WinUI AutoSuggestBox：建议容器宽恒等于控件宽（原生代码 put_Width(ActualWidth)），
    /// 长建议不得把下拉撑超文本框；列表高封顶 AutoSuggestListMaxHeight 374（+容器上下内边距 2+2）。</summary>
    [Fact]
    public void AutoSuggestBox_Dropdown_Width_Exact_And_Height_Capped()
    {
        Chosen = null;
        var (engine, scheduler) = Mount(new LongAutoSuggestHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var input = Find<TextInputNode>(root);
        input.OnValueChange!("Ap");
        scheduler.RunFrame();
        Layout(root);

        var anchor = FindPopupAnchor(root);
        Assert.Single(anchor.ContentRoot!.Children);
        var textBoxWidth = anchor.Host!.Size.Width;
        Assert.Equal(320, textBoxWidth, 0);

        LayoutPopup(anchor.ContentRoot);
        var decorated = anchor.ContentRoot.Children[0];
        var panelWidth = decorated.Children[0].Size.Width;
        Assert.Equal(textBoxWidth, panelWidth, 1);
        // 内容在面板宽内量测：滚动视口宽等于面板宽（长项不把内容列撑超面板宽、右内边距不被裁）。
        var scroll = decorated.Children[0].Children[0];
        Assert.Equal(textBoxWidth, scroll.Size.Width, 1);
        // 内容超高时面板内有覆盖式竖滚动条（全高、厚度宽，Auto 空时折叠）。
        var scrollbar = FindScrollbarNode(decorated.Children[0]);
        Assert.NotNull(scrollbar);
        Assert.Equal(12, scrollbar!.Size.Width, 1);
        Assert.Equal(decorated.Children[0].Size.Height, scrollbar.Size.Height, 1);
        var panelHeight = decorated.Children[0].Size.Height;
        Assert.True(panelHeight <= 378 + 1, $"panel height {panelHeight} exceeds AutoSuggestListMaxHeight cap 378");
    }

    /// <summary>展开拼接：WinUI AutoSuggestBox 展开时输入框底角与建议面板顶角同去圆角，
    /// 两者与面板边框拼成视觉整块（底边一条直线贯通）；关闭态恢复各自圆角。</summary>
    [Fact]
    public void AutoSuggestBox_Open_Squares_Joined_Corners()
    {
        Chosen = null;
        var (engine, scheduler) = Mount(new AutoSuggestHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var slotBefore = FindTextBoxSlot(root);
        Assert.False(slotBefore.SquareBottomCorners);

        var input = Find<TextInputNode>(root);
        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(input.Modifiers.Find<Focusable>()!));

        input.OnValueChange!("Ap");
        scheduler.RunFrame();
        Layout(root);

        var slotAfter = FindTextBoxSlot(root);
        Assert.True(slotAfter.SquareBottomCorners, "展开时输入框底角应去圆角与面板拼接");

        var anchor = FindPopupAnchor(root);
        Assert.Single(anchor.ContentRoot!.Children);
        LayoutPopup(anchor.ContentRoot);
        // 展开不夺焦：焦点仍在文本框（不落到首个建议项），继续输入不断流。
        Assert.True(input.Modifiers.Find<Focusable>()!.IsFocused);
        var panel = anchor.ContentRoot.Children[0].Children[0];

        var clip = panel.Modifiers.Find<Clip>();
        Assert.NotNull(clip);
        Assert.Equal(new CornerRadius(0, 0, 8, 8), clip!.Radius);
        var shadow = panel.Modifiers.Find<DropShadow>();
        Assert.NotNull(shadow);
        Assert.Equal(new CornerRadius(0, 0, 8, 8), shadow!.Radius);
        var background = panel.Modifiers.Find<Background>();
        Assert.NotNull(background);
        Assert.Equal(new CornerRadius(0, 0, 8, 8), background!.Radius);
        var border = panel.Modifiers.Find<Border>();
        Assert.NotNull(border);
        Assert.Equal(new CornerRadius(0, 0, 8, 8), border!.Radius);

        // 关闭后状态须复位（底角恢复圆角）。
        anchor.State.OnDismissRequest?.Invoke();
        scheduler.RunFrame();
        Layout(root);
        Assert.False(FindTextBoxSlot(root).SquareBottomCorners);
    }

    /// <summary>键盘导航：焦点在输入框且下拉展开时，Down 把焦点移入首个建议项、再 Down 下移，
    /// Up 上移、首项再 Up 回输入框（项不是 Tab 停靠，方向键直达）。</summary>
    [Fact]
    public void AutoSuggestBox_ArrowKeys_NavigateItems_AndBackToInput()
    {
        Chosen = null;
        var (engine, scheduler) = Mount(new AutoSuggestHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);
        { var dl = new DrawList(); root.Draw(dl, new DrawContext()); }

        var input = Find<TextInputNode>(root);
        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(input.Modifiers.Find<Focusable>()!));

        input.OnValueChange!("Ap");
        scheduler.RunFrame();
        Layout(root);

        var anchor = FindPopupAnchor(root);
        Assert.Single(anchor.ContentRoot!.Children);
        LayoutPopup(anchor.ContentRoot);
        var items = CollectFocusables(anchor.ContentRoot);
        Assert.Equal(2, items.Count);

        bool Press(Key key) => owner.DispatchKeyEvent(
            new KeyEvent(key, KeyEventType.KeyDown, KeyboardModifiers.None));

        Assert.True(Press(Key.Down));
        Assert.Same(items[0], owner.Focused);

        Assert.True(Press(Key.Down));
        Assert.Same(items[1], owner.Focused);

        Assert.True(Press(Key.Up));
        Assert.Same(items[0], owner.Focused);

        Assert.True(Press(Key.Up));
        Assert.Same(input.Modifiers.Find<Focusable>(), owner.Focused);
    }

    /// <summary>失焦隐藏：Tab 移出输入框与下拉（项非 Tab 停靠）时下拉关闭；
    /// 焦点在下拉内时（方向键导航后）不关。</summary>
    [Fact]
    public void AutoSuggestBox_TabAway_HidesDropdown()
    {
        Chosen = null;
        var (engine, scheduler) = Mount(new TabAwayHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);
        { var dl = new DrawList(); root.Draw(dl, new DrawContext()); }

        var input = Find<TextInputNode>(root);
        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(input.Modifiers.Find<Focusable>()!));

        input.OnValueChange!("Ap");
        scheduler.RunFrame();
        Layout(root);

        var anchor = FindPopupAnchor(root);
        Assert.Single(anchor.ContentRoot!.Children);

        // Tab：焦点离开两者（项不是停靠点）→ 下拉关闭。
        Assert.True(owner.DispatchKeyEvent(
            new KeyEvent(Key.Tab, KeyEventType.KeyDown, KeyboardModifiers.None)));
        scheduler.RunFrame();
        Layout(root);
        Assert.Empty(anchor.ContentRoot!.Children);
    }

    static List<Focusable> CollectFocusables(Node root)
    {
        var result = new List<Focusable>();

        void Walk(Node n)
        {
            if (n is not ScrollNode && n.Modifiers.Find<Focusable>() is { } f)
                result.Add(f);

            foreach (var c in n.Children)
                Walk(c);
        }

        Walk(root);
        return result;
    }

    static Node? FindScrollbarNode(Node node)
    {
        if (node.Modifiers.Find<CustomDrawModifierNode>()?.Holder?.GetType().Name == "ScrollbarState")
            return node;

        foreach (var child in node.Children)
        {
            if (FindScrollbarNode(child) is { } found)
                return found;
        }

        return null;
    }

    static ControlRenders.TextBoxSlot FindTextBoxSlot(Node node)
    {
        if (node.Modifiers.Find<CustomDrawModifierNode>()?.Holder is ControlRenders.TextBoxSlot slot)
            return slot;

        foreach (var child in node.Children)
        {
            try { return FindTextBoxSlot(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("未找到 TextBoxSlot。");
    }

    [Fact]
    public void TabView_Switch_Close_Add()
    {
        Selected = -1;
        var (engine, scheduler) = Mount(new TabViewHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "乙页签")));
        scheduler.RunFrame();
        Layout(root);
        Assert.Equal(1, Selected);
        FindText(root, "乙页内容");

        Click(processor, root, CenterOf(FindText(root, "✕")));
        scheduler.RunFrame();
        Assert.Equal(1, Selected); // 关闭首签不改变已记录的选中（回调由宿主决定索引迁移）

        Click(processor, root, CenterOf(FindText(root, "+")));
        scheduler.RunFrame();
        Assert.True(TabViewHost.Adds >= 1);
    }

    [Fact]
    public async Task Snackbar_AutoDismisses()
    {
        Closed = false;
        var clock = new ManualFrameClock();
        var (engine, scheduler) = Mount(new SnackbarHost(), clock);
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);
        FindText(root, "已保存");

        for (var i = 0; i < 40 && !Closed; i++)
        {
            clock.Advance(50_000_000);
            scheduler.RunFrame();
            await Task.Delay(1);
        }

        Assert.True(Closed, "snackbar should auto-dismiss after duration");
    }

    [Fact]
    public void CalendarView_Clicks_Day()
    {
        PickedDate = null;
        var (engine, scheduler) = Mount(new CalendarViewHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var grid = Find<CalendarGridNode>(root);
        var cell = (CalendarGridNode.CalendarDayCellNode)grid.Children[10];
        Click(new PointerInputEventProcessor(), root, CenterOf(cell));
        scheduler.RunFrame();
        Assert.Equal(cell.Date, PickedDate);
    }

    static DateOnly? PickedDate;

    [Fact]
    public void NavigationView_Selects_And_Toggles_Pane()
    {
        Selected = -1;
        SelectedTag = null;
        var (engine, scheduler) = Mount(new NavigationHost());
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);
        FindText(root, "第一页内容");

        var processor = new PointerInputEventProcessor();
        Click(processor, root, CenterOf(FindText(root, "第二")));
        scheduler.RunFrame();
        Layout(root);
        Assert.Equal("b", SelectedTag);
        FindText(root, "第二页内容");

        Click(processor, root, CenterOf(Find<VectorImageNode>(root)));
        scheduler.RunFrame();
        Layout(root);
        Assert.False(NavigationHost.PaneValues[^1]);
        // Expanded 关窗格后窗格项整体离树。
        Assert.Throws<InvalidOperationException>(() => FindText(root, "第二"));
    }

    private sealed record ContentDialogHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(false);
            return new ContentDialog(
                IsOpen: open,
                Title: "确认",
                Content: new Text { Value = "内容" },
                PrimaryText: "确定",
                OnPrimaryClick: () => Clicks++,
                OnCloseRequest: () =>
                {
                    Closed = true;
                    setOpen(false);
                },
                AnchorContent: new Button(ButtonVariant.Outlined, () => setOpen(true), true, false, new Element[] { new Text { Value = "打开对话框" } }));
        }
    }

    private sealed record TeachingTipHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(false);
            var anchor = new Button(ButtonVariant.Outlined, () => setOpen(!open), true, false, new Element[] { new Text { Value = "锚点" } });
            return new TeachingTip(anchor, "标题", "副标题", new Text { Value = "教学内容" },
                IsOpen: open, OnCloseRequest: () => setOpen(false));
        }
    }

    private sealed record ListHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (sel, setSel) = ctx.UseState(0);
            return new Column {
                Spacing = 16,
                Children = new Element[]
                {
                    new ListView(new Element[]
                    {
                        new Text { Value = "行甲" },
                        new Text { Value = "行乙" },
                        new Text { Value = "行丙" },
                    }, sel, i =>
                    {
                        Selected = i;
                        setSel(i);
                    }).Size(300, 140),
                    new ListBox(new Element[]
                    {
                        new Text { Value = "盒甲" },
                        new Text { Value = "盒乙" },
                    }, sel, i =>
                    {
                        Selected = i;
                        setSel(i);
                    }).Size(300, 100),
                }};
        }
    }

    private sealed record TreeHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new TreeView(new[]
            {
                new TreeItem("根节点", new[]
                {
                    new TreeItem("子项"),
                    new TreeItem("子项二"),
                }),
                new TreeItem("另一根"),
            }, item => PickedHeader = item.Header);
    }

    private sealed record MenuBarHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new MenuBar(new[]
            {
                new MenuBarItem("文件", new[]
                {
                    new MenuLeaf("打开", () => LeafClicks++),
                    new MenuLeaf("导出方式", Submenu: new[]
                    {
                        new MenuLeaf("导出为文本", () => LeafClicks++),
                        new MenuLeaf("导出为 JSON"),
                    }),
                    new MenuLeaf("退出"),
                }),
                new MenuBarItem("编辑", new[] { new MenuLeaf("复制") }),
            });
    }

    /// <summary>条件锚宿主：Render 按开关挂/撤 PopupAnchor 描述符（IsOpen 恒真，撤修饰器即移除锚）。</summary>
    private sealed record ConditionalAnchorHost : Element, IComposableElement, IHasDelegatesElement
    {
        public static Action? Toggle;

        public override Element? Render(RenderContext ctx)
        {
            var (show, setShow) = ctx.UseState(true);
            Toggle = () => setShow(false);
            var box = new Box {
                Modifier = Modifier.Empty.Then(new SizeElement(80, 32)),
                Children = new Element[] { new Text { Value = "宿主" } } };
            return show
                ? box with
                {
                    Modifier = box.Modifier.Then(new PopupAnchorElement
                    {
                        Content = new Text { Value = "浮层内容" },
                        IsOpen = true,
                    }),
                }
                : box;
        }
    }

    private sealed record AutoSuggestHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (query, setQuery) = ctx.UseState("");
            return new AutoSuggestBox(query, v => setQuery(v),
                new[] { "Apple", "Banana", "Apricot" },
                OnSuggestionChosen: s => Chosen = s,
                Placeholder: "搜索");
        }
    }

    /// <summary>TabAway 测试宿主：建议框后跟一个普通按钮（Tab 的落点）。</summary>
    private sealed record TabAwayHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (query, setQuery) = ctx.UseState("");
            return new Column {
                Children = new Element[]
                {
                    new AutoSuggestBox(query, v => setQuery(v),
                        new[] { "Apple", "Banana", "Apricot" },
                        OnSuggestionChosen: s => Chosen = s,
                        Placeholder: "搜索"),
                    new Button(ButtonVariant.Filled, () => { }, true, false, new Element[] { new Text { Value = "后继按钮" } }),
                }};
        }
    }

    private sealed record LongAutoSuggestHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (query, setQuery) = ctx.UseState("");
            var suggestions = new List<string> { "Ap" + new string('x', 50) };
            for (var i = 0; i < 30; i++)
                suggestions.Add("Ap" + i);
            return new AutoSuggestBox(query, v => setQuery(v),
                suggestions,
                OnSuggestionChosen: s => Chosen = s,
                Placeholder: "搜索");
        }
    }

    private sealed record TabViewHost : Element, IComposableElement, IHasDelegatesElement
    {
        public static int Adds;

        public override Element? Render(RenderContext ctx)
        {
            var (sel, setSel) = ctx.UseState(0);
            return new TabView(new[]
            {
                new TabData("甲页签", new Text { Value = "甲页内容" }),
                new TabData("乙页签", new Text { Value = "乙页内容" }),
            }, sel, i =>
            {
                Selected = i;
                setSel(i);
            }, OnAddTab: () => Adds++, OnCloseTab: _ => { });
        }
    }

    private sealed record SnackbarHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(true);
            return new Snackbar("已保存", open, OnDismissRequest: () =>
            {
                Closed = true;
                setOpen(false);
            }, DurationMillis: 1000);
        }
    }

    private sealed record CalendarViewHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new CalendarView(DateOnly.FromDateTime(DateTime.Today), d => PickedDate = d);
    }

    private sealed record NavigationHost : Element, IComposableElement, IHasDelegatesElement
    {
        public static readonly List<bool> PaneValues = new();
        public override Element? Render(RenderContext ctx)
        {
            var (sel, setSel) = ctx.UseState("a");
            var (paneOpen, setPaneOpen) = ctx.UseState(true);
            var items = new[]
            {
                new NavigationItem("第一", Tag: "a", Content: new Text { Value = "第一页内容" }),
                new NavigationItem("第二", Tag: "b", Content: new Text { Value = "第二页内容" }),
            };
            Element content = sel == "b" ? items[1].Content! : items[0].Content!;
            return new NavigationView(items, content,
                SelectedTag: sel,
                OnSelectionChanged: tag =>
                {
                    SelectedTag = tag;
                    if (tag is not null)
                        setSel(tag);
                },
                IsPaneOpen: paneOpen, OnPaneOpenChanged: v =>
                {
                    PaneValues.Add(v);
                    setPaneOpen(v);
                },
                PaneDisplayMode: NavigationViewPaneDisplayMode.Left);
        }
    }
}
