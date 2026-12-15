using System;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;
using Reactor.Declarative.Controls;

namespace Reactor.Declarative.Tests;

/// <summary>通用浮层与工具提示契约：锚点点击开关浮层、外点关闭；工具提示悬停延迟显示、离开隐藏。</summary>
public sealed class FlyoutTooltipTests
{
    [Fact]
    public void Flyout_AnchorClick_Toggles_And_OutsidePress_Closes()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(new FlyoutHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();
        var popup = FindPopupAnchor(root);
        var contentRoot = popup.ContentRoot!;
        Assert.Empty(contentRoot.Children);

        Click(processor, root, new Point(50, 16));
        scheduler.RunFrame();
        Layout(root);
        Assert.Single(contentRoot.Children);
        // Top 模式：统一摆放计算给出面板顶 = 锚点下沿 y=32（内容在独立弹窗树 (0,0) 起量测）。
        LayoutPopup(contentRoot);
        var rect = popup.ComputePlacement(
            popup.ResolveAnchorBounds(), new Rect(0, 0, 500, 500), contentRoot.Children[0].MeasuredSize, null);
        Assert.Equal(32, rect.Y);

        Click(processor, root, new Point(50, 16));
        scheduler.RunFrame();
        Layout(root);
        Assert.Empty(contentRoot.Children);

        Click(processor, root, new Point(50, 16));
        scheduler.RunFrame();
        Layout(root);
        Assert.Single(contentRoot.Children);

        // 外点关闭在呈现器模式下由轻Dismiss转 RequestDismiss 承接（Core 内容外按下已覆盖指针路径）。
        popup.ContentRoot.RequestDismiss();
        scheduler.RunFrame();
        Assert.Empty(contentRoot.Children);
    }

    [Fact]
    public async Task Tooltip_Shows_After_Hover_Delay_And_Hides_On_Leave()
    {
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new TooltipHost(), new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();
        var popup = FindPopupAnchor(root);
        var contentRoot = popup.ContentRoot!;
        Assert.Empty(contentRoot.Children);

        // 悬停进入（Move 合成 Enter）。
        Send(processor, root, PointerEventType.Move, new Point(50, 16), PointerButtons.None);

        // 延迟未满（150ms < 300ms）：不显示。
        for (var i = 0; i < 3; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(1);
        }
        scheduler.RunFrame();
        Assert.Empty(contentRoot.Children);

        // 延迟满后显示。
        await AdvanceClockUntil(clock, () =>
        {
            scheduler.RunFrame();
            return contentRoot.Children.Count > 0;
        });
        Assert.Single(contentRoot.Children);

        // ToolTip 面同通用浮层基线带 Medium 阴影：外层装饰 Padding 与 DecorationInsets 声明一致，
        // 面板本体挂 DropShadow（无阴影时浮层贴在桌面上无层次，用户实测）。
        Assert.Equal(ThemeShadow.MediumExtent, popup.State.DecorationInsets);
        var decorated = contentRoot.Children[0];
        Assert.Equal(
            ThemeShadow.MediumExtent,
            decorated.Modifiers.Find<PaddingModifierNode>()?.Insets);
        var presenter = decorated.Children[0];
        Assert.NotNull(presenter.Modifiers.Find<DropShadow>());

        // WinUI 模板对照：DefaultToolTipStyle（CommonStyles/ToolTip_themeresources.xaml，
        // WASDK shipped generic.xaml 同源）设 CornerRadius={ThemeResource ControlCornerRadius}
        // 且模板绑定到 ContentPresenter，Padding={StaticResource ToolTipBorderPadding}=(9,6,9,8)；
        // generic_perf2026.xaml 里的内联旧样式无 CornerRadius 绑定，不是 shipped 运行时口径。
        var presenterClip = presenter.Modifiers.Find<Clip>();
        Assert.NotNull(presenterClip);
        Assert.Equal(UiTheme.ControlCornerRadius, presenterClip!.Radius.TopLeft);
        Assert.Equal(
            new Thickness(9, 6, 9, 8),
            presenter.Modifiers.Find<PaddingModifierNode>()?.Insets);

        // 离开隐藏。
        Send(processor, root, PointerEventType.Move, new Point(300, 300), PointerButtons.None);
        scheduler.RunFrame();
        Assert.Empty(contentRoot.Children);
    }

    static async Task AdvanceClockUntil(ManualFrameClock clock, Func<bool> isDone)
    {
        for (var i = 0; i < 40 && !isDone(); i++)
        {
            clock.Advance(50_000_000);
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

    static void Click(PointerInputEventProcessor processor, Node root, Point position)
    {
        Send(processor, root, PointerEventType.Press, position, PointerButtons.Primary);
        Send(processor, root, PointerEventType.Release, position, PointerButtons.Primary);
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

    private sealed record FlyoutHost : Element, IComposableElement, IHasDelegatesElement
    {

        public override Element? Render(RenderContext ctx) =>
            new Flyout(
                new Box {
                    Modifier = new SizeElement(100, 32),
                    Children = new Element[] { new Text { Value = "锚点" } }},
                new Box {
                    Modifier = new SizeElement(80, 40),
                    Children = new Element[] { new Text { Value = "浮层内容" } }});
    }

    private sealed record TooltipHost : Element, IComposableElement, IHasDelegatesElement
    {

        public override Element? Render(RenderContext ctx) =>
            new Tooltip(
                new Box {
                    Modifier = new SizeElement(100, 32),
                    Children = new Element[] { new Text { Value = "悬停此处" } }},
                "提示文本",
                InitialDelayMillis: 300);
    }
}
