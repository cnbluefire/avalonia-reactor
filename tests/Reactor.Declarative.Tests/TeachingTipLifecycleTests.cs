using System;
using Reactor.Core;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>TeachingTip 生命周期（§7.2）：锚点滚出摆放界触发关闭、切页未关闭浮层收口后可正常重开。
/// 经 FakePopupPresenter 驱动（与真实呈现器同口径），HostRectProvider 给窗界模拟视口。</summary>
public sealed class TeachingTipLifecycleTests
{
    static void Layout(Node root)
    {
        root.SetTreeViewportSize(new Size(300, 200));
        root.Measure(Constraints.Tight(300, 200), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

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

    static FakePopupPresenter WindowFake() => new()
    {
        HostRectProvider = _ => new Rect(0, 0, 300, 200),
    };

    [Fact]
    public void Anchor_Scrolled_Out_Of_Bounds_Closes_Tip()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(new TipScrollHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        Layout(root);

        var popup = FindPopupAnchor(root);
        var fake = WindowFake();
        fake.SyncPopup(popup);
        fake.Pump();
        Assert.True(fake.IsOpenFor(popup));

        // 页面向下滚：锚点滚出窗界上方 → 同步时关闭（声明翻转关态、内容摘除）。
        TipScrollHost.Scroll!.ScrollTo(400);
        Layout(root);
        fake.SyncPopup(popup);
        scheduler.RunFrame();
        fake.Pump();

        Assert.False(fake.IsOpenFor(popup));
        Assert.Empty(popup.ContentRoot.Children);
    }

    [Fact]
    public void Page_Switch_With_Open_Tip_Closes_And_Can_Reopen()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(new TipSwitchHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        Layout(root);

        var popup = FindPopupAnchor(root);
        var fake = WindowFake();
        TipPage.SetOpen!(true);
        scheduler.RunFrame();
        Layout(root);
        fake.SyncPopup(popup);
        fake.Pump();
        Assert.True(fake.IsOpenFor(popup));

        // 切页：TeachingTip 随页卸载 → 锚点离树（生产由视觉树剪枝调 ClosePopup 硬终止收口）。
        TipSwitchHost.SetPage!(false);
        scheduler.RunFrame();
        Layout(root);
        fake.ClosePopup(popup);
        fake.Pump();
        Assert.False(fake.IsOpenFor(popup));
        Assert.Empty(popup.ContentRoot.Children);

        // 切回：页帧销毁重建、打开态回归初始关闭，重新打开可正常工作（不再关不掉/开不了）。
        TipSwitchHost.SetPage!(true);
        scheduler.RunFrame();
        Layout(root);
        var popup2 = FindPopupAnchor(root);
        Assert.Empty(popup2.ContentRoot.Children);
        TipPage.SetOpen!(true);
        scheduler.RunFrame();
        Layout(root);
        fake.SyncPopup(popup2);
        fake.Pump();
        Assert.True(fake.IsOpenFor(popup2));
        Assert.Single(popup2.ContentRoot.Children);
    }

    /// <summary>滚动页内 TeachingTip：锚点在内容中段，页面滚动可将其顶出窗界。</summary>
    private sealed record TipScrollHost : Element, IComposableElement, IHasDelegatesElement
    {
        public static ScrollState? Scroll;

        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(true);
            var scroll = ctx.UseMemo(() => new ScrollState());
            Scroll = scroll;
            var anchor = new Container
            {
                Layout = LayoutKind.Box,
                Modifier = Modifier.Empty.Then(new SizeElement(100, 30)),
                Children = new Element[] { new Text { Value = "锚点" } },
            };
            return new Scroll
            {
                State = scroll,
                Children = new Element[]
                {
                    new Container
                    {
                        Layout = LayoutKind.Column,
                        Children = new Element[]
                        {
                            new Container { Modifier = Modifier.Empty.Then(new SizeElement(100, 100)) },
                            ctx.TeachingTip(anchor, "标题", "副标题", new Text { Value = "内容" }, open,
                                onCloseRequest: () => setOpen(false)),
                            new Container { Modifier = Modifier.Empty.Then(new SizeElement(100, 600)) },
                        },
                    },
                },
            };
        }
    }

    /// <summary>页壳：按类型切换页内容（与 Gallery 同形态：切页帧销毁、返回重建）。</summary>
    private sealed record TipSwitchHost : Element, IComposableElement, IHasDelegatesElement
    {
        public static Action<bool>? SetPage;

        public override Element? Render(RenderContext ctx)
        {
            var (page, setPage) = ctx.UseState(true);
            SetPage = setPage;
            return page ? new TipPage() : new Text { Value = "其他页" };
        }
    }

    private sealed record TipPage : Element, IComposableElement, IHasDelegatesElement
    {
        public static Action<bool>? SetOpen;

        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(false);
            SetOpen = setOpen;
            var anchor = new Container
            {
                Layout = LayoutKind.Box,
                Modifier = Modifier.Empty.Then(new SizeElement(100, 30)),
                Children = new Element[] { new Text { Value = "锚点" } },
            };
            return ctx.TeachingTip(anchor, "标题", "副标题", new Text { Value = "内容" }, open,
                onCloseRequest: () => setOpen(false));
        }
    }
}
