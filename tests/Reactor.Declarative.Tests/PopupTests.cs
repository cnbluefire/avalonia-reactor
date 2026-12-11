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

        // 宿主树中只有恒零占位实例；内容在配对的内容根上。
        var popup = Find<PopupNode>(root);
        Assert.Equal(PopupRole.Host, popup.Role);
        Assert.Empty(popup.Children);
        Assert.Single(popup.ContentRoot!.Children);

        // 无呈现器形态下，外点轻Dismiss由呈现层转 RequestDismiss 承接（Core 内容外按下路径见 Core.Tests）；
        // 此处直接验证关闭回调 → 状态翻转 → 内容根摘除的协调链路。
        popup.RequestDismiss();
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
        var popup = Find<PopupNode>(root);
        var contentRoot = popup.ContentRoot!;
        Assert.Single(contentRoot.Children);
        Assert.True(popup.IsMeasureValid);

        // 关闭：内容进入离场保留（节点仍在内容根上）。
        ExitingPopupComponent.SetOpen!(false);
        scheduler.RunFrame();
        Assert.Single(contentRoot.Children);

        // 重新量测宿主树清掉一切脏标记，隔离「退出完成」这一次失效。
        Layout(root);
        Assert.True(popup.IsMeasureValid);

        for (var i = 0; i < 10; i++)
        {
            clock.Advance(50_000_000);
            scheduler.RunFrame();
            await System.Threading.Tasks.Task.Delay(1);
        }

        Assert.Empty(contentRoot.Children);
        Assert.False(popup.IsMeasureValid);
    }

    static void Layout(Node root)
    {
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    private sealed class ExitingPopupComponent : Component
    {
        internal static Action<bool>? SetOpen;

        public override Element Render()
        {
            var (open, setOpen) = UseState(true);
            SetOpen = setOpen;

            return new ContainerElement
            {
                Layout = LayoutKind.Box,
                Children = new Element[]
                {
                    new PopupElement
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

        var popup = Find<PopupNode>(engine.Root!);
        Assert.True(popup.FocusTrapping);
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

        var popup = Find<PopupNode>(root);
        Assert.NotNull(popup.DefaultButton);
        Assert.True(popup.DefaultButton!.Enabled);

        // 内容树是独立的弹窗树：按钮与焦点域都住在内容根上。
        var contentRoot = popup.ContentRoot!;
        var buttons = FindAllButtons(contentRoot);
        Assert.Equal(2, buttons.Count);
        var other = buttons.Single(b => !b.Props.IsDefault);

        var owner = new FocusOwner(contentRoot);
        Assert.True(owner.RequestFocus(other.FocusableNode));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
        scheduler.RunFrame();

        Assert.True(Confirmed);
        Assert.False(OtherClicked);
        Assert.Empty(contentRoot.Children);
    }

    static System.Collections.Generic.List<ButtonComponent> FindAllButtons(Node node)
    {
        var result = new System.Collections.Generic.List<ButtonComponent>();
        Collect(node);
        return result;

        void Collect(Node current)
        {
            if (current.Modifiers.Find<KeyActivateModifierNode>()?.Holder is ButtonComponent component)
                result.Add(component);
            foreach (var child in current.Children)
                Collect(child);
        }
    }

    private static bool Confirmed;
    private static bool OtherClicked;

    private sealed class DialogComponent : Component
    {
        public override Element Render()
        {
            var (open, setOpen) = UseState(true);

            var confirm = Button(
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
                Modifier = new SizeElement(300, 200),
                Children = new Element[]
                {
                    new PopupElement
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
                                Button(ButtonVariant.Filled, () => OtherClicked = true, true, false,
                                    new TextElement { Text = "其他" }),
                                confirm,
                            },
                        },
                    },
                },
            };
        }
    }

    private sealed class TrappingPopupComponent : Component
    {
        public override Element Render() =>
            new PopupElement
            {
                IsOpen = true,
                FocusTrapping = true,
                Content = new TextElement { Text = "对话框" },
            };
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

    private sealed class PopupComponent : Component
    {
        public override Element Render()
        {
            var (open, setOpen) = UseState(true);

            return new ContainerElement
            {
                Layout = LayoutKind.Box,
                Modifier = new SizeElement(200, 200),
                Children = new Element[]
                {
                    new PopupElement
                    {
                        IsOpen = open,
                        OffsetX = 10,
                        OffsetY = 10,
                        OnDismissRequest = () => setOpen(false),
                        Content = new TextElement { Text = "浮层内容" },
                    },
                },
            };
        }
    }
}
