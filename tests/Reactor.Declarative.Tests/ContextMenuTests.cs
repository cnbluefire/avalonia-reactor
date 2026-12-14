using System;
using System.Linq;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>右键菜单契约：右键点位开锚、左键不开、点项激活并关闭、外点关闭。</summary>
public sealed class ContextMenuTests
{
    [Fact]
    public async Task RightPress_Opens_At_Click_Point_And_Item_Activates()
    {
        Activated = null;
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new Host(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        RightClick(processor, root, new Point(50, 30));
        scheduler.RunFrame();
        Layout(root);

        var popup = FindPopupAnchor(root);
        var contentRoot = popup.ContentRoot!;
        Assert.NotNull(popup.Host);
        Assert.Single(contentRoot.Children);
        LayoutPopup(contentRoot);
        // 摆放贴在点击点（50, 30）：由统一放置计算给出（面板在弹窗树内自边距起）。
        var rect = popup.ComputePlacement(
            popup.ResolveAnchorBounds(), new Rect(0, 0, 500, 500), contentRoot.Children[0].MeasuredSize, null);
        Assert.Equal(50, rect.X);
        Assert.Equal(30, rect.Y);

        // 点首项（弹窗树内按其实际位置点击；层级：装饰层 → 面板列 → 首项包装）。
        var panel = contentRoot.Children[0];
        Click(processor, contentRoot, CenterOf(panel.Children[0].Children[0]));
        scheduler.RunFrame();

        Assert.Equal("甲", Activated);
        // 面板离场动画保留 167ms，推进时钟后才摘除。
        await AdvancePastExit(clock, scheduler);
        Assert.Empty(contentRoot.Children);
    }

    /// <summary>附加式（WinUI ContextFlyout 对等）：fluent ContextMenu 直接挂宿主元素（无包装层），
    /// 次键松开在点击点开菜单（节点自管开合）、点项激活并关菜单。</summary>
    [Fact]
    public async Task FluentContextMenu_AttachesToElement_WithoutWrapper()
    {
        Activated = null;
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new FluentHost(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);

        // 无包装层：宿主节点本身承载附加+锚修饰（子层只有内容文本，无额外包层）。
        Node? hostNode = null;
        void Seek(Node n)
        {
            if (hostNode is null && n.Modifiers.Find<ContextMenuModifierNode>() is not null)
                hostNode = n;
            foreach (var c in n.Children)
                Seek(c);
        }

        Seek(root);
        Assert.NotNull(hostNode);
        Assert.NotNull(hostNode!.Modifiers.Find<PopupAnchorModifierNode>());
        Assert.Single(hostNode.Children);

        var processor = new PointerInputEventProcessor();
        RightClick(processor, root, new Point(50, 30));
        scheduler.RunFrame();
        Layout(root);

        var anchor = FindPopupAnchor(root);
        Assert.True(anchor.IsOpen);
        Assert.Equal(new Point(50, 30), anchor.State.AnchorPointLocal);
        var contentRoot = anchor.ContentRoot!;
        Assert.Single(contentRoot.Children);
        LayoutPopup(contentRoot);

        var panel = contentRoot.Children[0];
        Click(processor, contentRoot, CenterOf(panel.Children[0].Children[0]));
        scheduler.RunFrame();
        Assert.Equal("甲", Activated);

        await AdvancePastExit(clock, scheduler);
        Assert.Empty(contentRoot.Children);
        Assert.False(anchor.IsOpen);
    }

    [Fact]
    public async Task LeftPress_Does_Not_Open_And_OutsidePress_Closes()
    {
        Activated = null;
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new Host(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        Click(processor, root, new Point(50, 30));
        scheduler.RunFrame();
        Assert.Empty(FindPopupAnchor(root).ContentRoot!.Children);

        RightClick(processor, root, new Point(50, 30));
        scheduler.RunFrame();
        Layout(root);
        var popup2 = FindPopupAnchor(root);
        Assert.Single(popup2.ContentRoot!.Children);

        // 外点关闭在呈现器形态下由 Avalonia 轻Dismiss 转 RequestDismiss 承接（Core 内容外按下见 Core.Tests）；
        // 此处直接验证关闭回调 → 状态翻转 → 内容根摘除链路。
        LayoutPopup(popup2.ContentRoot!);
        popup2.ContentRoot!.RequestDismiss();
        scheduler.RunFrame();

        await AdvancePastExit(clock, scheduler);
        Assert.Empty(popup2.ContentRoot!.Children);
        Assert.Null(Activated);
    }

    /// <summary>级联子菜单：悬停延时展开（嵌套内容根出现面板）、叶子点击激活并收起子类、移出后宽限关闭。</summary>
    [Fact]
    public async Task SubmenuItem_Hover_Opens_And_LeafClick_Closes()
    {
        Activated = null;
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new SubmenuHost(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();
        var anchor = FindPopupAnchor(root);
        Assert.Empty(anchor.ContentRoot!.Children);

        // 悬停项上：延时（200ms）未到不展开，到期展开子菜单（内容在项锚的配对内容根里）。
        Send(processor, root, PointerEventType.Move, CenterOf(anchor.Host!), PointerButtons.None);
        scheduler.RunFrame();
        Assert.Empty(anchor.ContentRoot.Children);
        await AdvancePastExit(clock, scheduler);
        Assert.Single(anchor.ContentRoot.Children);

        // 子菜单宽跟随父项锚宽：父项文本长、叶子短，子菜单装饰层量测宽仍不得窄于父项宽，
        // 且叶子行本身顶满面板宽（不缩到文字宽）。
        LayoutPopup(anchor.ContentRoot);
        Assert.True(
            anchor.ContentRoot.Children[0].MeasuredSize.Width >= anchor.Host!.MeasuredSize.Width,
            $"submenu decorated width {anchor.ContentRoot.Children[0].MeasuredSize.Width} < anchor width {anchor.Host.MeasuredSize.Width}");
        var submenuPanel = anchor.ContentRoot.Children[0].Children[0];
        var leafRow = submenuPanel.Children[0].Children[0];
        // presenter MinWidth 96 只抬高面板量测宽，短项在排列期拉满行宽（与 WinUI ItemsPresenter Stretch 一致）。
        Assert.True(
            leafRow.Size.Width >= submenuPanel.Size.Width - 8,
            $"leaf row arranged width {leafRow.Size.Width} < panel width {submenuPanel.Size.Width} - margin");

        // 点叶子项（子菜单弹窗树内按实际位置）：激活回调触发且子类收起。
        var panel = anchor.ContentRoot.Children[0];
        Click(processor, anchor.ContentRoot, CenterOf(panel.Children[0].Children[0]));
        scheduler.RunFrame();
        Assert.Equal("子", Activated);
        Assert.Empty(anchor.ContentRoot.Children);
    }

    /// <summary>回归：鼠标停在项左内边距区（x &lt; 左内边距 15）时悬停开窗同样触发——
    /// 悬停处理器须与 Clickable 同面积（Padding 之前），旧序下左缘区可点却不触发悬停。</summary>
    [Fact]
    public async Task SubmenuItem_Hover_In_LeftPaddingArea_Opens()
    {
        Activated = null;
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new SubmenuHost(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();
        var anchor = FindPopupAnchor(root);
        var host = anchor.Host!;
        var leftPaddingPoint = new Point(host.Position.X + 5, host.Position.Y + host.Size.Height / 2);

        Send(processor, root, PointerEventType.Move, leftPaddingPoint, PointerButtons.None);
        scheduler.RunFrame();
        await AdvancePastExit(clock, scheduler);

        Assert.Single(anchor.ContentRoot!.Children);
    }

    /// <summary>Win32 口径：按下后在元素内拖动、松手点开菜单于松手位置（按下不打开、拖动不取消）。</summary>
    [Fact]
    public void RightRelease_AfterDragWithinElement_OpensAtReleasePoint()
    {
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new Host(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();
        var popup = FindPopupAnchor(root);

        Send(processor, root, PointerEventType.Press, new Point(30, 30), PointerButtons.Secondary);
        Send(processor, root, PointerEventType.Move, new Point(120, 60), PointerButtons.Secondary);
        scheduler.RunFrame();
        Assert.Empty(popup.ContentRoot!.Children);

        Send(processor, root, PointerEventType.Release, new Point(120, 60), PointerButtons.Secondary);
        scheduler.RunFrame();

        Assert.Single(popup.ContentRoot.Children);
        var anchor = popup.ResolveAnchorBounds();
        Assert.Equal(120, anchor.X);
        Assert.Equal(60, anchor.Y);
    }

    /// <summary>拖出元素外松手不开（捕获路径到达处理器但坐标出界被门控）。</summary>
    [Fact]
    public void RightRelease_OutsideElement_DoesNotOpen()
    {
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new Host(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();
        var popup = FindPopupAnchor(root);

        Send(processor, root, PointerEventType.Press, new Point(30, 30), PointerButtons.Secondary);
        Send(processor, root, PointerEventType.Move, new Point(300, 200), PointerButtons.Secondary);
        Send(processor, root, PointerEventType.Release, new Point(300, 200), PointerButtons.Secondary);
        scheduler.RunFrame();

        Assert.Empty(popup.ContentRoot!.Children);
    }

    /// <summary>同元素重复右键：菜单开着时按下即关旧菜单，松手再开新菜单于松手点。</summary>
    [Fact]
    public void RepeatRightPress_ClosesOnPress_AndReopensOnRelease()
    {
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new Host(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();
        var popup = FindPopupAnchor(root);

        RightClick(processor, root, new Point(50, 30));
        scheduler.RunFrame();
        Assert.Single(popup.ContentRoot!.Children);

        Send(processor, root, PointerEventType.Press, new Point(80, 50), PointerButtons.Secondary);
        scheduler.RunFrame();
        Assert.Empty(popup.ContentRoot.Children);

        Send(processor, root, PointerEventType.Release, new Point(90, 55), PointerButtons.Secondary);
        scheduler.RunFrame();
        Assert.Single(popup.ContentRoot.Children);
        var anchor = popup.ResolveAnchorBounds();
        Assert.Equal(90, anchor.X);
        Assert.Equal(55, anchor.Y);
    }

    /// <summary>跨元素：A 按下拖到 B 松手——捕获路径归 A 且出界门控，两边都不开
    ///（与 Win32"释放点元素开菜单"的差异：需释放点命中路由，另行课题；此处锁定当前行为防漂移）。</summary>
    [Fact]
    public void RightDrag_AcrossElements_OpensNeitherSide()
    {
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new TwoBoxHost(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();
        var anchors = FindPopupAnchors(root);
        Assert.Equal(2, anchors.Count);
        var (a, b) = (anchors[0], anchors[1]);

        Send(processor, root, PointerEventType.Press, new Point(30, 30), PointerButtons.Secondary);
        Send(processor, root, PointerEventType.Move, new Point(30, 150), PointerButtons.Secondary);
        Send(processor, root, PointerEventType.Release, new Point(30, 150), PointerButtons.Secondary);
        scheduler.RunFrame();

        Assert.Empty(a.ContentRoot!.Children);
        Assert.Empty(b.ContentRoot!.Children);
    }

    /// <summary>跨元素（按下起源于目标元素）：宿主守卫先关旧菜单(A)、放行按下，松手时 B 开新菜单。</summary>
    [Fact]
    public void RightPress_OnSecondElement_ClosesFirstViaGuard_AndOpensSecondOnRelease()
    {
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new TwoBoxHost(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();
        var anchors = FindPopupAnchors(root);
        var (a, b) = (anchors[0], anchors[1]);
        var fake = new FakePopupPresenter();

        RightClick(processor, root, new Point(30, 30));
        scheduler.RunFrame();
        fake.SyncPopup(a);
        fake.Pump();
        Assert.True(fake.IsOpenFor(a));

        // 宿主守卫的右键路径：先请求关闭最上层（A 关）、再放行按下到达 B。
        Assert.True(fake.RequestDismissFromOutside());
        Send(processor, root, PointerEventType.Press, new Point(30, 150), PointerButtons.Secondary);
        scheduler.RunFrame();
        Assert.Empty(a.ContentRoot!.Children);

        Send(processor, root, PointerEventType.Release, new Point(30, 150), PointerButtons.Secondary);
        scheduler.RunFrame();
        fake.SyncPopup(b);
        fake.Pump();

        Assert.True(fake.IsOpenFor(b));
        Assert.False(fake.IsOpenFor(a));
    }

    /// <summary>窗口失活关菜单（保留行为）：宿主失活请求关闭后声明翻转、内容摘除。</summary>
    [Fact]
    public void HostDeactivation_ClosesMenu()
    {
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new Host(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();
        var popup = FindPopupAnchor(root);
        var fake = new FakePopupPresenter();

        RightClick(processor, root, new Point(50, 30));
        scheduler.RunFrame();
        fake.SyncPopup(popup);
        fake.Pump();
        Assert.True(fake.IsOpenFor(popup));

        fake.SimulateHostDeactivation();
        scheduler.RunFrame();

        Assert.Empty(popup.ContentRoot!.Children);
    }

    static List<PopupAnchorModifierNode> FindPopupAnchors(Node node)
    {
        var acc = new List<PopupAnchorModifierNode>();
        CollectAnchors(node, acc);
        return acc;
    }

    static void CollectAnchors(Node node, List<PopupAnchorModifierNode> acc)
    {
        if (node.Modifiers.Find<PopupAnchorModifierNode>() is { } found)
            acc.Add(found);

        foreach (var child in node.Children)
            CollectAnchors(child, acc);
    }

    /// <summary>两块右键盒纵排（A 在 (0,0)-(200,100)，B 在 (0,100)-(200,200)）：跨元素手势测试台。</summary>
    private sealed record TwoBoxHost : Element, IComposableElement, IHasDelegatesElement
    {

        public override Element? Render(RenderContext ctx) =>
            new Column {
                Children = new Element[]
                {
                    new Controls.ContextMenu(
                        new Box {
                            Modifier = new SizeElement(200, 100),
                            Children = new Element[] { new Text { Value = "A" } }},
                        new Element[] { new Controls.DropdownMenuItem(() => { }, true, Children: new Element[] { new Text { Value = "甲" } }) }),
                    new Controls.ContextMenu(
                        new Box {
                            Modifier = new SizeElement(200, 100),
                            Children = new Element[] { new Text { Value = "B" } }},
                        new Element[] { new Controls.DropdownMenuItem(() => { }, true, Children: new Element[] { new Text { Value = "乙" } }) }),
                }};
    }

    /// <summary>右键菜单内级联：点带子菜单项展开子菜单（不关整菜单），子菜单与父面板等宽、叶子行顶满。</summary>
    [Fact]
    public void Cascade_In_ContextMenu_Opens_Equal_Width_And_Leaf_Fills()
    {
        Activated = null;
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new CascadeHost(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        RightClick(processor, root, new Point(50, 30));
        scheduler.RunFrame();
        Layout(root);

        var menuPopup = FindPopupAnchor(root);
        var contentRoot = menuPopup.ContentRoot!;
        LayoutPopup(contentRoot);
        var firstPanel = contentRoot.Children[0].Children[0];

        // 点级联项：子菜单展开、整菜单不关（Final 释放观察者对子菜单父项跳过）。
        var cascadeAnchor = FindPopupAnchor(contentRoot);
        Click(processor, contentRoot, CenterOf(cascadeAnchor.Host!));
        scheduler.RunFrame();
        Assert.Single(contentRoot.Children);
        Assert.Single(cascadeAnchor.ContentRoot!.Children);

        LayoutPopup(cascadeAnchor.ContentRoot);
        var submenuDecorated = cascadeAnchor.ContentRoot.Children[0];
        var submenuPanel = submenuDecorated.Children[0];
        Assert.True(
            submenuDecorated.Size.Width >= firstPanel.Size.Width - 8 + ThemeShadow.WindowedPopupExtent.Left + ThemeShadow.WindowedPopupExtent.Right - 1,
            $"submenu decorated arranged width {submenuDecorated.Size.Width} < first panel inner {firstPanel.Size.Width - 8} + insets");
        var leafRow = submenuPanel.Children[0].Children[0];
        Assert.True(
            leafRow.Size.Width >= submenuPanel.Size.Width - 8,
            $"leaf row arranged width {leafRow.Size.Width} < submenu panel inner {submenuPanel.Size.Width - 8}");
    }

    /// <summary>级联整链一次外点全关：子菜单不自带轻Dismiss，外点只关最上层（父菜单），
    /// 级联终止随父级关闭一并终止子菜单（父级期间仍可正常悬停/点击）。</summary>
    [Fact]
    public void OutsideDismiss_Closes_Whole_Cascade_Chain_In_OnePress()
    {
        Activated = null;
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new CascadeHost(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        RightClick(processor, root, new Point(50, 30));
        scheduler.RunFrame();
        Layout(root);

        var menuPopup = FindPopupAnchor(root);
        var contentRoot = menuPopup.ContentRoot!;
        LayoutPopup(contentRoot);
        var cascadeAnchor = FindPopupAnchor(contentRoot);
        Click(processor, contentRoot, CenterOf(cascadeAnchor.Host!));
        scheduler.RunFrame();
        Assert.Single(cascadeAnchor.ContentRoot!.Children);

        var fake = new FakePopupPresenter();
        fake.SyncPopup(menuPopup);
        fake.SyncPopup(cascadeAnchor);
        fake.Pump();
        Assert.True(fake.IsOpenFor(menuPopup));
        Assert.True(fake.IsOpenFor(cascadeAnchor));

        // 一次外点（宿主守卫转发）：只命中父菜单（子菜单不自带轻Dismiss），级联终止整链，
        // 子菜单同步也不得复活。
        Assert.True(fake.RequestDismissFromOutside());
        scheduler.RunFrame();
        fake.SyncPopup(menuPopup);
        fake.SyncPopup(cascadeAnchor);
        fake.Pump();

        Assert.Empty(contentRoot.Children);
        Assert.Empty(cascadeAnchor.ContentRoot!.Children);
        Assert.False(fake.IsOpenFor(menuPopup));
        Assert.False(fake.IsOpenFor(cascadeAnchor));
    }

    /// <summary>快捷键文本右对齐：右缘贴行右内边距（Margin+Padding 合并 15），与文本左缘构成两端对齐。</summary>
    [Fact]
    public void ShortcutText_RightAligns_At_Row_Right_Edge()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new CascadeHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        RightClick(processor, root, new Point(50, 30));
        scheduler.RunFrame();
        Layout(root);
        var contentRoot = FindPopupAnchor(root).ContentRoot!;
        LayoutPopup(contentRoot);

        var panel = contentRoot.Children[0].Children[0];
        var firstRow = panel.Children[0].Children[0].Children[0];
        var shortcut = FindText(firstRow, "Ctrl+9");
        Assert.NotNull(shortcut);
        Assert.Equal(firstRow.Bounds.Right - 15, shortcut!.Bounds.Right, 6);

        // 非最宽行同样右对齐（Spacer 吸收剩余宽）：第二行行宽顶满面板内宽、快捷键贴右内边距。
        var secondRow = panel.Children[1].Children[0].Children[0];
        var shortcut2 = FindText(secondRow, "Ctrl+0");
        Assert.NotNull(shortcut2);
        Assert.True(
            Math.Abs(firstRow.Bounds.Width - secondRow.Bounds.Width) < 0.01 &&
            Math.Abs(secondRow.Bounds.Right - 15 - shortcut2!.Bounds.Right) < 0.01,
            $"firstRowW={firstRow.Bounds.Width:F0} secondRowW={secondRow.Bounds.Width:F0} secondRowRight={secondRow.Bounds.Right:F0} shortcutRight={shortcut2.Bounds.Right:F0} secondMeasured={secondRow.MeasuredSize.Width:F0} kids=[{string.Join(" ", secondRow.Children.Select(c => $"{c.Kind}:{c.MeasurePolicy.GetType().Name}:{(c.MeasurePolicy as BoxLayout)?.HorizontalContentAlignment}:x{c.Position.X:F0}w{c.Size.Width:F0}"))}]");
    }

    /// <summary>
    /// 级联悬停链：指针在第三级面板内时，一二级面板的 Exit（跨窗事件乱序）排程的宽限关闭
    /// 不得关闭整链——关闭裁决按悬停计数（含沿锚链向上累加的后代贡献）。
    /// </summary>
    [Fact]
    public async Task Cascade_Pointer_In_ThirdLevel_Keeps_Whole_Chain_Open()
    {
        Activated = null;
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new ThreeLevelHost(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        RightClick(processor, root, new Point(50, 30));
        scheduler.RunFrame();
        Layout(root);
        var contentRoot = FindPopupAnchor(root).ContentRoot!;
        LayoutPopup(contentRoot);

        // 悬停一级级联项开子菜单（200ms 延时；新处理器：其悬停跟踪从本树首事件建立）。
        var cascadeAnchor = FindPopupAnchor(contentRoot);
        var menuProcessor = new PointerInputEventProcessor();
        Send(menuProcessor, contentRoot, PointerEventType.Move, CenterOf(cascadeAnchor.Host!), PointerButtons.None);
        await AdvancePastExit(clock, scheduler);
        Assert.Single(cascadeAnchor.ContentRoot!.Children);
        LayoutPopup(cascadeAnchor.ContentRoot);
        var sub1Root = cascadeAnchor.ContentRoot;

        // 子菜单树内悬停二级项（更多）开三级菜单（独立处理器模拟跨窗事件序）。
        var sub1Processor = new PointerInputEventProcessor();
        var moreAnchor = FindPopupAnchor(sub1Root);
        Send(sub1Processor, sub1Root, PointerEventType.Move, CenterOf(moreAnchor.Host!), PointerButtons.None);
        await AdvancePastExit(clock, scheduler);
        Assert.Single(moreAnchor.ContentRoot!.Children);
        LayoutPopup(moreAnchor.ContentRoot);
        var sub2Root = moreAnchor.ContentRoot;

        // 指针进入三级面板（叶子项上）。
        var sub2Processor = new PointerInputEventProcessor();
        var leaf = FindText(sub2Root, "计数+100");
        Assert.NotNull(leaf);
        Send(sub2Processor, sub2Root, PointerEventType.Move, CenterOf(leaf!), PointerButtons.None);
        scheduler.RunFrame();

        // 一级树处理器收到离场（指针已在三级窗内，跨窗乱序下 Exit 迟到）→ 排程宽限关闭；
        // 二级树同样离场。宽限到期后整链必须仍开着（指针实况在三级面板内）。
        Send(sub1Processor, sub1Root, PointerEventType.Move, new Point(10000, 10000), PointerButtons.None);
        await AdvancePastExit(clock, scheduler);
        LayoutPopup(sub1Root);

        Assert.Single(cascadeAnchor.ContentRoot.Children);
        Assert.Single(moreAnchor.ContentRoot!.Children);
    }

    /// <summary>
    /// 文本左右内缩对齐模板（MenuFlyoutItem，窄档）：左缘 = Presenter(0)+Margin(4)+Padding(11)=15；
    /// 快捷键右缘同为 15；面板高 = Presenter 上下 2+2 + 3 行 × 32（MenuFlyoutThemeMinHeight）。
    /// </summary>
    [Fact]
    public void MenuItem_TextInsets_Match_Template()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new CascadeHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        RightClick(processor, root, new Point(50, 30));
        scheduler.RunFrame();
        Layout(root);
        var contentRoot = FindPopupAnchor(root).ContentRoot!;
        LayoutPopup(contentRoot);

        var panel = contentRoot.Children[0].Children[0];
        var firstRow = panel.Children[0].Children[0].Children[0];
        var label = FindText(firstRow, "宽项");
        Assert.NotNull(label);
        Assert.Equal(15, label!.Bounds.X - panel.Bounds.X, 1);

        var shortcut = FindText(firstRow, "Ctrl+9");
        Assert.NotNull(shortcut);
        Assert.Equal(15, panel.Bounds.Right - shortcut!.Bounds.Right, 1);
        // 三项 37 高（文本 16 + 上下内边距 21）+ presenter 上下 2+2（MenuFlyoutPresenterThemePadding）。
        Assert.Equal(115, panel.Bounds.Height, 1);
    }

    /// <summary>模板指标（MenuFlyout_themeresources_perf2026）：presenter MinWidth 96 / MinHeight 32、
    /// Padding 0,2,0,2；菜单项 Margin 4,2,4,2 + Padding 11,8,11,9（短项不窄于 96，项槽高 = 文本 + 21）。</summary>
    [Fact]
    public void Presenter_And_Item_Metrics_Match_MenuFlyout_Template()
    {
        // 带快捷键的项（Gallery 同款）：行内 Spacer 量测期不得吃掉可用全宽——
        // 面板按内容固有宽收缩（最宽行 118），否则菜单窗宽=屏幕宽、位置贴到宿主原点。
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new CascadeHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        RightClick(processor, root, new Point(50, 30));
        scheduler.RunFrame();
        Layout(root);
        var contentRoot = FindPopupAnchor(root).ContentRoot!;
        LayoutPopup(contentRoot);

        var panel = contentRoot.Children[0].Children[0];
        Assert.True(
            Math.Abs(panel.MeasuredSize.Width - 118) < 1,
            $"panel intrinsic width {panel.MeasuredSize.Width} != 118 (Spacer inflated to available width?)");

        var firstRow = panel.Children[0].Children[0].Children[0];
        Assert.Equal(37, firstRow.MeasuredSize.Height, 1);
        Assert.Equal(37 * 3 + 4, panel.MeasuredSize.Height, 1);

        // 短项（无快捷键）：内容宽 38 < MinWidth 96 时由 presenter 下限抬到 96。
        Activated = null;
        var scheduler2 = new ManualRecomposerScheduler();
        using var engine2 = new ComponentEngine(
            new Host(), new FixedTextShaper(), scheduler: scheduler2);
        engine2.Mount();

        var root2 = engine2.Root!;
        Layout(root2);
        var processor2 = new PointerInputEventProcessor();

        RightClick(processor2, root2, new Point(50, 30));
        scheduler2.RunFrame();
        Layout(root2);
        var contentRoot2 = FindPopupAnchor(root2).ContentRoot!;
        LayoutPopup(contentRoot2);

        var panel2 = contentRoot2.Children[0].Children[0];
        Assert.Equal(96, panel2.MeasuredSize.Width, 1);
    }

    static TextNode? FindText(Node node, string text)
    {
        if (node is TextNode textNode && textNode.Text == text)
            return textNode;
        foreach (var child in node.Children)
        {
            if (FindText(child, text) is { } found)
                return found;
        }

        return null;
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
        Send(processor, root, PointerEventType.Press, position, PointerButtons.Primary);
        Send(processor, root, PointerEventType.Release, position, PointerButtons.Primary);
    }

    /// <summary>右键完整手势：按下 + 弹起（弹起才是开菜单触发点，Win32 口径）。</summary>
    static void RightClick(PointerInputEventProcessor processor, Node root, Point position)
    {
        Send(processor, root, PointerEventType.Press, position, PointerButtons.Secondary);
        Send(processor, root, PointerEventType.Release, position, PointerButtons.Secondary);
    }

    static void Send(
        PointerInputEventProcessor processor, Node root, PointerEventType type, Point position, PointerButtons buttons) =>
        processor.Process(root, new PointerEvent(
            type,
            new[]
            {
                new PointerInputChange(
                    1, position, position,
                    pressed: type == PointerEventType.Press,
                    previousPressed: type == PointerEventType.Release),
            },
            buttons));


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

    private static string? Activated;

    private sealed record Host : Element, IComposableElement, IHasDelegatesElement
    {

        public override Element? Render(RenderContext ctx) =>
            new Controls.ContextMenu(
                new Box {
                    Modifier = new SizeElement(200, 100),
                    Children = new Element[] { new Text { Value = "右键此处" } }},
                new Element[]
                {
                    new Controls.DropdownMenuItem(() => Activated = "甲", true, Children: new Element[] { new Text { Value = "甲" } }),
                    new Controls.DropdownMenuItem(() => Activated = "乙", true, Children: new Element[] { new Text { Value = "乙" } }),
                });
    }

    private sealed record FluentHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new Box {
                    Modifier = new SizeElement(200, 100),
                    Children = new Element[] { new Text { Value = "右键此处" } }}
                .ContextMenu(new Element[]
                {
                    new Controls.DropdownMenuItem(() => Activated = "甲", true, Children: new Element[] { new Text { Value = "甲" } }),
                    new Controls.DropdownMenuItem(() => Activated = "乙", true, Children: new Element[] { new Text { Value = "乙" } }),
                });
    }

    private sealed record SubmenuHost : Element, IComposableElement, IHasDelegatesElement
    {

        public override Element? Render(RenderContext ctx) =>
            new Controls.DropdownMenuItem(null, true, Children: new Element[] { new Text { Value = "父项很长很长很长" } }, SubmenuItems: new Element[]
                {
                    new Controls.DropdownMenuItem(() => Activated = "子", true, Children: new Element[] { new Text { Value = "子" } }),
                });
    }

    private sealed record CascadeHost : Element, IComposableElement, IHasDelegatesElement
    {

        public override Element? Render(RenderContext ctx) =>
            new Controls.ContextMenu(
                new Box {
                    Modifier = new SizeElement(200, 100),
                    Children = new Element[] { new Text { Value = "右键此处" } }},
                new Element[]
                {
                    new Controls.DropdownMenuItem(() => Activated = "宽", true, Children: new Element[] { new Text { Value = "宽项" } }, ShortcutText: "Ctrl+9"),
                    new Controls.DropdownMenuItem(() => Activated = "窄", true, Children: new Element[] { new Text { Value = "窄" } }, ShortcutText: "Ctrl+0"),
                    new Controls.DropdownMenuItem(null, true, Children: new Element[] { new Text { Value = "级联" } }, SubmenuItems: new Element[]
                        {
                            new Controls.DropdownMenuItem(() => Activated = "子", true, Children: new Element[] { new Text { Value = "子" } }),
                        }),
                });
    }

    private sealed record ThreeLevelHost : Element, IComposableElement, IHasDelegatesElement
    {

        public override Element? Render(RenderContext ctx) =>
            new Controls.ContextMenu(
                new Box {
                    Modifier = new SizeElement(200, 100),
                    Children = new Element[] { new Text { Value = "右键此处" } }},
                new Element[]
                {
                    new Controls.DropdownMenuItem(() => Activated = "计数+1", true, Children: new Element[] { new Text { Value = "计数 +1" } }, ShortcutText: "Ctrl+1"),
                    new Controls.DropdownMenuItem(() => Activated = "清零", true, Children: new Element[] { new Text { Value = "清零" } }, ShortcutText: "Ctrl+0"),
                    new Controls.DropdownMenuItem(null, true, Children: new Element[] { new Text { Value = "级联菜单" } }, SubmenuItems: new Element[]
                        {
                            new Controls.DropdownMenuItem(() => Activated = "计数+10", true, Children: new Element[] { new Text { Value = "计数 +10" } }),
                            new Controls.DropdownMenuItem(null, true, Children: new Element[] { new Text { Value = "更多" } }, SubmenuItems: new Element[]
                                {
                                    new Controls.DropdownMenuItem(() => Activated = "计数+100", true, Children: new Element[] { new Text { Value = "计数+100" } }),
                                    new Controls.DropdownMenuItem(() => Activated = "清零（深层）", true, Children: new Element[] { new Text { Value = "清零（深层）" } }),
                                }),
                        }),
                });
    }
}
