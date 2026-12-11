using System;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>下拉框契约：展开选中项居中对齐、点选回写索引并关闭、锚点再点关闭、可编辑形态点选回写文本。</summary>
public sealed class ComboBoxTests
{
    [Fact]
    public void Expand_Centers_Selected_Item_On_Anchor_Center()
    {
        Selected = null;
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new Host(initial: 1, padded: true), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        // 点选择头展开（上方 100 内边距使锚点中心在 y=116）。
        Click(processor, root, new Point(100, 116));
        scheduler.RunFrame();
        Layout(root);

        var popup = FindPopupAnchor(root);
        var contentRoot = popup.ContentRoot!;
        Assert.Single(contentRoot.Children);
        // 阴影空间归内容：最外层 Padding。
        Assert.Equal(PopupShadow.Insets, (contentRoot.Children[0].MeasurePolicy as Padding)?.Insets);
        LayoutPopup(contentRoot);
        var panel = contentRoot.Children[0];
        // 内容结构：装饰 Padding 层（本层，SplitOpen 裁剪窗挂这里）→ 阴影层 → 面板本体。
        var shadowWrapper = panel.Children[0];
        var split = FindSplitState(panel);
        Assert.NotNull(split);
        Assert.Equal(0.5, split.PivotFractionY, 3);
        // 阴影为独立内层 element（通用 DropShadow modifier）：挂在阴影层上，延时淡入过渡在最外层。
        Assert.NotNull(shadowWrapper.Modifiers.Find<DropShadow>());
        // 选中项（第二项）中心压住锚点中心 116：统一摆放计算面板顶 = 116 − (上内边距 4 + 36 + 18) = 58。
        var rect = popup.ComputePlacement(
            popup.ResolveAnchorBounds(), new Rect(0, 0, 500, 500), panel.MeasuredSize,
            PopupNode.ItemHeightsOf(panel), 0, popup.PlacementItemCenterY);
        Assert.Equal(58, rect.Y);
        var items = Find<ScrollNode>(contentRoot).Children[0].Children;
        // 弹窗树内：装饰上边距 2 + 上内边距 4 + 首项 36 = 第二项顶 42。
        Assert.Equal(42, items[1].Position.Y);
    }

    [Fact]
    public async Task Click_Item_Selects_And_Closes()
    {
        Selected = null;
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new Host(initial: 0), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        Click(processor, root, new Point(100, 16));
        scheduler.RunFrame();
        Layout(root);

        // 第二项在弹窗树内按实际位置点击（选中项 0 居中，面板顶在宿主系钳 0）。
        var contentRoot = FindPopupAnchor(root).ContentRoot!;
        LayoutPopup(contentRoot);
        var items = Find<ScrollNode>(contentRoot).Children[0].Children;
        Click(processor, contentRoot, CenterOf(items[1]));
        scheduler.RunFrame();

        Assert.Equal(1, Selected);
        // SplitClose 离场保留 167ms：推进时钟后才真正摘除。
        await AdvancePastExit(clock, scheduler);
        Assert.Empty(contentRoot.Children);
        Assert.Equal("乙", Find<ExposedDropdownAnchorNode>(root).Text);
    }

    [Fact]
    public async Task Click_Anchor_Again_Closes()
    {
        Selected = null;
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new Host(initial: 0), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        Click(processor, root, new Point(100, 16));
        scheduler.RunFrame();
        Layout(root);
        var contentRoot = FindPopupAnchor(root).ContentRoot!;
        Assert.Single(contentRoot.Children);

        Click(processor, root, new Point(100, 16));
        scheduler.RunFrame();

        await AdvancePastExit(clock, scheduler);
        Assert.Empty(contentRoot.Children);
    }

    /// <summary>推进手动帧钟越过离场保留时长（167ms），期间反复跑调度帧让协调器摘除离场节点。</summary>
    static async Task AdvancePastExit(ManualFrameClock clock, ManualRecomposerScheduler scheduler)
    {
        for (var i = 0; i < 10; i++)
        {
            clock.Advance(50_000_000);
            scheduler.RunFrame();
            await Task.Delay(1);
        }
    }

