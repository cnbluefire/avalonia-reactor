using System;
using System.Linq;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>声明层下拉菜单：合成浮层、菜单项点击选值并关闭。</summary>
public sealed class DropdownTests
{
    private static string? Choice;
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

        var dropdown = Find<DropdownMenuNode>(root);
        var popup = FindPopupAnchor(root);
        var contentRoot = popup.ContentRoot!;
        Assert.NotNull(popup.Host);
        Assert.Single(contentRoot.Children);
        LayoutPopup(contentRoot);
        var panel = Assert.IsType<ContainerNode>(contentRoot.Children[0]);

        // 菜单项是组件元素：面板直接子层是组件包装节点，组装根在其下——按子树数菜单项状态持有者。
        static int CountMenuItems(Node node) =>
            (node.Modifiers.Find<KeyActivateModifierNode>()?.Holder is DropdownMenuItemComponent ? 1 : 0) +
            node.Children.Sum(CountMenuItems);

        Assert.Equal(2, CountMenuItems(panel));

        // 锚点高 32，菜单居其下方（摆放计算断言）；点击走弹窗树内第一项实际位置。
        var rect = popup.ComputePlacement(
            popup.ResolveAnchorBounds(), new Rect(0, 0, 500, 500), panel.MeasuredSize, null);
        Assert.Equal(32, rect.Y);
        var processor = new PointerInputEventProcessor();
        var firstItem = Find<ScrollNode>(contentRoot).Children[0].Children[0];
        Send(processor, contentRoot, PointerEventType.Press, CenterOf(firstItem));
        Send(processor, contentRoot, PointerEventType.Release, CenterOf(firstItem));
        scheduler.RunFrame();

        Assert.Equal("甲", DropdownComponent.Choice);
        Assert.Empty(contentRoot.Children);
    }

    [Fact]
    public void Exposed_Item_Click_Selects_Value_And_Closes()
    {
        Choice = null;
        var scheduler = new ManualRecomposerScheduler();
        var component = new ExposedComponent();
        using var engine = new ComponentEngine(
            component, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        // 点锚点展开（状态翻转后需再量测让浮层落位）。
        var processor = new PointerInputEventProcessor();
        Send(processor, root, PointerEventType.Press, new Point(100, 16));
        Send(processor, root, PointerEventType.Release, new Point(100, 16));
        scheduler.RunFrame();
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var popup = FindPopupAnchor(root);
        var contentRoot = popup.ContentRoot!;
        Assert.Single(contentRoot.Children);
        LayoutPopup(contentRoot);

        // 第二项中心在弹窗树内按实际位置取（宿主系锚点下沿 32 + 项高累计的等价位置）。
        var items = Find<ScrollNode>(contentRoot).Children[0].Children;
        Send(processor, contentRoot, PointerEventType.Press, CenterOf(items[1]));
        Send(processor, contentRoot, PointerEventType.Release, CenterOf(items[1]));
        scheduler.RunFrame();

        Assert.Equal("乙", Choice);
        Assert.Empty(contentRoot.Children);
        Assert.Equal("乙", Find<ExposedDropdownAnchorNode>(root).Text);
    }

    [Fact]
    public void Editable_Typing_Filters_Options_And_Enter_Submits_First_Match()
    {
        Choice = null;
        var scheduler = new ManualRecomposerScheduler();
        var component = new EditableComponent();
        using var engine = new ComponentEngine(
            component, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var owner = new FocusOwner(root);
        var field = Find<TextFieldNode>(root);
        Assert.True(owner.RequestFocus(field.Modifiers.Find<Focusable>()!));

        // 输入 "苹"：过滤后菜单只剩「苹果」；Enter 提交首项并关闭。
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Unknown, KeyEventType.KeyDown, text: "苹")));
        scheduler.RunFrame();
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
        scheduler.RunFrame();

        Assert.Equal("苹果", Choice);
        Assert.Empty(FindPopupAnchor(root).ContentRoot!.Children);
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
        Assert.Equal("2026-12-20", Find<ExposedDropdownAnchorNode>(root).Text);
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
        Assert.Equal("11:30", Find<ExposedDropdownAnchorNode>(root).Text);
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

    private sealed class TimePickerComponent : Component
    {
        public override Element Render()
        {
            var (open, setOpen) = UseState(false);
            var (value, setValue) = UseState(new TimeOnly(10, 30));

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

    private sealed class DatePickerComponent : Component
    {
        public override Element Render()
        {
            var (open, setOpen) = UseState(false);
            var (selected, setSelected) = UseState<DateOnly?>(new DateOnly(2026, 12, 15));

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

    private sealed class EditableComponent : Component
    {
        public override Element Render()
        {
            var (open, setOpen) = UseState(false);
            var (value, setValue) = UseState("");

            return new EditableExposedDropdownElement
            {
                Value = value,
                OnValueChange = v =>
                {
                    setValue(v);
                    setOpen(true);
                },
                Expanded = open,
                OnToggleExpand = () => setOpen(!open),
                Options = new[] { "香蕉", "苹果", "樱桃" },
                OnSelect = option =>
                {
                    Choice = option;
                    setValue(option);
                    setOpen(false);
                },
                OnDismissRequest = () => setOpen(false),
            };
        }
    }

    private sealed class ExposedComponent : Component
    {
        public override Element Render()
        {
            var (open, setOpen) = UseState(false);
            var (value, setValue) = UseState("未选择");

            return new ExposedDropdownElement
            {
                Value = value,
                Expanded = open,
                OnToggleExpand = () => setOpen(!open),
                Options = new[] { "甲", "乙" },
                OnSelect = option =>
                {
                    Choice = option;
                    setValue(option);
                    setOpen(false);
                },
                OnDismissRequest = () => setOpen(false),
            };
        }
    }

    private sealed class DropdownComponent : Component
    {
        public static string? Choice;

        public override Element Render()
        {
            var (open, setOpen) = UseState(true);

            void Pick(string value)
            {
                Choice = value;
                setOpen(false);
            }

            return new DropdownMenuElement
            {
                Expanded = open,
                OnDismissRequest = () => setOpen(false),
                Anchor = new ContainerElement
                {
                    Layout = LayoutKind.Box,
                    Modifier = new SizeElement(100, 32),
                    Children = new Element[] { new TextElement { Text = "锚点" } },
                },
                Items = new Element[]
                {
                    DropdownMenuItem(
                        () => Pick("甲"), true,
                        new TextElement { Text = "甲" }),
                    DropdownMenuItem(
                        () => Pick("乙"), true,
                        new TextElement { Text = "乙" }),
                },
            };
        }
    }
}
