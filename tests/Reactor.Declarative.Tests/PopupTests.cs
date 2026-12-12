using System;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>声明层浮层：关闭请求翻转打开状态后内容离开内容根（外点关闭的指针路径在 Core 层覆盖）。</summary>
public sealed class PopupTests
{
    [Fact]
    public void Popup_Outside_Press_Closes_Via_Dismiss_Callback()
    {
        var scheduler = new ManualRecomposerScheduler();
        var component = new PopupComponent();
        using var engine = new ComponentEngine(
            component, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        // 锚点节点挂着 modifier，内容在配对的内容根上。
        var popup = FindPopupAnchor(root);
        Assert.NotNull(popup.Host);
        Assert.Single(popup.ContentRoot.Children);

        // 无呈现器形态下，外点轻Dismiss由呈现层转 RequestDismiss 承接（Core 内容外按下路径见 Core.Tests）；
        // 此处直接验证关闭回调 → 状态翻转 → 内容根摘除的协调链路。
        popup.ContentRoot.RequestDismiss();
        scheduler.RunFrame();

        Assert.Empty(popup.ContentRoot!.Children);
    }

    /// <summary>
    /// 回归：内容根子树的退出摘除只脏弹窗树时，配对宿主占位链必须同步标脏——
    /// 否则宿主树同步整树剪枝跳过占位节点，SyncPopup/关窗要等下一次无关布局
    ///（实测隐形弹窗窗滞留约 1s 吞掉宿主输入，用户感知为关闭后卡住）。
    /// </summary>
    [Fact]
    public async System.Threading.Tasks.Task Exit_Completion_Dirties_Host_Placeholder()
    {
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new ExitingPopupComponent(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var popup = FindPopupAnchor(root);
        var contentRoot = popup.ContentRoot!;
        Assert.Single(contentRoot.Children);
        Assert.True(popup.Host!.IsMeasureValid);

        // 关闭：内容进入离场保留（节点仍在内容根上）。
        ExitingPopupComponent.SetOpen!(false);
        scheduler.RunFrame();
        Assert.Single(contentRoot.Children);
        // 标记退场必须同时失效绘制：否则同步剪枝永不访到该节点、退场动画启动不了（外点关闭无淡出的根因）。
        Assert.True(contentRoot.Children[0].SubtreeVisualDirty);

        // 重新量测宿主树清掉一切脏标记，隔离「退出完成」这一次失效。
        Layout(root);
        Assert.True(popup.Host!.IsMeasureValid);

        for (var i = 0; i < 10; i++)
        {
            clock.Advance(50_000_000);
            scheduler.RunFrame();
            await System.Threading.Tasks.Task.Delay(1);
        }

        Assert.Empty(contentRoot.Children);
        Assert.False(popup.Host!.IsMeasureValid);
    }

    /// <summary>回归：退场保留期间重开 → 内容子节点复活（同一实例、取消退场），不新旧并存双子节点。</summary>
    [Fact]
    public void Reopen_During_Exit_Revives_Content_Child()
    {
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new ExitingPopupComponent(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var contentRoot = FindPopupAnchor(root).ContentRoot!;
        var child = Assert.Single(contentRoot.Children);

        ExitingPopupComponent.SetOpen!(false);
        scheduler.RunFrame();
        Assert.Same(child, Assert.Single(contentRoot.Children));
        Assert.True(child.Exiting);

        ExitingPopupComponent.SetOpen!(true);
        scheduler.RunFrame();
        Assert.Same(child, Assert.Single(contentRoot.Children));
        Assert.False(child.Exiting);

        // 量测不抛（内容根至多一子约束）。
        contentRoot.Measure(Constraints.Loose(500, 500), new MeasureContext());
    }

    static void Layout(Node root)
    {
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    private sealed record ExitingPopupComponent : Element
    {
        internal static Action<bool>? SetOpen;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(true);
            SetOpen = setOpen;

            return new ContainerElement
            {
                Layout = LayoutKind.Box,
                Modifier = new PopupAnchorElement
                {
                    IsOpen = open,
                    Content = new ContainerElement
                    {
                        Layout = LayoutKind.Box,
                        Modifier = new TransitionElement(
                            Transition.Exit(Transition.Fade), new TweenSpec<float>(120)),
                        Children = new Element[] { new TextElement { Text = "浮层内容" } },
                    },
                },
            };
        }
    }

    /// <summary>糖形态 PopupElement：零尺寸占位、锚回落父级矩形，内容随开关进出内容根。</summary>
    [Fact]
    public void PopupSugar_ParentIsAnchor_ContentSyncsWithOpenState()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new SugarPopupComponent(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var popup = FindPopupAnchor(root);
        Assert.True(popup.State.AnchorToParent);
        Assert.Single(popup.ContentRoot.Children);
        // 锚回落父级：解析结果即父容器（根）矩形。
        Assert.Equal(root.Bounds, popup.ResolveAnchorBounds());

        SugarPopupComponent.SetOpen!(false);
        scheduler.RunFrame();
        Assert.Empty(popup.ContentRoot.Children);
    }

    private sealed record SugarPopupComponent : Element
    {
        internal static Action<bool>? SetOpen;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(true);
            SetOpen = setOpen;

            return new ContainerElement
            {
                Layout = LayoutKind.Box,
                Modifier = new SizeElement(120, 40),
                Children = new Element[]
                {
                    new TextElement { Text = "锚点" },
                    new PopupElement
                    {
                        IsOpen = open,
                        Content = new TextElement { Text = "浮层内容" },
                        OnDismissRequest = () => setOpen(false),
                    },
                },
            };
        }
    }

    [Fact]
    public void Popup_FocusTrapping_Passes_Through_Factory()
    {
        var scheduler = new ManualRecomposerScheduler();
        var component = new TrappingPopupComponent();
        using var engine = new ComponentEngine(
            component, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var popup = FindPopupAnchor(engine.Root!);
        Assert.True(popup.State.FocusTrapping);
    }

    [Fact]
    public void Dialog_Enter_Triggers_Default_Button_Element()
    {
        Confirmed = false;
        OtherClicked = false;
        var scheduler = new ManualRecomposerScheduler();
        var component = new DialogComponent();
        using var engine = new ComponentEngine(
            component, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var popup = FindPopupAnchor(root);
        Assert.NotNull(popup.State.DefaultButton);
        Assert.True(popup.State.DefaultButton!.Enabled);

        // 内容树是独立的弹窗树：按钮与焦点域都住在内容根上。
        var contentRoot = popup.ContentRoot!;
        var buttons = FindAllButtons(contentRoot);
        Assert.Equal(2, buttons.Count);
        var other = buttons.Single(b => !b.IsDefault);

        var owner = new FocusOwner(contentRoot);
        Assert.True(owner.RequestFocus(other.FocusableNode));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
        scheduler.RunFrame();

        Assert.True(Confirmed);
        Assert.False(OtherClicked);
        Assert.Empty(contentRoot.Children);
    }

    sealed record FoundButton(Focusable FocusableNode, bool IsDefault);

    static System.Collections.Generic.List<FoundButton> FindAllButtons(Node node)
    {
        var result = new System.Collections.Generic.List<FoundButton>();
        Collect(node);
        return result;

        void Collect(Node current)
        {
            switch (current.Modifiers.Find<KeyActivateModifierNode>()?.Holder)
            {
                case Controls.ButtonState state:
                    result.Add(new FoundButton(state.Focusable, state.IsDefault));
                    break;
            }
            foreach (var child in current.Children)
                Collect(child);
        }
    }

    private static bool Confirmed;
    private static bool OtherClicked;

    private sealed record DialogComponent : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(true);

            var confirm = ctx.Button(
                ButtonVariant.Filled,
                () =>
                {
                    Confirmed = true;
                    setOpen(false);
                },
                true, true,
                new TextElement { Text = "确定" });

            return new ContainerElement
            {
                Layout = LayoutKind.Box,
                Modifier = new SizeElement(300, 200).Then(new PopupAnchorElement
                {
                    IsOpen = open,
                    FocusTrapping = true,
                    DefaultButton = confirm,
                    OnDismissRequest = () => setOpen(false),
                    Content = new ContainerElement
                    {
                        Layout = LayoutKind.Column,
                        Children = new Element[]
                        {
                            ctx.Button(ButtonVariant.Filled, () => OtherClicked = true, true, false,
                                new TextElement { Text = "其他" }),
                            confirm,
                        },
                    },
                }),
            };
        }
    }

    private sealed record TrappingPopupComponent : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx) =>
            new ContainerElement
            {
                Layout = LayoutKind.Box,
                Modifier = new PopupAnchorElement
                {
                    IsOpen = true,
                    FocusTrapping = true,
                    Content = new TextElement { Text = "对话框" },
                },
            };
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

    private sealed record PopupComponent : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(true);

            return new ContainerElement
            {
                Layout = LayoutKind.Box,
                Modifier = new SizeElement(200, 200).Then(new PopupAnchorElement
                {
                    IsOpen = open,
                    OffsetX = 10,
                    OffsetY = 10,
                    OnDismissRequest = () => setOpen(false),
                    Content = new TextElement { Text = "浮层内容" },
                }),
            };
        }
    }
}