    [Fact]
    public void Editable_Click_Option_Selects_Index_And_Text()
    {
        Selected = null;
        TypedText = null;
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new EditableHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        // 点选择头右侧箭头区展开（文本为空、不过滤）。
        Click(processor, root, new Point(180, 16));
        scheduler.RunFrame();
        Layout(root);

        var popup = FindPopupAnchor(root);
        var contentRoot = popup.ContentRoot!;
        Assert.Single(contentRoot.Children);
        LayoutPopup(contentRoot);

        // 贴边下落在宿主系（面板顶 = 选择头下沿 32）：统一摆放计算断言 + 弹窗树内按实际位置点第二项。
        var rect = popup.ComputePlacement(
            popup.ResolveAnchorBounds(), new Rect(0, 0, 500, 500), contentRoot.Children[0].MeasuredSize, null);
        Assert.Equal(32, rect.Y);
        var items = Find<ScrollNode>(contentRoot).Children[0].Children;
        Click(processor, contentRoot, CenterOf(items[1]));
        scheduler.RunFrame();

        Assert.Equal(1, Selected);
        Assert.Equal("乙", TypedText);
        Assert.Empty(contentRoot.Children);
    }

    [Fact]
    public void LongList_Panel_Caps_Height_And_Scrolls_Selected_To_Center()
    {
        Selected = null;
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new LongHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        // 锚点在 y=100、高 32（上方内边距），中心 116。
        Click(processor, root, new Point(100, 116));
        scheduler.RunFrame();
        Layout(root);

        var popup = FindPopupAnchor(root);
        var contentRoot = popup.ContentRoot!;
        // 打开沿居中滚在内容根量测尾完成（置偏移后须再量一遍生效）。
        LayoutPopup(contentRoot);
        LayoutPopup(contentRoot);

        var panel = contentRoot.Children[0];
        // 可见 4 项 × 项高 36；面板宽对齐选择头（200），不按内容缩；量测尺寸含装饰边距空间（10+10 / 2+18）。
        Assert.Equal(164, panel.MeasuredSize.Height);
        Assert.Equal(220, panel.MeasuredSize.Width);

        var scroll = Find<ScrollNode>(contentRoot);
        // 选中项（第 7 项）滚到视口中央：偏移 = 上内边距 4 + 6×36 + 18 − 72 = 166。
        Assert.Equal(166, scroll.State.Offset);

        var items = scroll.Children[0].Children;
        Assert.Equal(10, items.Count);
        // 宿主系面板顶 = 116 − 72 = 44（统一摆放计算断言；选中项中心压锚中心）。
        var rect = popup.ComputePlacement(
            popup.ResolveAnchorBounds(), new Rect(0, 0, 500, 500), panel.MeasuredSize,
            PopupNode.ItemHeightsOf(panel), 0, popup.PlacementItemCenterY);
        Assert.Equal(44, rect.Y);
        // 弹窗树内选中项顶 = 装饰上边距 2 + 内边距 4 + 216 − 偏移 166 = 56。
        Assert.Equal(56, items[6].Position.Y);

        // 用户在面板内滚动后：面板位置冻结（摆放偏移只在打开沿定），不随偏移漂移。
        scroll.State.ScrollTo(0f);
        LayoutPopup(contentRoot);
        var rectAfterScroll = popup.ComputePlacement(
            popup.ResolveAnchorBounds(), new Rect(0, 0, 500, 500), panel.MeasuredSize,
            PopupNode.ItemHeightsOf(panel), 0, popup.PlacementItemCenterY);
        Assert.Equal(44, rectAfterScroll.Y);
        Assert.Equal(222, items[6].Position.Y);
    }

