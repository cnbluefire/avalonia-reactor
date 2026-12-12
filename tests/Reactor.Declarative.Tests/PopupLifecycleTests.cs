using System;
using Reactor.Core;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>
/// 弹窗双通道关闭契约（M77 后续）：内部关闭走声明翻转 + 退场；外部终止（窗被外部关闭）时
/// 内容根直接硬拆除——组件效应同趟销毁、不再被后续同步复活，真实重开才重新挂载。
/// </summary>
public sealed class PopupLifecycleTests
{
    private static int ProbeStarted;
    private static int ProbeCleaned;

    [Fact]
    public void ExternalClose_HardTeardowns_Content_And_Disposes_Effects()
    {
        ProbeStarted = 0;
        ProbeCleaned = 0;
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(new Host(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var popup = FindPopupAnchor(root);
        var contentRoot = popup.ContentRoot!;
        Assert.Single(contentRoot.Children);
        Assert.Equal(1, ProbeStarted);

        var fake = new FakePopupPresenter();
        fake.SyncPopup(popup);
        fake.Pump();
        Assert.True(fake.IsOpenFor(popup));

        // 外部关窗：会话硬终止——内容立即清空且探针效应同趟销毁（不等退场、无需再驱动一趟）。
        fake.SimulateExternalClose(popup);

        Assert.False(fake.IsOpenFor(popup));
        Assert.Empty(contentRoot.Children);
        Assert.Equal(1, ProbeCleaned);

        // 声明层翻转落地后同步只收口：不复活、不重复销毁。
        scheduler.RunFrame();
        fake.SyncPopup(popup);
        fake.Pump();
        Assert.False(fake.IsOpenFor(popup));
        Assert.Empty(contentRoot.Children);
        Assert.Equal(1, ProbeCleaned);

        // 真实重开（声明层再次打开）恢复正常会话：内容重挂、效应重新启动。
        Host.SetOpen!(true);
        scheduler.RunFrame();
        Layout(root);
        fake.SyncPopup(popup);
        fake.Pump();

        Assert.True(fake.IsOpenFor(popup));
        Assert.Single(contentRoot.Children);
        Assert.Equal(2, ProbeStarted);
    }

    /// <summary>陷阱对话框关闭恢复：开窗陷阱夺焦，声明层关闭后焦点回打开前的按钮
    ///（恢复在呈现器真关收口触发，不依赖弹窗树再量测——原生窗关后量测永远不会再来）。</summary>
    [Fact]
    public void TrappingDialog_Close_Restores_PreOpenFocus()
    {
        var scheduler = new ManualRecomposerScheduler();
        var hostComp = new TrappingHost();
        using var engine = new ComponentEngine(hostComp, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var owner = new FocusOwner(root);
        var popup = FindPopupAnchor(root);
        var fake = new FakePopupPresenter { ExternalFocusProvider = () => owner.Focused };

        Assert.True(owner.RequestFocus(hostComp.External));

        hostComp.SetOpen!(true);
        scheduler.RunFrame();
        Layout(root);
        // 真实顺序：呈现器先装跨树焦点桥、显示前同步量测（捕获此前焦点并陷阱夺焦），开窗投递随后。
        fake.SyncPopup(popup);
        fake.Pump();
        Assert.True(hostComp.Dialog.IsFocused);

        hostComp.SetOpen!(false);
        scheduler.RunFrame();
        fake.SyncPopup(popup);
        fake.Pump();

        Assert.False(hostComp.Dialog.IsFocused);
        Assert.True(hostComp.External.IsFocused);
    }

    static void Layout(Node root)
    {
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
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

    private sealed record Probe : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            ctx.UseEffect(() =>
            {
                ProbeStarted++;
                return () => ProbeCleaned++;
            });
            return new TextElement { Text = "probe" };
        }
    }

    private sealed record TrappingHost : Element
    {
        public readonly Focusable External = new();
        public readonly Focusable Dialog = new();
        public Action<bool>? SetOpen;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(false);
            SetOpen = setOpen;
            var dialogPanel = new ContainerElement
            {
                Layout = LayoutKind.Box,
                Modifier = new FocusableElement(existingNode: Dialog),
                Children = new Element[] { new TextElement { Text = "dlg" } },
            }.Size(80, 30);
            return new ContainerElement
            {
                Layout = LayoutKind.Column,
                Children = new Element[]
                {
                    new ContainerElement
                    {
                        Layout = LayoutKind.Box,
                        Modifier = new FocusableElement(existingNode: External),
                        Children = new Element[] { new TextElement { Text = "ext" } },
                    }.Size(100, 30),
                    new ContainerElement
                    {
                        Layout = LayoutKind.Box,
                        Modifier = new PopupAnchorElement
                        {
                            Content = dialogPanel,
                            IsOpen = open,
                            FocusTrapping = true,
                            OnDismissRequest = () => setOpen(false),
                        },
                        Children = new Element[] { new TextElement { Text = "open" } },
                    }.Size(100, 30),
                },
            };
        }
    }

    private sealed record Host : Element
    {
        public static Action<bool>? SetOpen;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(true);
            SetOpen = setOpen;
            var panel = new ContainerElement
            {
                Layout = LayoutKind.Box,
                Children = new Element[] { new Probe() },
            };
            return new ContainerElement
            {
                Layout = LayoutKind.Box,
                Modifier = new PopupAnchorElement
                {
                    Content = panel,
                    IsOpen = open,
                    OnDismissRequest = () => setOpen(false),
                },
                Children = new Element[] { new TextElement { Text = "anchor" } },
            };
        }
    }
}
