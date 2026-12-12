using System;
using System.Linq;
using Reactor.Core;
using Reactor.Declarative;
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
            ((node.Modifiers.Find<KeyActivateModifierNode>()?.Holder is Controls.DropdownMenuItemSlot) ? 1 : 0) +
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

    [Fact]
    public void DatePicker_Click_Cell_Selects_Date_And_Closes()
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

        // 点选择头展开月历（状态翻转后需再量测让浮层落位）。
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
        var grid = Find<CalendarGridNode>(contentRoot);
        Assert.Equal(42, grid.Children.Count);

        // 2026-12-20：月历行 2、列 6 的格子——按弹窗树内实际位置点击。
        var cell = grid.Children[2 * 7 + 6];
        Send(processor, contentRoot, PointerEventType.Press, CenterOf(cell));
        Send(processor, contentRoot, PointerEventType.Release, CenterOf(cell));
        scheduler.RunFrame();

        Assert.Equal(new DateOnly(2026, 12, 20), PickedDate);
        Assert.Empty(contentRoot.Children);
        Assert.Equal("2026-12-20", HeaderText(root));
    }

    [Fact]
    public void TimePicker_Step_Hour_Confirms_And_Closes()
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
        var panel = Find<TimePickerPanelNode>(contentRoot);
        Assert.Equal(2, panel.Children.Count);

        // 小时列上箭头：列节点自带指针处理（无子节点），按面板实际位置 + 内边距 12 + 列宽64/2、箭头高24/2 取点。
        var hourUp = new Point(panel.Position.X + 12 + 32, panel.Position.Y + 12 + 12);
        Send(processor, contentRoot, PointerEventType.Press, hourUp);
        Send(processor, contentRoot, PointerEventType.Release, hourUp);
        scheduler.RunFrame();

        Assert.Equal(new TimeOnly(11, 30), PickedTime);
        Assert.Empty(contentRoot.Children);
        Assert.Equal("11:30", HeaderText(root));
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


    /// <summary>当前选择头显示文本（头部合成后文本在锚点子树首个 TextNode）。</summary>
    static string HeaderText(Node root) =>
        Find<TextNode>(FindPopupAnchor(root).Host!).Text;

    static Node FindMenuItemHost(Node node)
    {
        if (node.Modifiers.Find<KeyActivateModifierNode>()?.Holder is Controls.DropdownMenuItemSlot)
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

    private sealed record TimePickerComponent : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(false);
            var (value, setValue) = ctx.UseState(new TimeOnly(10, 30));

            return new TimePickerElement
            {
                Value = value,
                Expanded = open,
                OnToggleExpand = () => setOpen(!open),
                OnValueChange = picked =>
                {
                    PickedTime = picked;
                    setValue(picked);
                    setOpen(false);
                },
                OnDismissRequest = () => setOpen(false),
                MinuteStep = 15,
            };
        }
    }

    private sealed record DatePickerComponent : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(false);
            var (selected, setSelected) = ctx.UseState<DateOnly?>(new DateOnly(2026, 12, 15));

            return new DatePickerElement
            {
                SelectedDate = selected,
                Expanded = open,
                OnToggleExpand = () => setOpen(!open),
                OnDateSelected = date =>
                {
                    PickedDate = date;
                    setSelected(date);
                    setOpen(false);
                },
                OnDismissRequest = () => setOpen(false),
                Today = new DateOnly(2026, 12, 10),
                Placeholder = "选择日期",
            };
        }
    }
    private sealed record DropdownComponent : Element
    {
        public static string? Choice;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(true);

            void Pick(string value)
            {
                Choice = value;
                setOpen(false);
            }

            var panel = new ContainerElement
            {
                Layout = LayoutKind.Box,
                Padding = PopupShadow.Insets,
                Children = new Element[]
                {
                    new ContainerElement
                    {
                        Layout = LayoutKind.Box,
                        Modifier = new BackgroundElement(ThemeAmbient.Peek.SolidBackgroundFillColorQuarternary)
                            .Then(new BorderElement(ThemeAmbient.Peek.CardStrokeColorDefault, 1))
                            .Then(new ClipElement(radius: CornerRadius.All(8))),
                        Children = new Element[]
                        {
                            new ContainerElement
                            {
                                Layout = LayoutKind.Column,
                                Padding = new Thickness(0, 2, 0, 2),
                                HorizontalAlignment = HorizontalAlignment.Stretch,
                                Children = new Element[]
                                {
                                    ctx.DropdownMenuItem(
                                        () => Pick("甲"), true,
                                        new TextElement { Text = "甲" }),
                                    ctx.DropdownMenuItem(
                                        () => Pick("乙"), true,
                                        new TextElement { Text = "乙" }),
                                },
                            },
                        },
                    },
                },
            };

            return new ContainerElement
            {
                Layout = LayoutKind.Box,
                Modifier = new PopupFocusBridgeElement(FocusFirstMenuItem)
                    .Then(new PopupAnchorElement
                    {
                        Content = panel,
                        IsOpen = open,
                        PlacementMode = FlyoutPlacementMode.Top,
                        DecorationInsets = PopupShadow.Insets,
                        OnDismissRequest = () => setOpen(false),
                    })
                    .Then(new SizeElement(100, 32)),
                Children = new Element[] { new TextElement { Text = "锚点" } },
            };
        }

        static bool FocusFirstMenuItem(Node subtree)
        {
            foreach (var child in subtree.Children)
            {
                if ((child.Modifiers.Find<KeyActivateModifierNode>()?.Holder is Controls.DropdownMenuItemSlot) &&
                    child.Modifiers.Find<Focusable>()!.RequestFocus())
                    return true;

                if (FocusFirstMenuItem(child))
                    return true;
            }

            return false;
        }
    }
}