    [Fact]
    public async Task Reopen_After_Dismiss_Recenters_Selected_Item()
    {
        Selected = null;
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new LongHost(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        Click(processor, root, new Point(100, 116));
        scheduler.RunFrame();
        Layout(root);
        var contentRoot0 = FindPopupAnchor(root).ContentRoot!;
        LayoutPopup(contentRoot0);
        LayoutPopup(contentRoot0);
        var scroll = Find<ScrollNode>(contentRoot0);
        Assert.Equal(166, scroll.State.Offset);

        // 手动滚走 + 外点关闭（不选中）：呈现器轻Dismiss 等价于 RequestDismiss（Core 外点路径见 Core.Tests）。
        scroll.State.ScrollTo(0f);
        LayoutPopup(contentRoot0);
        contentRoot0.RequestDismiss();
        scheduler.RunFrame();
        await AdvancePastExit(clock, scheduler);
        Assert.Empty(contentRoot0.Children);
        // 不做关闭空量测：平台侧关窗时空量测不会发生，居中武装只能挂展开沿（回归防线）。

        // 再次展开：打开沿须重新居中到选中项（166），不保留上次手动滚动位置。
        Click(processor, root, new Point(100, 116));
        scheduler.RunFrame();
        Layout(root);
        LayoutPopup(contentRoot0);
        LayoutPopup(contentRoot0);
        Assert.Equal(166, scroll.State.Offset);
    }

    [Fact]
    public void Reopen_During_Exit_Revives_Panel_And_Recenters()
    {
        Selected = null;
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new LongHost(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        Click(processor, root, new Point(100, 116));
        scheduler.RunFrame();
        Layout(root);
        var contentRoot = FindPopupAnchor(root).ContentRoot!;
        LayoutPopup(contentRoot);
        LayoutPopup(contentRoot);

        var scroll = Find<ScrollNode>(contentRoot);
        Assert.Equal(166, scroll.State.Offset);
        var panel = contentRoot.Children[0];

        // 滚走后请求关闭：面板进入离场保留（时钟未推进）。
        scroll.State.ScrollTo(0f);
        LayoutPopup(contentRoot);
        contentRoot.RequestDismiss();
        scheduler.RunFrame();
        Assert.Single(contentRoot.Children);
        Assert.True(panel.Exiting);

        // 退场播完前再次展开：同一节点复活（不新旧并存）、取消退场，且展开沿武装重新居中。
        Click(processor, root, new Point(100, 116));
        scheduler.RunFrame();
        Assert.Same(panel, Assert.Single(contentRoot.Children));
        Assert.False(panel.Exiting);
        LayoutPopup(contentRoot);
        LayoutPopup(contentRoot);
        Assert.Equal(166, scroll.State.Offset);
    }

    /// <summary>首次打开：呈现器先以屏幕界强制量测、窗口再以自身尺寸量测+排列，项宽必须顶满面板内宽（200）。</summary>
    [Fact]
    public void FirstOpen_Items_Fill_Panel_Width_After_TwoPhase_Measure()
    {
        Selected = null;
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new Host(initial: 1, padded: true), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        Click(processor, root, new Point(100, 116));
        scheduler.RunFrame();
        Layout(root);

        var contentRoot = FindPopupAnchor(root).ContentRoot!;
        // 呈现器开窗前强制量测（屏幕界），再模拟窗口以量测结果尺寸量测+排列。
        contentRoot.Measure(Constraints.Loose(1920, 1080), new MeasureContext());
        contentRoot.Measure(Constraints.Loose(240, 600), new MeasureContext());
        contentRoot.Place(Point.Zero, new PlacementContext());

        var items = Find<ScrollNode>(contentRoot).Children[0].Children;
        Assert.Equal(200, items[1].Size.Width);
        Assert.Equal(200, items[1].Children[0].Size.Width);
    }

    [Fact]
    public void Closed_TypeAhead_Selects_Next_Prefix_Match_Without_Opening()
    {
        Selected = null;
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new Host(initial: 0), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var anchor = Find<ExposedDropdownAnchorNode>(root);
        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(anchor.Modifiers.Find<Focusable>()!));

        // 关闭态打字 '乙'：选中下一同首字项（乙），不展开。
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Unknown, KeyEventType.KeyDown, text: "乙")));
        scheduler.RunFrame();

        Assert.Equal(1, Selected);
        Assert.Equal("乙", anchor.Text);
        Assert.Empty(FindPopupAnchor(root).ContentRoot!.Children);
    }

    static SplitClipState? FindSplitState(Node panel)
    {
        foreach (var node in panel.Modifiers.FindAll<CustomDrawModifierNode>())
        {
            if (node.Holder is SplitClipState split)
                return split;
        }

        return null;
    }

    [Fact]
    public async Task Click_After_Manual_Scroll_Does_Not_Resnap_Before_Close()
    {
        Selected = null;
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new LongHost(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        Click(processor, root, new Point(100, 116));
        scheduler.RunFrame();
        Layout(root);

        var popup = FindPopupAnchor(root);
        var contentRoot = popup.ContentRoot!;
        LayoutPopup(contentRoot);
        LayoutPopup(contentRoot);

        var scroll = Find<ScrollNode>(contentRoot);
        Assert.Equal(166, scroll.State.Offset);

        // 用户手动滚一点（宿主系面板顶冻结在 44）：偏移 50。
        scroll.State.ScrollTo(50f);
        LayoutPopup(contentRoot);

        // 点击视口内第 4 项（index 4，按弹窗树实际位置）选中它并关闭。
        var items = scroll.Children[0].Children;
        Click(processor, contentRoot, CenterOf(items[4]));
        scheduler.RunFrame();

        Assert.Equal(4, Selected);
        // 关闭收拢期间不得因选中变化重滚到居中（会先瞬移再收缩），面板位置也不得随新选中重算（冻结对）：
        // 先量测内容根让离场量测真正跑过（居中滚在此发生），再断言偏移仍为用户滚动的 50、摆放顶仍为 44。
        LayoutPopup(contentRoot);
        Assert.Equal(50, scroll.State.Offset);
        var panel = contentRoot.Children[0];
        var rect = popup.ComputePlacement(
            popup.ResolveAnchorBounds(), new Rect(0, 0, 500, 500), panel.MeasuredSize,
            PopupNode.ItemHeightsOf(panel), 0, popup.PlacementItemCenterY);
        Assert.Equal(44, rect.Y);

        await AdvancePastExit(clock, scheduler);
        Assert.Empty(contentRoot.Children);
    }

    static void Layout(Node root)
    {
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    static void LayoutPopup(Node contentRoot)
    {
        contentRoot.Measure(Constraints.Loose(500, 500), new MeasureContext());
        contentRoot.Place(Point.Zero, new PlacementContext());
    }

    static Point CenterOf(Node node) =>
        new(node.Position.X + node.Size.Width / 2, node.Position.Y + node.Size.Height / 2);

    static void Click(PointerInputEventProcessor processor, Node root, Point position)
    {
        Send(processor, root, PointerEventType.Press, position);
        Send(processor, root, PointerEventType.Release, position);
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


    static PopupAnchorModifierNode FindPopupAnchor(Node node)
    {
        if (node.Modifiers.Find<PopupAnchorModifierNode>() is { } found)
            return found;

        foreach (var child in node.Children)
        {
            try { return FindPopupAnchor(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("未找到 PopupAnchorModifierNode。");
    }

    private static T Find<T>(Node node) where T : Node
    {
        if (node is T match)
            return match;

        foreach (var child in node.Children)
        {
            try
            {
                return Find<T>(child);
            }
            catch (InvalidOperationException)
            {
            }
        }

        throw new InvalidOperationException($"未找到 {typeof(T).Name}。");
    }

    private static int? Selected;
    private static string? TypedText;

    private sealed class Host(int initial, bool padded = false) : Component
    {
        public override Element Render()
        {
            var (selected, setSelected) = UseState(initial);
            Element combo = ComboBox(
                new[] { "甲", "乙", "丙" }, selected,
                index =>
                {
                    Selected = index;
                    setSelected(index);
                });

            return padded
                ? new ContainerElement
                {
                    Layout = LayoutKind.Box,
                    Modifier = new PaddingElement(new Thickness(0, 100, 0, 0)),
                    Children = new[] { combo },
                }
                : combo;
        }
    }

    private sealed class LongHost : Component
    {
        public override Element Render()
        {
            var (selected, setSelected) = UseState(6);
            Element combo = ComboBox(
                new[] { "甲", "乙", "丙", "丁", "戊", "己", "庚", "辛", "壬", "癸" }, selected,
                index =>
                {
                    Selected = index;
                    setSelected(index);
                },
                maxVisibleItems: 4);

            return new ContainerElement
            {
                Layout = LayoutKind.Box,
                Modifier = new PaddingElement(new Thickness(0, 100, 0, 0)),
                Children = new[] { combo },
            };
        }
    }

    private sealed class EditableHost : Component
    {
        public override Element Render()
        {
            var (selected, setSelected) = UseState(-1);
            var (text, setText) = UseState(string.Empty);

            return ComboBox(
                new[] { "甲", "乙", "丙" }, selected,
                index =>
                {
                    Selected = index;
                    setSelected(index);
                },
                isEditable: true,
                text: text,
                onTextChange: value =>
                {
                    TypedText = value;
                    setText(value);
                });
        }
    }
}
