using System;
using System.Linq;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;
using Reactor.Declarative.Controls;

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
        Assert.Equal(ThemeShadow.MediumExtent, contentRoot.Children[0].Modifiers.Find<PaddingModifierNode>()?.Insets);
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
        var lazyExpand = Find<LazyListNode>(contentRoot);
        var rect = popup.ComputePlacement(
            popup.ResolveAnchorBounds(), new Rect(0, 0, 500, 500), panel.MeasuredSize,
            PopupNode.ItemHeightsOf(panel), 0, PopupNode.FrozenCenterYFor(lazyExpand, 1));
        Assert.Equal(58, rect.Y);
        var items = lazyExpand.MaterializedItems;
        // 弹窗树内：装饰上边距（ThemeShadow.MediumExtent.Top）+ 上内边距 4 + 首项 36 = 第二项顶。
        Assert.Equal(ThemeShadow.MediumExtent.Top + 40, items[1].Position.Y, 3);
    }

    /// <summary>选中最后一项（未截顶）：冻结中心 = 上内边距 4 + 前两项 72 + 半项 18 = 94，
    /// 面板顶 = 锚中心 116 − 94 = 22（最后一项中心压住锚中心）。</summary>
    [Fact]
    public void Expand_LastItemSelected_Centers_On_Anchor()
    {
        Selected = null;
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new Host(initial: 2, padded: true), new FixedTextShaper(), scheduler: scheduler);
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

        var lazy = Find<LazyListNode>(contentRoot);
        var panel = contentRoot.Children[0];
        var frozen = PopupNode.FrozenCenterYFor(lazy, 2);
        Assert.Equal(94, frozen);
        var rect = popup.ComputePlacement(
            popup.ResolveAnchorBounds(), new Rect(0, 0, 500, 500), panel.MeasuredSize,
            PopupNode.ItemHeightsOf(panel), 0, frozen);
        Assert.Equal(22, rect.Y);
        // 弹窗树内最后一项顶 = 装饰上边距 + 内边距 4 + 前两项 72。
        Assert.Equal(ThemeShadow.MediumExtent.Top + 76, lazy.MaterializedItemAt(2)!.Position.Y, 3);
    }

    /// <summary>选中最后一项（面板截顶 MaxVisibleItems=4）：居中滚偏移被总量钳在 224
    /// （总量 360 − 视口 136，面板 144 含列内边距 8），冻结中心 = 4 + 9×36 + 18 − 224 = 122；
    /// 原生弹窗按屏幕工作区界摆放时面板顶 = 116 − 122 = −6（可高出客户区顶，最后一项中心仍压锚中心）。</summary>
    [Fact]
    public void Expand_LastItemSelected_CappedPanel_Centers_On_Anchor()
    {
        Selected = null;
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new LastLongHost(), new FixedTextShaper(), scheduler: scheduler);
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

        var lazy = Find<LazyListNode>(contentRoot);
        Assert.Equal(224, lazy.State.Offset);
        var panel = contentRoot.Children[0];
        var frozen = PopupNode.FrozenCenterYFor(lazy, 9);
        Assert.Equal(122, frozen);
        // 工作区界（宿主坐标，原点在工作区左上之上）：面板顶 −6，不被客户区顶钳回。
        var rect = popup.ComputePlacement(
            popup.ResolveAnchorBounds(), new Rect(0, -100, 500, 600), panel.MeasuredSize,
            PopupNode.ItemHeightsOf(panel), 0, frozen);
        Assert.Equal(-6, rect.Y);
        // 弹窗树内末项顶 = 装饰上边距 + 内边距 4 + 9×36 − 偏移 224。
        Assert.Equal(ThemeShadow.MediumExtent.Top + 104, lazy.MaterializedItemAt(9)!.Position.Y, 3);
    }

    /// <summary>
    /// 假呈现器时序集成（M75）：开窗延后到 Pump、居中摆放与真实呈现器同口径
    ///（面板顶 58、窗口原点回退装饰上边距 2 → 56）、外点关闭先翻声明态、
    /// 退场保留期间不真关、退场播完才真正关闭。
    /// </summary>
    [Fact]
    public async Task FakePresenter_Open_Centers_Then_OutsideDismiss_Closes_After_Exit()
    {
        Selected = null;
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new Host(initial: 1, padded: true), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        Click(processor, root, new Point(100, 116));
        scheduler.RunFrame();
        Layout(root);

        var popup = FindPopupAnchor(root);
        var contentRoot = popup.ContentRoot!;
        Assert.Single(contentRoot.Children);
        LayoutPopup(contentRoot);

        var fake = new FakePopupPresenter();
        fake.SyncPopup(popup);
        Assert.False(fake.IsOpenFor(popup));

        fake.Pump();
        Assert.True(fake.IsOpenFor(popup));
        // 摆放矩形为面板口径：面板顶 58 回退装饰上边距（ThemeShadow.MediumExtent.Top）。
        Assert.Equal(58 - ThemeShadow.MediumExtent.Top, fake.PlacementRectFor(popup)!.Value.Y, 3);

        // 外点：只翻声明态，SplitClose 离场保留期间真实关闭须等退场播完。
        Assert.True(fake.RequestDismissFromOutside());
        scheduler.RunFrame();
        fake.SyncPopup(popup);
        fake.Pump();
        Assert.True(fake.IsOpenFor(popup));
        Assert.Single(contentRoot.Children);

        await AdvancePastExit(clock, scheduler);
        Assert.Empty(contentRoot.Children);

        fake.SyncPopup(popup);
        fake.Pump();
        Assert.False(fake.IsOpenFor(popup));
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
        var items = Find<LazyListNode>(contentRoot).MaterializedItems;
        Click(processor, contentRoot, CenterOf(items[1]));
        scheduler.RunFrame();

        Assert.Equal(1, Selected);
        // SplitClose 离场保留 167ms：推进时钟后才真正摘除。
        await AdvancePastExit(clock, scheduler);
        Assert.Empty(contentRoot.Children);
        Assert.Equal("乙", HeaderText(root));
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
        var items = Find<LazyListNode>(contentRoot).MaterializedItems;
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
        // 可见 4 项 × 项高 36；面板宽对齐选择头（200），不按内容缩；量测尺寸含装饰边距空间（ThemeShadow.MediumExtent）。
        Assert.Equal(144 + ThemeShadow.MediumExtent.Vertical, panel.MeasuredSize.Height, 3);
        Assert.Equal(200 + ThemeShadow.MediumExtent.Horizontal, panel.MeasuredSize.Width, 3);

        var lazy = Find<LazyListNode>(contentRoot);
        // 选中项（第 7 项）滚到视口中央：偏移 = 上内边距 4 + 6×36 + 18 − 72 = 166。
        Assert.Equal(166, lazy.State.Offset);

        // 10 项全在窗口内（可见 4 + BeyondBounds 4×2 + 缓存预取）属合法全量物化；
        // 大列表的窗口化由 Virtualized_LargeList 测试覆盖。
        Assert.Equal(10, lazy.State.LastItemCount);
        // 宿主系面板顶 = 116 − 72 = 44（统一摆放计算断言；选中项中心压锚中心）。
        var frozen = PopupNode.FrozenCenterYFor(lazy, 6);
        var rect = popup.ComputePlacement(
            popup.ResolveAnchorBounds(), new Rect(0, 0, 500, 500), panel.MeasuredSize,
            PopupNode.ItemHeightsOf(panel), 0, frozen);
        Assert.Equal(44, rect.Y);
        // 弹窗树内选中项顶 = 装饰上边距（ThemeShadow.MediumExtent.Top）+ 内边距 4 + 216 − 偏移 166。
        Assert.Equal(ThemeShadow.MediumExtent.Top + 54, lazy.MaterializedItemAt(6)!.Position.Y, 3);

        // 用户在面板内滚动后：面板位置冻结（摆放偏移只在打开沿定），不随偏移漂移。
        lazy.State.ScrollTo(0f);
        LayoutPopup(contentRoot);
        var rectAfterScroll = popup.ComputePlacement(
            popup.ResolveAnchorBounds(), new Rect(0, 0, 500, 500), panel.MeasuredSize,
            PopupNode.ItemHeightsOf(panel), 0, frozen);
        Assert.Equal(44, rectAfterScroll.Y);
        // 滚动回顶：选中项顶 = 装饰上边距 + 内边距 4 + 6×36。
        Assert.Equal(ThemeShadow.MediumExtent.Top + 220, lazy.MaterializedItemAt(6)!.Position.Y, 3);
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
        var lazy = Find<LazyListNode>(contentRoot0);
        Assert.Equal(166, lazy.State.Offset);

        // 手动滚走 + 外点关闭（不选中）：呈现器轻Dismiss 等价于 RequestDismiss（Core 外点路径见 Core.Tests）。
        lazy.State.ScrollTo(0f);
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
        Assert.Equal(166, lazy.State.Offset);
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

        var lazy = Find<LazyListNode>(contentRoot);
        Assert.Equal(166, lazy.State.Offset);
        var panel = contentRoot.Children[0];

        // 滚走后请求关闭：面板进入离场保留（时钟未推进）。
        lazy.State.ScrollTo(0f);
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
        Assert.Equal(166, lazy.State.Offset);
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

        var second = Find<LazyListNode>(contentRoot).MaterializedItemAt(1)!;
        // 界宽 240 含装饰边距，可用面板宽 = 240 − Insets.Horizontal；选择头宽 pin 200 小于可用宽时取 pin。
        Assert.Equal(Math.Min(200, 240 - ThemeShadow.MediumExtent.Horizontal), second.Size.Width, 3);
        Assert.Equal(Math.Min(200, 240 - ThemeShadow.MediumExtent.Horizontal), second.Children[0].Size.Width, 3);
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
        var anchorHost = FindPopupAnchor(root).Host!;
        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(anchorHost.Modifiers.Find<Focusable>()!));

        // 关闭态打字 '乙'：选中下一同首字项（乙），不展开。
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Unknown, KeyEventType.KeyDown, text: "乙")));
        scheduler.RunFrame();

        Assert.Equal(1, Selected);
        Assert.Equal("乙", HeaderText(root));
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

        var lazy = Find<LazyListNode>(contentRoot);
        Assert.Equal(166, lazy.State.Offset);
        var frozen = PopupNode.FrozenCenterYFor(lazy, 6);

        // 用户手动滚一点（宿主系面板顶冻结在 44）：偏移 50。
        lazy.State.ScrollTo(50f);
        LayoutPopup(contentRoot);

        // 点击视口内第 4 项（index 4，按弹窗树实际位置）选中它并关闭。
        Click(processor, contentRoot, CenterOf(lazy.MaterializedItemAt(4)!));
        scheduler.RunFrame();

        Assert.Equal(4, Selected);
        // 关闭收拢期间不得因选中变化重滚到居中（会先瞬移再收缩），面板位置也不得随新选中重算（冻结对）：
        // 先量测内容根让离场量测真正跑过（居中滚在此发生），再断言偏移仍为用户滚动的 50、摆放顶仍为 44。
        LayoutPopup(contentRoot);
        Assert.Equal(50, lazy.State.Offset);
        var panel = contentRoot.Children[0];
        var rect = popup.ComputePlacement(
            popup.ResolveAnchorBounds(), new Rect(0, 0, 500, 500), panel.MeasuredSize,
            PopupNode.ItemHeightsOf(panel), 0, frozen);
        Assert.Equal(44, rect.Y);

        await AdvancePastExit(clock, scheduler);
        Assert.Empty(contentRoot.Children);
    }

    [Fact]
    public void Virtualized_LargeList_Materializes_Window_Only_And_Centers_Selected()
    {
        Selected = null;
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new VirtualHost(1000, 500), new FixedTextShaper(), scheduler: scheduler);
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

        var lazy = Find<LazyListNode>(contentRoot);
        Assert.Equal(1000, lazy.State.LastItemCount);
        Assert.True(lazy.MaterializedItems.Count < 30,
            $"虚拟化只应物化窗口项，实际 {lazy.MaterializedItems.Count}");
        Assert.NotNull(lazy.MaterializedItemAt(500));
        Assert.Null(lazy.MaterializedItemAt(0));
        // 居中偏移：上内边距 4 + 500×36 + 18 − 面板可见高 144/2 = 17950（估算均值恰为实测 36）。
        Assert.Equal(17950, lazy.State.Offset);
        var panel = contentRoot.Children[0];
        Assert.Equal(200 + ThemeShadow.MediumExtent.Horizontal, panel.MeasuredSize.Width, 3);
        Assert.Equal(144 + ThemeShadow.MediumExtent.Vertical, panel.MeasuredSize.Height, 3);
    }

    [Fact]
    public void ArrowKeys_Cross_Virtual_Window_Boundary()
    {
        Selected = null;
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new VirtualHost(100, 50), new FixedTextShaper(), scheduler: scheduler);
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

        var lazy = Find<LazyListNode>(contentRoot);
        var owner = new FocusOwner(contentRoot);
        // 以窗口紧约束重测（真实弹窗窗的第二趟量测同理换约束）：居中项待焦在此落焦。
        Remeasure(contentRoot);
        Assert.Equal(50, FocusedIndex(lazy));

        // 连续向下越过当前物化窗口右界：跨界那一跳走 ScrollToItem + 待焦，下趟量测落焦。
        for (var i = 0; i < 40 && FocusedIndex(lazy) < 62; i++)
        {
            owner.DispatchKeyEvent(new KeyEvent(Key.Down, KeyEventType.KeyDown));
            LayoutPopup(contentRoot);
        }

        LayoutPopup(contentRoot);
        Assert.Equal(62, FocusedIndex(lazy));

        // 不变式：同一 Focusable 实例不得同时出现在两个物化项的修饰链中
        //（曾因组件包装节点跨组件复用致双焦点停滞）。                
        var focusables = new System.Collections.Generic.List<Focusable>();
        void Collect(Node node)
        {
            if (node.Modifiers.Find<Focusable>() is { } found)
                focusables.Add(found);
            foreach (var child in node.Children)
                Collect(child);
        }

        foreach (var item in lazy.MaterializedItems)
            Collect(item);

        Assert.Equal(focusables.Count, new System.Collections.Generic.HashSet<Focusable>(focusables).Count);
    }

    [Fact]
    public void OpenTypeAhead_Jumps_To_Far_Match_And_Focuses()
    {
        Selected = null;
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new TypeAheadHost(), new FixedTextShaper(), scheduler: scheduler);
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

        var lazy = Find<LazyListNode>(contentRoot);
        var owner = new FocusOwner(contentRoot);
        Remeasure(contentRoot);
        Assert.Equal(50, FocusedIndex(lazy));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Unknown, KeyEventType.KeyDown, text: "z")));
        // 打字跳转登记待焦 + ScrollToItem 物化77：量测尾消费（焦点所有者按树根注册表刷新后重试）直接落焦。
        LayoutPopup(contentRoot);
        Assert.Equal(77, FocusedIndex(lazy));
    }

    [Fact]
    public void PanelWidth_Follows_Stretched_Header()
    {
        Selected = null;
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new Host(initial: 0), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Tight(300, 400), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
        var processor = new PointerInputEventProcessor();

        Click(processor, root, new Point(150, 16));
        scheduler.RunFrame();
        root.Measure(Constraints.Tight(300, 400), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var contentRoot = FindPopupAnchor(root).ContentRoot!;
        LayoutPopup(contentRoot);
        LayoutPopup(contentRoot);

        var panel = contentRoot.Children[0];
        // 选择头被拉伸到 300：面板含装饰宽 = 300 + Insets.Horizontal。
        Assert.Equal(300 + ThemeShadow.MediumExtent.Horizontal, panel.MeasuredSize.Width, 3);
        var lazy = Find<LazyListNode>(contentRoot);
        Assert.Equal(300, lazy.MaterializedItemAt(0)!.Size.Width);
    }

    [Fact]
    public void Editable_Typing_Filters_And_Enter_Submits_First_Match()
    {
        Selected = null;
        TypedText = null;
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new EditableHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);

        var field = Find<TextInputNode>(root);
        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(field.Modifiers.Find<Focusable>()!));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Unknown, KeyEventType.KeyDown, text: "乙")));
        scheduler.RunFrame();
        Layout(root);

        var contentRoot = FindPopupAnchor(root).ContentRoot!;
        Assert.Single(contentRoot.Children);
        LayoutPopup(contentRoot);
        LayoutPopup(contentRoot);
        Assert.Equal(1, Find<LazyListNode>(contentRoot).State.LastItemCount);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
        scheduler.RunFrame();

        Assert.Equal(1, Selected);
        Assert.Equal("乙", TypedText);
        Assert.Empty(contentRoot.Children);
    }

    [Fact]
    public void Disabled_Ignores_Click_And_TypeAhead()
    {
        Selected = null;
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new DisabledHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        // 点击禁用选择头不展开。
        Click(processor, root, new Point(100, 16));
        scheduler.RunFrame();
        Layout(root);
        Assert.Empty(FindPopupAnchor(root).ContentRoot!.Children);

        // 聚焦后打字跳转也不选中。
        var headerHost = FindPopupAnchor(root).Host!;
        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(headerHost.Modifiers.Find<Focusable>()!));
        owner.DispatchKeyEvent(new KeyEvent(Key.Unknown, KeyEventType.KeyDown, text: "乙"));
        scheduler.RunFrame();
        Assert.Null(Selected);
    }

    static int FocusedIndex(LazyListNode lazy)
    {
        for (var i = 0; i < lazy.MaterializedItems.Count; i++)
        {
            if (HasFocusedFocusable(lazy.MaterializedItems[i]))
                return lazy.MaterializedFirstIndex + i;
        }

        return -1;
    }

    static bool HasFocusedFocusable(Node node)
    {
        if (node.Modifiers.Find<Focusable>() is { IsFocused: true })
            return true;

        foreach (var child in node.Children)
        {
            if (HasFocusedFocusable(child))
                return true;
        }

        return false;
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

    /// <summary>以内容当前尺寸紧约束重测（模拟弹窗窗附加后的第二趟量测：约束变化使缓存失效，量测尾的待焦消费得以执行）。</summary>
    static void Remeasure(Node contentRoot)
    {
        contentRoot.Measure(Constraints.Tight(contentRoot.Size.Width, contentRoot.Size.Height), new MeasureContext());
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


    /// <summary>当前选择头显示文本（头部合成后文本在头部子树首个 TextNode）。</summary>
    static string HeaderText(Node root) =>
        Find<TextNode>(FindPopupAnchor(root).Host!).Text;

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

    /// <summary>模板回归（§7.3 ComboBox）：默认头填充 ControlFillColorDefault（旧实现误用固态底色族），无固态底填充。</summary>
    [Fact]
    public void Header_DefaultFill_IsControlFillDefault()
    {
        Selected = null;
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(new Host(initial: 0), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);

        var list = new DrawList();
        root.Draw(list, new DrawContext());
        var theme = ThemeAmbient.Current;
        Assert.Contains(list.Ops.OfType<FillRoundedRectOp>(),
            op => op.Fill is SolidColor s && s.Color == theme.ControlFillColorDefault);
        Assert.DoesNotContain(list.Ops.OfType<FillRoundedRectOp>(),
            op => op.Fill is SolidColor s && s.Color == theme.SolidBackgroundFillColorBase);
    }

    private static int? Selected;
    private static string? TypedText;

    private sealed record Host(int initial, bool padded = false) : Element, IComposableElement, IHasDelegatesElement
    {

        public override Element? Render(RenderContext ctx)
        {
            var (selected, setSelected) = ctx.UseState(initial);
            Element combo = new ComboBox(
                new[] { "甲", "乙", "丙" }, selected,
                index =>
                {
                    Selected = index;
                    setSelected(index);
                });

            return padded
                ? new Box {
                    Modifier = new PaddingElement(new Thickness(0, 100, 0, 0)),
                    Children = new[] { combo }}
                : combo;
        }
    }

    private sealed record LongHost : Element, IComposableElement, IHasDelegatesElement
    {

        public override Element? Render(RenderContext ctx)
        {
            var (selected, setSelected) = ctx.UseState(6);
            Element combo = new ComboBox(
                new[] { "甲", "乙", "丙", "丁", "戊", "己", "庚", "辛", "壬", "癸" }, selected,
                index =>
                {
                    Selected = index;
                    setSelected(index);
                },
                MaxVisibleItems: 4);

            return new Box {
                Modifier = new PaddingElement(new Thickness(0, 100, 0, 0)),
                Children = new[] { combo }};
        }
    }

    private sealed record LastLongHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (selected, setSelected) = ctx.UseState(9);
            Element combo = new ComboBox(
                new[] { "甲", "乙", "丙", "丁", "戊", "己", "庚", "辛", "壬", "癸" }, selected,
                index =>
                {
                    Selected = index;
                    setSelected(index);
                },
                MaxVisibleItems: 4);

            return new Box {
                Modifier = new PaddingElement(new Thickness(0, 100, 0, 0)),
                Children = new[] { combo }};
        }
    }

    private sealed record DisabledHost : Element, IComposableElement, IHasDelegatesElement
    {

        public override Element? Render(RenderContext ctx)
        {
            var (selected, setSelected) = ctx.UseState(0);
            return new ComboBox(
                new[] { "甲", "乙", "丙" }, selected,
                index =>
                {
                    Selected = index;
                    setSelected(index);
                },
                Enabled: false);
        }
    }

    private sealed record VirtualHost(int count, int initial) : Element, IComposableElement, IHasDelegatesElement
    {

        public override Element? Render(RenderContext ctx)
        {
            var (selected, setSelected) = ctx.UseState(initial);
            var options = new string[count];
            for (var i = 0; i < count; i++)
                options[i] = $"项{i:D3}";

            Element combo = new ComboBox(
                options, selected,
                index =>
                {
                    Selected = index;
                    setSelected(index);
                },
                MaxVisibleItems: 4);

            return new Box {
                Modifier = new PaddingElement(new Thickness(0, 100, 0, 0)),
                Children = new[] { combo }};
        }
    }

    private sealed record TypeAheadHost : Element, IComposableElement, IHasDelegatesElement
    {

        public override Element? Render(RenderContext ctx)
        {
            var (selected, setSelected) = ctx.UseState(50);
            var options = new string[100];
            for (var i = 0; i < options.Length; i++)
                options[i] = i == 77 ? "zz特殊" : $"项{i:D3}";

            Element combo = new ComboBox(
                options, selected,
                index =>
                {
                    Selected = index;
                    setSelected(index);
                },
                MaxVisibleItems: 4);

            return new Box {
                Modifier = new PaddingElement(new Thickness(0, 100, 0, 0)),
                Children = new[] { combo }};
        }
    }

    private sealed record EditableHost : Element, IComposableElement, IHasDelegatesElement
    {

        public override Element? Render(RenderContext ctx)
        {
            var (selected, setSelected) = ctx.UseState(-1);
            var (text, setText) = ctx.UseState(string.Empty);

            return new ComboBox(
                new[] { "甲", "乙", "丙" }, selected,
                index =>
                {
                    Selected = index;
                    setSelected(index);
                },
                IsEditable: true,
                Text: text,
                OnTextChange: value =>
                {
                    TypedText = value;
                    setText(value);
                });
        }
    }
}
