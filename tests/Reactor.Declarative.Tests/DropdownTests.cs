using System;
using System.Linq;
using Reactor.Core;
using Reactor.Declarative;
using Reactor.Declarative.Controls;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>声明层下拉菜单：合成浮层、菜单项点击选值并关闭。</summary>
public sealed class DropdownTests
{
    [Fact]
    public void Menu_Item_Click_Selects_And_Closes_Menu()
    {
        var scheduler = new ManualRecomposerScheduler();
        var component = new DropdownComponent();
        using var engine = new ComponentEngine(
            component, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var popup = FindPopupAnchor(root);
        var contentRoot = popup.ContentRoot!;
        Assert.NotNull(popup.Host);
        Assert.Single(contentRoot.Children);
        LayoutPopup(contentRoot);
        var panel = Assert.IsType<ContainerNode>(contentRoot.Children[0]);

        // 菜单项是组件元素：面板直接子层是组件包装节点，组装根在其下——按子树数菜单项状态持有者。
        static int CountMenuItems(Node node) =>
            ((node.Modifiers.Find<KeyActivateModifierNode>()?.Holder is ControlRenders.DropdownMenuItemSlot) ? 1 : 0) +
            node.Children.Sum(CountMenuItems);

        Assert.Equal(2, CountMenuItems(panel));

        // 锚点高 32，菜单居其下方（摆放计算断言）；点击走弹窗树内第一项实际位置。
        var rect = popup.ComputePlacement(
            popup.ResolveAnchorBounds(), new Rect(0, 0, 500, 500), panel.MeasuredSize, null);
        Assert.Equal(32, rect.Y);
        var processor = new PointerInputEventProcessor();
        var firstItem = FindMenuItemHost(panel);
        Send(processor, contentRoot, PointerEventType.Press, CenterOf(firstItem));
        Send(processor, contentRoot, PointerEventType.Release, CenterOf(firstItem));
        scheduler.RunFrame();

        Assert.Equal("甲", DropdownComponent.Choice);
        Assert.Empty(contentRoot.Children);
    }

    /// <summary>DatePicker 飞层（轮选）：滚轮改待选日不提交不关闭，Accept 才回调日期并关闭（WinUI 语义）。</summary>
    [Fact]
    public void DatePicker_WheelStep_ThenAccept_CommitsAndCloses()
    {
        PickedDate = null;
        var scheduler = new ManualRecomposerScheduler();
        var component = new DatePickerComponent();
        using var engine = new ComponentEngine(
            component, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(600, 600), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        // 点选择头展开双钮飞层（状态翻转后需再量测让浮层落位）。
        var processor = new PointerInputEventProcessor();
        Send(processor, root, PointerEventType.Press, new Point(100, 16));
        Send(processor, root, PointerEventType.Release, new Point(100, 16));
        scheduler.RunFrame();
        root.Measure(Constraints.Loose(600, 600), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var popup = FindPopupAnchor(root);
        var contentRoot = popup.ContentRoot!;
        Assert.Single(contentRoot.Children);
        LayoutPopup(contentRoot, 600);
        var panel = Find<DateTimeFlyoutPanelNode>(contentRoot);
        Assert.Equal(296, panel.Size.Width, 1);
        Assert.Equal(283, panel.Size.Height, 1);

        // 悬停日列滚轮 +1（15→16）：只改待选值——不回调、飞层不关。
        var dayCenter = new Point(panel.Position.X + 40, panel.Position.Y + 121);
        Send(processor, contentRoot, PointerEventType.Move, dayCenter);
        SendWheel(processor, contentRoot, dayCenter, new Point(0, -1));
        scheduler.RunFrame();
        Assert.Null(PickedDate);
        Assert.Single(contentRoot.Children);

        // Accept 区（双钮行左半）点击：提交待选日期并关闭，头部分段随之更新。
        var acceptCenter = new Point(panel.Position.X + 74, panel.Position.Y + 241 + 20);
        Send(processor, contentRoot, PointerEventType.Press, acceptCenter);
        Send(processor, contentRoot, PointerEventType.Release, acceptCenter);
        scheduler.RunFrame();

        Assert.Equal(new DateOnly(2026, 12, 16), PickedDate);
        Assert.Empty(contentRoot.Children);
        Assert.Equal(new[] { "16", "December", "2026" }, HeaderSegments(root));
    }

    /// <summary>DatePicker 头默认宽与飞层放置（模板值）：控件默认 HorizontalAlignment=Left、FlyoutButton
    /// MinWidth 296 / MaxWidth 456（DatePickerThemeMin/MaxWidth）——宽槽（700）下头仍按默认宽 296 左对齐、
    /// 不拉伸；飞层重叠偏移 OffsetY=-137 使高亮带中心与头中心对齐（ComboBox 式展开），
    /// 且不再叠加呈现器整板入场滑动（展开动画由面板进度驱动，EntranceSlide=false）。</summary>
    [Fact]
    public void DatePicker_DefaultWidth296_AndFlyoutOverlapOffset()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new WideDatePickerHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(800, 600), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var popup = FindPopupAnchor(root);
        Assert.Equal(296, popup.Host!.ArrangedSize.Width, 1);
        Assert.Equal(-137, popup.State.OffsetY, 0.01);
        Assert.False(popup.State.EntranceSlide);
    }

    /// <summary>飞层面板宽跟随本体实际宽（WinUI DatePickerFlyout 代码：presenter Width/MinWidth = FlyoutButton ActualWidth）：
    /// 头显式宽 456 时打开的飞层面板也应为 456（列宽随之按星分配），不再恒定模板宽 296。</summary>
    [Fact]
    public void DatePicker_OpenedFlyout_WidthFollowsExplicitHeaderWidth()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new ExplicitWidthDatePickerHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(800, 600), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
        // 先绘制一帧捕获头实际宽（槽位 LastWidth），再点开。
        root.Draw(new DrawList(), new DrawContext());
        var popup0 = FindPopupAnchor(root);
        Assert.Equal(456, popup0.Host!.ArrangedSize.Width, 1);

        var processor = new PointerInputEventProcessor();
        Send(processor, root, PointerEventType.Press, new Point(100, 16));
        Send(processor, root, PointerEventType.Release, new Point(100, 16));
        scheduler.RunFrame();
        root.Measure(Constraints.Loose(800, 600), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var popup = FindPopupAnchor(root);
        var contentRoot = popup.ContentRoot!;
        Assert.Single(contentRoot.Children);
        LayoutPopup(contentRoot, 800);
        var panel = Find<DateTimeFlyoutPanelNode>(contentRoot);
        Assert.Equal(456, panel.MeasuredSize.Width, 1);
    }

    /// <summary>展开动画与 ComboBox 共用 SplitClipState 组件：装饰层挂 CustomDraw(SyncClip) 写
    /// Clip.Insets（与 ComboBox 同一落点与动画，含退场淡出），面板本体挂 ShadowFade 延迟淡入阴影；
    /// 起始裁剪高为闭合比 0.5×装饰层高、远小于整层高（背景/阴影/内容同窗揭示）。</summary>
    [Fact]
    public void DatePicker_Flyout_UsesSplitClipOnDecoratedLayer()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new WideDatePickerHost(), new FixedTextShaper(), scheduler: scheduler,
            frameClock: new ManualFrameClock());
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(800, 600), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
        root.Draw(new DrawList(), new DrawContext());

        var processor = new PointerInputEventProcessor();
        Send(processor, root, PointerEventType.Press, new Point(100, 16));
        Send(processor, root, PointerEventType.Release, new Point(100, 16));
        scheduler.RunFrame();
        root.Measure(Constraints.Loose(800, 600), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var popup = FindPopupAnchor(root);
        var contentRoot = popup.ContentRoot!;
        var decorated = contentRoot.Children[0];
        var panelBody = decorated.Children[0];

        // 装饰层：SyncClip 自定义绘制在最前 + Clip 节点（Insets 落点）——与 ComboBox 同一形态。
        var first = System.Linq.Enumerable.First(decorated.Modifiers);
        var firstDraw = Assert.IsType<CustomDrawModifierNode>(first);
        Assert.IsType<SplitClipState>(firstDraw.Holder);
        Assert.NotNull(decorated.Modifiers.Find<Clip>());

        // 面板本体：ShadowFade 自定义绘制在链首（DropShadow 之前），本体不再挂动画裁剪。
        var panelFirst = System.Linq.Enumerable.First(panelBody.Modifiers);
        var panelFirstDraw = Assert.IsType<CustomDrawModifierNode>(panelFirst);
        Assert.IsType<ShadowFadeState>(panelFirstDraw.Holder);
        Assert.IsType<DropShadow>(System.Linq.Enumerable.ElementAt(panelBody.Modifiers, 1));

        // 刚打开（进度≈0）：装饰层首个 PushClip 高应为闭合比 0.5×层高（背景/阴影/内容一同被裁）。
        LayoutPopup(contentRoot, 800);
        var list = new DrawList();
        decorated.Draw(list, new DrawContext());
        var firstClip = list.Ops.OfType<PushClipOp>().FirstOrDefault();
        Assert.NotNull(firstClip);
        Assert.True(Math.Abs(firstClip!.Rect.Height - decorated.ArrangedSize.Height / 2) < 2,
            $"展开起始裁剪高应≈闭合比 0.5×层高，实际 {firstClip.Rect.Height:0} decorated={decorated.ArrangedSize.Height:0}");
    }

    /// <summary>CalendarDatePicker 本体默认宽：模板无 MinWidth/Width 定值且 HorizontalAlignment=Left，
    /// 默认按内容宽（日期文本 + 32 列），不再是旧 200 定宽、也不拉满父宽。</summary>
    [Fact]
    public void CalendarDatePicker_DefaultWidth_IsContentSized()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new CalendarDatePickerComponent(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(600, 600), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var popup = FindPopupAnchor(root);
        var hostWidth = popup.Host!.ArrangedSize.Width;
        Assert.True(hostWidth > 80 && hostWidth < 200,
            $"CalendarDatePicker 默认宽应为内容宽（>80 且 <200），实际 {hostWidth:0}");
    }

    /// <summary>TimePicker 连续切换：滚轮连步进时分不关闭、不提前回调，Accept 才提交一次（修复点一下即消失）。</summary>
    [Fact]
    public void TimePicker_WheelStepsContinuously_ThenAcceptCommits()
    {
        PickedTime = null;
        var scheduler = new ManualRecomposerScheduler();
        var component = new TimePickerComponent();
        using var engine = new ComponentEngine(
            component, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(600, 600), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        // 点选择头展开面板（状态翻转后需再量测让浮层落位）。
        var processor = new PointerInputEventProcessor();
        Send(processor, root, PointerEventType.Press, new Point(100, 16));
        Send(processor, root, PointerEventType.Release, new Point(100, 16));
        scheduler.RunFrame();
        root.Measure(Constraints.Loose(600, 600), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var popup = FindPopupAnchor(root);
        var contentRoot = popup.ContentRoot!;
        Assert.Single(contentRoot.Children);
        LayoutPopup(contentRoot, 600);
        var panel = Find<DateTimeFlyoutPanelNode>(contentRoot);
        Assert.Equal(242, panel.Size.Width, 1);

        // 时列连滚两格（10→11→12）：两步都不关、不回调。
        var hourCenter = new Point(panel.Position.X + 41, panel.Position.Y + 121);
        Send(processor, contentRoot, PointerEventType.Move, hourCenter);
        SendWheel(processor, contentRoot, hourCenter, new Point(0, -1));
        scheduler.RunFrame();
        Assert.Null(PickedTime);
        Assert.Single(contentRoot.Children);

        SendWheel(processor, contentRoot, hourCenter, new Point(0, -1));
        scheduler.RunFrame();
        Assert.Null(PickedTime);
        Assert.Single(contentRoot.Children);

        // Accept：一次提交（12 AM = 0:30，时列回绕到 12、AM/PM 列未动）并关闭。
        var acceptCenter = new Point(panel.Position.X + 60, panel.Position.Y + 241 + 20);
        Send(processor, contentRoot, PointerEventType.Press, acceptCenter);
        Send(processor, contentRoot, PointerEventType.Release, acceptCenter);
        scheduler.RunFrame();

        Assert.Equal(new TimeOnly(0, 30), PickedTime);
        Assert.Empty(contentRoot.Children);
        Assert.Equal(new[] { "12", "30", "AM" }, HeaderSegments(root));
    }

    static void SendWheel(PointerInputEventProcessor processor, Node root, Point position, Point delta)
    {
        var change = new PointerInputChange(
            7, position, position,
            pressed: false, previousPressed: false, scrollDelta: delta);
        processor.Process(root, new PointerEvent(PointerEventType.Scroll, new[] { change }));
    }

    /// <summary>上下箭头语义（WinUI LoopingSelector 原生）：顶部▲（EDDB）→ SelectPreviousItem、
    /// 底部▼（EDDC）→ SelectNextItem——箭头指向待选中的项所在方向，不是滚动方向。</summary>
    [Fact]
    public void TimePicker_Arrows_SelectByDirection()
    {
        PickedTime = null;
        var scheduler = new ManualRecomposerScheduler();
        var component = new TimePickerComponent();
        using var engine = new ComponentEngine(
            component, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(600, 600), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var processor = new PointerInputEventProcessor();
        Send(processor, root, PointerEventType.Press, new Point(100, 16));
        Send(processor, root, PointerEventType.Release, new Point(100, 16));
        scheduler.RunFrame();
        root.Measure(Constraints.Loose(600, 600), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var contentRoot = FindPopupAnchor(root).ContentRoot!;
        Assert.Single(contentRoot.Children);
        LayoutPopup(contentRoot, 600);
        var panel = Find<DateTimeFlyoutPanelNode>(contentRoot);

        var hourX = panel.Position.X + 41;
        // 顶部▲：选上一项（10→9）。
        var upCenter = new Point(hourX, panel.Position.Y + 18);
        Send(processor, contentRoot, PointerEventType.Move, upCenter);
        Send(processor, contentRoot, PointerEventType.Press, upCenter);
        Send(processor, contentRoot, PointerEventType.Release, upCenter);
        scheduler.RunFrame();
        Assert.Null(PickedTime);

        // 底部▼ 两次：选下一项（9→10→11）。
        var downCenter = new Point(hourX, panel.Position.Y + 224);
        Send(processor, contentRoot, PointerEventType.Move, downCenter);
        Send(processor, contentRoot, PointerEventType.Press, downCenter);
        Send(processor, contentRoot, PointerEventType.Release, downCenter);
        scheduler.RunFrame();
        Send(processor, contentRoot, PointerEventType.Press, downCenter);
        Send(processor, contentRoot, PointerEventType.Release, downCenter);
        scheduler.RunFrame();
        Assert.Null(PickedTime);
        Assert.Single(contentRoot.Children);

        var acceptCenter = new Point(panel.Position.X + 60, panel.Position.Y + 241 + 20);
        Send(processor, contentRoot, PointerEventType.Press, acceptCenter);
        Send(processor, contentRoot, PointerEventType.Release, acceptCenter);
        scheduler.RunFrame();

        Assert.Equal(new TimeOnly(11, 30), PickedTime);
        Assert.Equal(new[] { "11", "30", "AM" }, HeaderSegments(root));
    }

    static void LayoutPopup(Node contentRoot, double size = 500)
    {
        contentRoot.Measure(Constraints.Loose(size, size), new MeasureContext());
        contentRoot.Place(Point.Zero, new PlacementContext());
    }

    static Point CenterOf(Node node) =>
        new(node.Position.X + node.Size.Width / 2, node.Position.Y + node.Size.Height / 2);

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


    /// <summary>当前选择头分段文本（锚点子树内全部 TextNode 文本，按树序）。</summary>
    static string[] HeaderSegments(Node root)
    {
        var texts = new List<string>();
        void Walk(Node node)
        {
            if (node is TextNode text)
                texts.Add(text.Text);
            foreach (var child in node.Children)
                Walk(child);
        }

        Walk(FindPopupAnchor(root).Host!);
        return texts.ToArray();
    }

    static Node FindMenuItemHost(Node node)
    {
        if (node.Modifiers.Find<KeyActivateModifierNode>()?.Holder is ControlRenders.DropdownMenuItemSlot)
            return node;

        foreach (var child in node.Children)
        {
            try { return FindMenuItemHost(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("未找到菜单项宿主。");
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

    private static DateOnly? PickedDate;
    private static TimeOnly? PickedTime;

    private sealed record TimePickerComponent : Element, IComposableElement, IHasDelegatesElement
    {

        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(false);
            var (value, setValue) = ctx.UseState(new TimeOnly(10, 30));

            return new TimePicker(value, open, () => setOpen(!open), picked =>
                {
                    PickedTime = picked;
                    setValue(picked);
                    setOpen(false);
                },
                OnDismissRequest: () => setOpen(false),
                MinuteStep: 15);
        }
    }

    private sealed record CalendarDatePickerComponent : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(false);
            var (selected, setSelected) = ctx.UseState<DateOnly?>(new DateOnly(2026, 12, 15));
            return new CalendarDatePicker(selected, open, () => setOpen(!open), date =>
                {
                    setSelected(date);
                    setOpen(false);
                },
                Today: new DateOnly(2026, 12, 10),
                Placeholder: "选择日期");
        }
    }

    private sealed record ExplicitWidthDatePickerHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(false);
            var (selected, setSelected) = ctx.UseState<DateOnly?>(new DateOnly(2026, 12, 15));
            return new DatePicker(selected, open, () => setOpen(!open), date =>
                {
                    setSelected(date);
                    setOpen(false);
                },
                Today: new DateOnly(2026, 12, 10),
                Placeholder: "选择日期",
                Width: 456);
        }
    }

    private sealed record WideDatePickerHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(false);
            var (selected, setSelected) = ctx.UseState<DateOnly?>(new DateOnly(2026, 12, 15));
            return new Box {
                Modifier = Modifier.Empty.Then(new SizeElement(700, 120)),
                Children = new Element[]
                {
                    new DatePicker(selected, open, () => setOpen(!open), date =>
                        {
                            setSelected(date);
                            setOpen(false);
                        },
                        Today: new DateOnly(2026, 12, 10),
                        Placeholder: "选择日期"),
                }};
        }
    }

    private sealed record DatePickerComponent : Element, IComposableElement, IHasDelegatesElement
    {

        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(false);
            var (selected, setSelected) = ctx.UseState<DateOnly?>(new DateOnly(2026, 12, 15));

            return new DatePicker(selected, open, () => setOpen(!open), date =>
                {
                    PickedDate = date;
                    setSelected(date);
                    setOpen(false);
                },
                OnDismissRequest: () => setOpen(false),
                Today: new DateOnly(2026, 12, 10),
                Placeholder: "选择日期");
        }
    }
    private sealed record DropdownComponent : Element, IComposableElement, IHasDelegatesElement
    {
        public static string? Choice;


        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(true);

            void Pick(string value)
            {
                Choice = value;
                setOpen(false);
            }

            var panel = new Box {
                Children = new Element[]
                {
                    new Box {
                        Modifier = new BackgroundElement(ThemeAmbient.Peek.SolidBackgroundFillColorQuarternary)
                            .Then(new BorderElement(ThemeAmbient.Peek.CardStrokeColorDefault, 1))
                            .Then(new ClipElement(radius: CornerRadius.All(8))),
                        Children = new Element[]
                        {
                            new Column {
                                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                                Children = new Element[]
                                {
                                    new DropdownMenuItem(() => Pick("甲"), Enabled: true, LeadingIcon: new Text { Value = "甲" }, Children: new Element[] { }),
                                    new DropdownMenuItem(() => Pick("乙"), Enabled: true, LeadingIcon: new Text { Value = "乙" }, Children: new Element[] { }),
                                }}.Padding(new Thickness(0, 2, 0, 2)),
                        }},
                }}.Padding(ThemeShadow.MediumExtent);

            return new Box {
                Modifier = new PopupFocusBridgeElement(FocusFirstMenuItem)
                    .Then(new PopupAnchorElement
                    {
                        Content = panel,
                        IsOpen = open,
                        PlacementMode = FlyoutPlacementMode.Top,
                        DecorationInsets = ThemeShadow.MediumExtent,
                        OnDismissRequest = () => setOpen(false),
                    })
                    .Then(new SizeElement(100, 32)),
                Children = new Element[] { new Text { Value = "锚点" } }};
        }

        static bool FocusFirstMenuItem(Node subtree)
        {
            foreach (var child in subtree.Children)
            {
                if ((child.Modifiers.Find<KeyActivateModifierNode>()?.Holder is ControlRenders.DropdownMenuItemSlot) &&
                    child.Modifiers.Find<Focusable>()!.RequestFocus())
                    return true;

                if (FocusFirstMenuItem(child))
                    return true;
            }

            return false;
        }
    }
}
