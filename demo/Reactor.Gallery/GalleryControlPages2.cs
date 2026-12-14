using System;
using System.Collections.Generic;
using Reactor.Core;
using Reactor.Declarative;
using Controls = Reactor.Declarative.Controls;

namespace Reactor.Gallery;

/// <summary>单控件页（§7.4 两级重构自分类页逐节抽取）：每控件独立页 = 其样例状态钩子 + 原 Section 全文。</summary>
public static partial class GalleryPages
{
    [Composable]
    public static Element FlyoutControlPage_Render(RenderContext ctx)
    {
        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Flyout", 28, bold: true),
                        Muted("通用浮层：面板在锚点下方展开，外点关闭。"),
                    }},
                new Section(null, null,
            "new Controls.Flyout(\n    new Controls.Button(ButtonVariant.Outlined, () => { }, true, false, new Element[] { Text(\"浮层锚点\") }),\n    new Box {\n        Children = new Element[] { Text(\"Flyout 面板内容\") }}.Padding(new Thickness(14, 12, 14, 12)))",
            new Controls.Flyout(
                new Controls.Button(ButtonVariant.Outlined, () => { }, true, false, new Element[] { Txt("浮层锚点") }),
                new Box {
                    Children = new Element[] { Txt("Flyout 面板内容") }}.Padding(new Thickness(14, 12, 14, 12)))),
            }};
    }


    [Composable]
    public static Element TooltipControlPage_Render(RenderContext ctx)
    {
        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Tooltip", 28, bold: true),
                        Muted("悬停约半秒显示提示，移出即隐。"),
                    }},
                new Section(null, null,
            "new Controls.Tooltip(\n    new Box {\n        Modifier = Modifier.Empty\n            .Then(new SizeElement(160, 36))\n            .Then(new BackgroundElement(ThemeAmbient.Peek.SubtleFillColorSecondary))\n            .Then(new PaddingElement(new Thickness(12, 10, 12, 10))),\n        Children = new Element[] { Text(\"悬停此处\") }},\n    \"这是一个工具提示\")",
            new Controls.Tooltip(
                new Box {
                    Modifier = Modifier.Empty
                        .Then(new SizeElement(160, 36))
                        .Then(new BackgroundElement(ThemeAmbient.Peek.SubtleFillColorSecondary))
                        .Then(new PaddingElement(new Thickness(12, 10, 12, 10))),
                    Children = new Element[] { Txt("悬停此处") }},
                "这是一个工具提示")),
            }};
    }


    [Composable]
    public static Element PopupContainerControlPage_Render(RenderContext ctx)
    {
        var (popupOpen, setPopupOpen) = ctx.UseState(false);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("PopupContainer", 28, bold: true),
                        Muted("糖形态浮层：零尺寸占位锚在父级矩形，须置于 Box 包裹容器中与锚点内容同级。"),
                    }},
                new Section(null, null,
            "new Box {\n    Children = new Element[]\n    {\n        new Controls.Button(ButtonVariant.Outlined, () => setPopupOpen(!popupOpen), true, false, new Element[] { Text(popupOpen ? \"关闭浮层\" : \"打开浮层\") }),\n        new PopupContainer\n        {\n            IsOpen = popupOpen,\n            Content = new Box {\n                Children = new Element[] { Text(\"PopupContainer 面板\") }}.Padding(new Thickness(14, 12, 14, 12)),\n            OnDismissRequest = () => setPopupOpen(false),\n        },\n}}",
            new Box {
                Children = new Element[]
                {
                    new Controls.Button(ButtonVariant.Outlined, () => setPopupOpen(!popupOpen), true, false, new Element[] { Txt(popupOpen ? "关闭浮层" : "打开浮层") }),
                    new PopupContainer
                    {
                        IsOpen = popupOpen,
                        Content = new Box {
                            Children = new Element[] { Txt("PopupContainer 面板") }}.Padding(new Thickness(14, 12, 14, 12)),
                        OnDismissRequest = () => setPopupOpen(false),
                    },
                }}),
            }};
    }


    [Composable]
    public static Element ContentDialogControlPage_Render(RenderContext ctx)
    {
        var (dialogOpen, setDialogOpen) = ctx.UseState(false);
        var (dialogResult, setDialogResult) = ctx.UseState("未操作");

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("ContentDialog", 28, bold: true),
                        Muted("模态对话框：居中、焦点陷阱、主按钮为默认按钮（Enter 触发）、Esc 关闭。"),
                    }},
                new Section(null, null,
            "new Controls.Button(ButtonVariant.Filled, () => setDialogOpen(true), true, false, new Element[] { Text(\"打开对话框\") }),\nMuted($\"结果：{dialogResult}\"),\nnew Controls.ContentDialog(\n    IsOpen: dialogOpen,\n    Title: \"确认操作\",\n    Content: Text(\"内容区文本：是否继续此操作？\"),\n    PrimaryText: \"确定\",\n    OnPrimaryClick: () => setDialogResult(\"已确认\"),\n    SecondaryText: \"取消\",\n    OnSecondaryClick: () => setDialogResult(\"已取消\"),\n    CloseText: \"关闭\",\n    OnCloseRequest: () => setDialogOpen(false),\n    AnchorContent: Text(\"\"))",
            DemoRow(
                new Controls.Button(ButtonVariant.Filled, () => setDialogOpen(true), true, false, new Element[] { Txt("打开对话框") }),
                Muted($"结果：{dialogResult}"),
                new Controls.ContentDialog(
                    IsOpen: dialogOpen,
                    Title: "确认操作",
                    Content: Txt("内容区文本：是否继续此操作？"),
                    PrimaryText: "确定",
                    OnPrimaryClick: () => setDialogResult("已确认"),
                    SecondaryText: "取消",
                    OnSecondaryClick: () => setDialogResult("已取消"),
                    CloseText: "关闭",
                    OnCloseRequest: () => setDialogOpen(false),
                    AnchorContent: Txt("")))),
            }};
    }


    [Composable]
    public static Element TeachingTipControlPage_Render(RenderContext ctx)
    {
        var (tipOpen, setTipOpen) = ctx.UseState(false);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("TeachingTip", 28, bold: true),
                        Muted("锚点教学卡片：标题/副标题/内容/操作钮，关闭钮请求收起。"),
                    }},
                new Section(null, null,
            "new Controls.TeachingTip(\n    new Controls.Button(ButtonVariant.Outlined, () => setTipOpen(!tipOpen), true, false, new Element[] { Text(\"锚点按钮\") }),\n    \"教学提示\", \"副标题说明\", Text(\"这里是提示内容。\"),\n    IsOpen: tipOpen, OnCloseRequest: () => setTipOpen(false),\n    ActionText: \"知道了\", OnActionClick: () => setTipOpen(false))",
            new Controls.TeachingTip(
                new Controls.Button(ButtonVariant.Outlined, () => setTipOpen(!tipOpen), true, false, new Element[] { Txt("锚点按钮") }),
                "教学提示", "副标题说明", Txt("这里是提示内容。"),
                IsOpen: tipOpen, OnCloseRequest: () => setTipOpen(false),
                ActionText: "知道了", OnActionClick: () => setTipOpen(false))),
            }};
    }


    [Composable]
    public static Element CardControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 12; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Card", 28, bold: true),
                        Muted("卡面三变体：投影（Elevated）/ 填充（Filled）/ 描边（Outlined），可点击。"),
                    }},
                new Section(null, null,
            "new Controls.Card(CardVariant.Elevated, null, true, 16, new Element[] { Text(\"Elevated\") }),\nnew Controls.Card(CardVariant.Filled, null, true, 16, new Element[] { Text(\"Filled\") }),\nnew Controls.Card(CardVariant.Outlined, null, true, 16, new Element[] { Text(\"Outlined\") })",
            DemoRow(
                new Controls.Card(CardVariant.Elevated, null, true, 16, new Element[] { Txt("Elevated") }),
                new Controls.Card(CardVariant.Filled, null, true, 16, new Element[] { Txt("Filled") }),
                new Controls.Card(CardVariant.Outlined, null, true, 16, new Element[] { Txt("Outlined") }))),
            }};
    }


    [Composable]
    public static Element ExpanderControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 12; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        var (expanded, setExpanded) = ctx.UseState(false);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Expander", 28, bold: true),
                        Muted("标题行点按展开/收起内容区。"),
                    }},
                new Section(null, null,
            "new Controls.Expander(\"展开器标题\", Text(\"展开后的内容区\"), expanded, v => setExpanded(v))",
            new Controls.Expander("展开器标题", Txt("展开后的内容区"), expanded, v => setExpanded(v))),
            }};
    }


    [Composable]
    public static Element UniformGridControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 12; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("UniformGrid", 28, bold: true),
                        Muted("等分行列的均匀格子（列数可定，行自动均分）。"),
                    }},
                new Section(null, null,
            "new Controls.UniformGrid(new Element[]\n    {\n        Text(\"一\"), Text(\"二\"), Text(\"三\"), Text(\"四\"), Text(\"五\"), Text(\"六\"),\n    }, Columns: 3, Spacing: 6, Width: 420, Height: 120)",
            new Controls.UniformGrid(new Element[]
            {
                Txt("一"), Txt("二"), Txt("三"), Txt("四"), Txt("五"), Txt("六"),
            }, Columns: 3, Spacing: 6, Width: 420, Height: 120)),
            }};
    }


    [Composable]
    public static Element SplitViewControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 12; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        var (splitOpen, setSplitOpen) = ctx.UseState(true);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("SplitView", 28, bold: true),
                        Muted("窗格 + 内容拆分：紧凑内嵌（关时 48 推挤、开时全宽）；窗格内钮切换开合。"),
                    }},
                new Section(null, null,
            "new Controls.SplitView(\n    new Column {\n        Spacing = 8,\n        Children = new Element[]\n        {\n            Text(\"窗格内容\", bold: true),\n            new Controls.Button(ButtonVariant.Outlined, () => setSplitOpen(!splitOpen), true, false, new Element[] { Text(splitOpen ? \"收起窗格\" : \"展开窗格\") }),\n    }}.Padding(new Thickness(16, 16, 16, 16)),\n    Text(\"内容区（窗格开合时宽度变化）\"),\n    splitOpen,\n    PaneLength: 200, CompactPaneLength: 64,\n    DisplayMode: SplitViewDisplayMode.CompactInline).Size(560, 170)",
            new Controls.SplitView(
                new Column {
                    Spacing = 8,
                    Children = new Element[]
                    {
                        Txt("窗格内容", bold: true),
                        new Controls.Button(ButtonVariant.Outlined, () => setSplitOpen(!splitOpen), true, false, new Element[] { Txt(splitOpen ? "收起窗格" : "展开窗格") }),
                    }}.Padding(new Thickness(16, 16, 16, 16)),
                Txt("内容区（窗格开合时宽度变化）"),
                splitOpen,
                PaneLength: 200, CompactPaneLength: 64,
                DisplayMode: SplitViewDisplayMode.CompactInline).Size(560, 170)),
            }};
    }


    [Composable]
    public static Element TitleBarControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 12; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("TitleBar", 28, bold: true),
                        Muted("标题栏：窗格切换/返回钮 + 图标标题副标题 + 头内容 + 标题栏按钮（回调面）。"),
                    }},
                new Section(null, null,
            "new Controls.TitleBar(\"示例应用\", \"副标题说明\",\n    IsBackButtonVisible: true,\n    IsPaneToggleButtonVisible: true,\n    ShowCaptionButtons: true).Size(560, 48)",
            new Controls.TitleBar("示例应用", "副标题说明",
                IsBackButtonVisible: true,
                IsPaneToggleButtonVisible: true,
                ShowCaptionButtons: true).Size(560, 48)),
            }};
    }


    [Composable]
    public static Element DividerControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 12; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Divider", 28, bold: true),
                        Muted("水平/垂直分割线（主题分隔色）。"),
                    }},
                new Section(null, null,
            "new Column {\n    Spacing = 4,\n    Children = new Element[]\n    {\n        Text(\"上方\"),\n        new Controls.Divider(),\n        Text(\"下方\"),\n}}",
            new Column {
                Spacing = 4,
                Children = new Element[]
                {
                    Txt("上方"),
                    new Controls.Divider(),
                    Txt("下方"),
                }}),
            }};
    }


    [Composable]
    public static Element ShapesControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 12; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("几何形状（Shapes）", 28, bold: true),
                        Muted("矩形/椭圆/折线/多边形/路径：填写与描边走通用路径原语，无专属节点。"),
                    }},
                new Section(null, null,
            "new Controls.Rectangle(72, 48, Fill: Color.Hex(0x2E7D32))",
            DemoRow(
                new Controls.Rectangle(72, 48, Fill: Color.Hex(0x2E7D32)))),
                new Section(null, null,
            "new Controls.Ellipse(72, 48, Fill: Color.Hex(0x1565C0))",
            DemoRow(
                new Controls.Ellipse(72, 48, Fill: Color.Hex(0x1565C0)))),
                new Section(null, null,
            "new Controls.Polygon(\n    new Point[] { new(20, 44), new(40, 6), new(60, 44) },\n    Stroke: Color.Hex(0xEF6C00), StrokeWidth: 2)",
            DemoRow(
                new Controls.Polygon(
                    new Point[] { new(20, 44), new(40, 6), new(60, 44) },
                    Stroke: Color.Hex(0xEF6C00), StrokeWidth: 2))),
                new Section(null, null,
            "new Controls.Path(\"M4,44 L28,8 L52,44 L76,8\", 80, 48,\n    Stroke: Color.Hex(0x8E24AA), StrokeWidth: 2)",
            DemoRow(
                new Controls.Path("M4,44 L28,8 L52,44 L76,8", 80, 48,
                    Stroke: Color.Hex(0x8E24AA), StrokeWidth: 2))),
            }};
    }


    [Composable]
    public static Element PersonPictureControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 12; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("PersonPicture / Badge", 28, bold: true),
                        Muted("圆形头像（单字缩写）与徽章（圆点/计数胶囊）。"),
                    }},
                new Section(null, null,
            "new Controls.PersonPicture(\"A\", 44),\nnew Controls.PersonPicture(\"张\", 44, Color.Hex(0x6A1B9A)),\nnew Controls.Badge(),\nnew Controls.Badge(\"3\"),\nnew Controls.Badge(\"99\"),\nnew Controls.Badge(\"!\", Background: Color.Hex(0xEF6C00))",
            DemoRow(
                new Controls.PersonPicture("A", 44),
                new Controls.PersonPicture("张", 44, Color.Hex(0x6A1B9A)),
                new Controls.Badge(),
                new Controls.Badge("3"),
                new Controls.Badge("99"),
                new Controls.Badge("!", Background: Color.Hex(0xEF6C00)))),
            }};
    }


    [Composable]
    public static Element ScrollControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 12; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        var scrollState = ctx.UseMemo(() => new ScrollState());

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Scroll（ScrollView）", 28, bold: true),
                        Muted("可滚动视口与越界回弹，内容纵向排列。"),
                    }},
                new Section(null, null,
            "new Box {\n    Modifier = Modifier.Empty.Then(new SizeElement(220, 120)).Then(new ClipElement(radius: CornerRadius.All(8))),\n    Children = new Element[]\n    {\n        new Scroll\n        {\n            State = scrollState,\n            Children = new Element[]\n            {\n                new Column {\n                    Spacing = 6,\n                    Children = scrollTexts},\n            },\n        },\n}}",
            new Box {
                Modifier = Modifier.Empty.Then(new SizeElement(220, 120)).Then(new ClipElement(radius: CornerRadius.All(8))),
                Children = new Element[]
                {
                    new Scroll
                    {
                        State = scrollState,
                        Children = new Element[]
                        {
                            new Column {
                                Spacing = 6,
                                Children = scrollTexts},
                        },
                    },
                }}),
            }};
    }


    [Composable]
    public static Element LayoutBasicsControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 12; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Grid / Flex（基础布局）", 28, bold: true),
                        Muted("Grid 轨道（Auto/Star/Pixel）与 Flex 增长权重、Canvas 绝对定位。"),
                    }},
                new Section(null, null,
            "new Column {\n    Spacing = 8,\n    Children = new Element[]\n    {\n        new Grid {\n            ColumnDefinitions = new[] { GridTrack.Auto, GridTrack.Star(1), GridTrack.Star(2) },\n            RowDefinitions = new[] { GridTrack.Pixel(28), GridTrack.Pixel(28) },\n            Modifier = Modifier.Empty.Then(new SizeElement(360, 56)),\n            Children = new Element[]\n            {\n                GridCellBox(\"A\", 0, 0), GridCellBox(\"B\", 0, 1), GridCellBox(\"C\", 0, 2),\n                GridCellBox(\"D\", 1, 0), GridCellBox(\"E\", 1, 1), GridCellBox(\"F\", 1, 2),\n        }},\n        new FlexBox {\n            FlexDirection = FlexDirection.Row,\n            Modifier = Modifier.Empty.Then(new SizeElement(360, 32)),\n            Children = new Element[]\n            {\n                FlexCellBox(\"Grow=1\", 1),\n                FlexCellBox(\"固定\", 0),\n                FlexCellBox(\"Grow=2\", 2),\n        }},\n}}",
            new Column {
                Spacing = 8,
                Children = new Element[]
                {
                    new Grid {
                        ColumnDefinitions = new[] { GridTrack.Auto, GridTrack.Star(1), GridTrack.Star(2) },
                        RowDefinitions = new[] { GridTrack.Pixel(28), GridTrack.Pixel(28) },
                        Modifier = Modifier.Empty.Then(new SizeElement(360, 56)),
                        Children = new Element[]
                        {
                            GridCellBox("A", 0, 0), GridCellBox("B", 0, 1), GridCellBox("C", 0, 2),
                            GridCellBox("D", 1, 0), GridCellBox("E", 1, 1), GridCellBox("F", 1, 2),
                        }},
                    new FlexBox {
                        FlexDirection = FlexDirection.Row,
                        Modifier = Modifier.Empty.Then(new SizeElement(360, 32)),
                        Children = new Element[]
                        {
                            FlexCellBox("Grow=1", 1),
                            FlexCellBox("固定", 0),
                            FlexCellBox("Grow=2", 2),
                        }},
                }}),
            }};
    }


    [Composable]
    public static Element ContextMenuControlPage_Render(RenderContext ctx)
    {
        var (ctxClicks, setCtxClicks) = ctx.UseState(0);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("ContextMenu（右键菜单）", 28, bold: true),
                        Muted("框内右键（松手）在点击点展开；级联子菜单悬停展开，深层项点击回写并整链关闭。"),
                    }},
                new Section(null, null,
            "new Controls.ContextMenu(\n    new Box {\n        HorizontalContentAlignment = HorizontalAlignment.Center,\n        VerticalContentAlignment = VerticalAlignment.Center,\n        Modifier = Modifier.Empty\n            .Then(new SizeElement(200, 100))\n            .Then(new BackgroundElement(ThemeAmbient.Peek.SubtleFillColorSecondary))\n            .Then(new ClipElement(radius: CornerRadius.All(6))),\n        Children = new Element[] { Text(\"右键此处\") }},\n    new Element[]\n    {\n        new Controls.DropdownMenuItem(() => setCtxClicks(ctxClicks + 1), true, Children: new Element[] { Text(\"计数 +1\") }, ShortcutText: \"Ctrl+1\"),\n        new Controls.DropdownMenuItem(() => setCtxClicks(0), true, Children: new Element[] { Text(\"清零\") }, ShortcutText: \"Ctrl+0\"),\n        new Controls.DropdownMenuItem(null, true, Children: new Element[] { Text(\"级联菜单\") }, SubmenuItems: new Element[]\n            {\n                new Controls.DropdownMenuItem(() => setCtxClicks(ctxClicks + 10), true, Children: new Element[] { Text(\"计数 +10\") }),\n                new Controls.DropdownMenuItem(() => setCtxClicks(ctxClicks + 100), true, Children: new Element[] { Text(\"计数 +100\") }),\n                new Controls.DropdownMenuItem(() => setCtxClicks(0), true, Children: new Element[] { Text(\"清零（深层）\") }),\n        }),\n}),\nMuted($\"已点 {ctxClicks} 次\")",
            DemoRow(
                new Controls.ContextMenu(
                    new Box {
                        HorizontalContentAlignment = HorizontalAlignment.Center,
                        VerticalContentAlignment = VerticalAlignment.Center,
                        Modifier = Modifier.Empty
                            .Then(new SizeElement(200, 100))
                            .Then(new BackgroundElement(ThemeAmbient.Peek.SubtleFillColorSecondary))
                            .Then(new ClipElement(radius: CornerRadius.All(6))),
                        Children = new Element[] { Txt("右键此处") }},
                    new Element[]
                    {
                        new Controls.DropdownMenuItem(() => setCtxClicks(ctxClicks + 1), true, Children: new Element[] { Txt("计数 +1") }, ShortcutText: "Ctrl+1"),
                        new Controls.DropdownMenuItem(() => setCtxClicks(0), true, Children: new Element[] { Txt("清零") }, ShortcutText: "Ctrl+0"),
                        new Controls.DropdownMenuItem(null, true, Children: new Element[] { Txt("级联菜单") }, SubmenuItems: new Element[]
                        {
                            new Controls.DropdownMenuItem(() => setCtxClicks(ctxClicks + 10), true, Children: new Element[] { Txt("计数 +10") }),
                            new Controls.DropdownMenuItem(() => setCtxClicks(ctxClicks + 100), true, Children: new Element[] { Txt("计数 +100") }),
                            new Controls.DropdownMenuItem(() => setCtxClicks(0), true, Children: new Element[] { Txt("清零（深层）") }),
                        }),
                    }),
                Muted($"已点 {ctxClicks} 次"))),
            }};
    }


    [Composable]
    public static Element DropdownMenuControlPage_Render(RenderContext ctx)
    {
        var (menuChoice, setMenuChoice) = ctx.UseState("未选择");

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("下拉菜单（锚点浮层）", 28, bold: true),
                        Muted("按钮展开菜单面板，选一项关闭；方向键/Space 可键盘选。"),
                    }},
                new Section(null, null,
            "new Controls.DropDownButton(Text(\"打开菜单\"), true, null, Children: new Element[] { new Column {\n            Children = new Element[]\n            {\n                new Controls.DropdownMenuItem(() => setMenuChoice(\"选项甲\"), true, Children: new Element[] { Text(\"选项甲\") }),\n                new Controls.DropdownMenuItem(() => setMenuChoice(\"选项乙\"), true, Children: new Element[] { Text(\"选项乙\") }),\n        }} }),\nMuted($\"选择：{menuChoice}\")",
            DemoRow(
                new Controls.DropDownButton(Txt("打开菜单"), true, null, Children: new Element[] { new Column {
                    Children = new Element[]
                    {
                        new Controls.DropdownMenuItem(() => setMenuChoice("选项甲"), true, Children: new Element[] { Txt("选项甲") }),
                        new Controls.DropdownMenuItem(() => setMenuChoice("选项乙"), true, Children: new Element[] { Txt("选项乙") }),
                    }} }),
                Muted($"选择：{menuChoice}"))),
            }};
    }


    [Composable]
    public static Element MenuBarControlPage_Render(RenderContext ctx)
    {
        var (menuChoice, setMenuChoice) = ctx.UseState("未选择");

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("MenuBar", 28, bold: true),
                        Muted("顶栏菜单（级联）：点顶层项展开下拉，带箭头的项悬停展开子菜单，选叶子回写并关闭。"),
                    }},
                new Section(null, null,
            "new Controls.MenuBar(new[]\n    {\n        new MenuBarItem(\"文件\", new[]\n            {\n                new MenuLeaf(\"新建\", () => setMenuChoice(\"新建\")),\n                new MenuLeaf(\"导出方式\", Submenu: new[]\n                    {\n                        new MenuLeaf(\"导出为文本\", () => setMenuChoice(\"导出为文本\")),\n                        new MenuLeaf(\"导出为 JSON\", () => setMenuChoice(\"导出为 JSON\")),\n                    }),\n                new MenuLeaf(\"退出\", () => setMenuChoice(\"退出\")),\n            }),\n        new MenuBarItem(\"编辑\", new[]\n            {\n                new MenuLeaf(\"复制\", () => setMenuChoice(\"复制\")),\n                new MenuLeaf(\"粘贴\", () => setMenuChoice(\"粘贴\")),\n                new MenuLeaf(\"字体\", Submenu: new[]\n                    {\n                        new MenuLeaf(\"放大\", () => setMenuChoice(\"放大\")),\n                        new MenuLeaf(\"缩小\", () => setMenuChoice(\"缩小\")),\n                    }),\n            }),\n}),\nMuted($\"菜单选择：{menuChoice}\")",
            DemoRow(
                new Controls.MenuBar(new[]
                {
                    new MenuBarItem("文件", new[]
                    {
                        new MenuLeaf("新建", () => setMenuChoice("新建")),
                        new MenuLeaf("导出方式", Submenu: new[]
                        {
                            new MenuLeaf("导出为文本", () => setMenuChoice("导出为文本")),
                            new MenuLeaf("导出为 JSON", () => setMenuChoice("导出为 JSON")),
                        }),
                        new MenuLeaf("退出", () => setMenuChoice("退出")),
                    }),
                    new MenuBarItem("编辑", new[]
                    {
                        new MenuLeaf("复制", () => setMenuChoice("复制")),
                        new MenuLeaf("粘贴", () => setMenuChoice("粘贴")),
                        new MenuLeaf("字体", Submenu: new[]
                        {
                            new MenuLeaf("放大", () => setMenuChoice("放大")),
                            new MenuLeaf("缩小", () => setMenuChoice("缩小")),
                        }),
                    }),
                }),
                Muted($"菜单选择：{menuChoice}"))),
            }};
    }


    [Composable]
    public static Element CommandBarControlPage_Render(RenderContext ctx)
    {
        var (menuChoice, setMenuChoice) = ctx.UseState("未选择");
        var (boldChecked, setBoldChecked) = ctx.UseState(false);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("CommandBar", 28, bold: true),
                        Muted("命令栏：主命令（图标+标签，含悬停/按下/选中切换状态）与次命令溢出菜单。"),
                    }},
                new Section(null, null,
            "new Controls.CommandBar(\n    new[]\n    {\n        new CommandItem(\"新建\", Text(\"＋\", 16), () => setMenuChoice(\"新建\")),\n        new CommandItem(\"打开\", Text(\"○\", 16), () => setMenuChoice(\"打开\")),\n        new CommandItem(\"保存\", Text(\"●\", 16), () => setMenuChoice(\"保存\")),\n        new CommandItem(\"粗体\", Text(\"B\", 16, boldChecked ? ThemeAmbient.Peek.TextOnAccentFillColorPrimary : null, bold: true),\n            IsChecked: boldChecked, OnCheckedChanged: v => setBoldChecked(v)),\n    },\n    new[]\n    {\n        new CommandItem(\"另存为\", OnClick: () => setMenuChoice(\"另存为\")),\n        new CommandItem(\"打印\", OnClick: () => setMenuChoice(\"打印\")),\n    })",
            DemoRow(
                new Controls.CommandBar(
                    new[]
                    {
                        new CommandItem("新建", Txt("＋", 16), () => setMenuChoice("新建")),
                        new CommandItem("打开", Txt("○", 16), () => setMenuChoice("打开")),
                        new CommandItem("保存", Txt("●", 16), () => setMenuChoice("保存")),
                        new CommandItem("粗体", Txt("B", 16, boldChecked ? ThemeAmbient.Peek.TextOnAccentFillColorPrimary : null, bold: true),
                            IsChecked: boldChecked, OnCheckedChanged: v => setBoldChecked(v)),
                    },
                    new[]
                    {
                        new CommandItem("另存为", OnClick: () => setMenuChoice("另存为")),
                        new CommandItem("打印", OnClick: () => setMenuChoice("打印")),
                    }))),
            }};
    }


    [Composable]
    public static Element NavigationBarControlPage_Render(RenderContext ctx)
    {
        var tabContents = new[] { "甲页内容", "乙页内容", "丙页内容" };

        var (navSel, setNavSel) = ctx.UseState(0);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("NavigationBar", 28, bold: true),
                        Muted("底部导航：目标项图标胶囊 + 标签，选中态点亮。"),
                    }},
                new Section(null, null,
            "new Controls.NavigationBar(new[] { \"第一\", \"第二\", \"第三\" },\n    Icons: new Element?[]\n    {\n        new Controls.Icon(IconImages.NavHome16),\n        new Controls.Icon(IconImages.NavSearch16),\n        new Controls.Icon(IconImages.NavSettings16),\n    },\n    navSel, i => setNavSel(i))",
            new Controls.NavigationBar(new[] { "第一", "第二", "第三" },
                Icons: new Element?[]
                {
                    new Controls.Icon(IconImages.NavHome16),
                    new Controls.Icon(IconImages.NavSearch16),
                    new Controls.Icon(IconImages.NavSettings16),
                },
                navSel, i => setNavSel(i))),
            }};
    }


    [Composable]
    public static Element BreadcrumbBarControlPage_Render(RenderContext ctx)
    {
        var tabContents = new[] { "甲页内容", "乙页内容", "丙页内容" };

        var (crumbHit, setCrumbHit) = ctx.UseState(-1);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("BreadcrumbBar", 28, bold: true),
                        Muted("路径项点击回写索引，项间分隔箭头。"),
                    }},
                new Section(null, null,
            "new Controls.BreadcrumbBar(new[] { \"首页\", \"设置\", \"显示\" }, i => setCrumbHit(i)),\nMuted(crumbHit >= 0 ? $\"点中第 {crumbHit + 1} 项\" : \"未点击\")",
            DemoRow(
                new Controls.BreadcrumbBar(new[] { "首页", "设置", "显示" }, i => setCrumbHit(i)),
                Muted(crumbHit >= 0 ? $"点中第 {crumbHit + 1} 项" : "未点击"))),
            }};
    }


    [Composable]
    public static Element SelectorBarControlPage_Render(RenderContext ctx)
    {
        var tabContents = new[] { "甲页内容", "乙页内容", "丙页内容" };

        var (tabSel, setTabSel) = ctx.UseState(0);
        var (selectorSel, setSelectorSel) = ctx.UseState(0);
        var (segmentSel, setSegmentSel) = ctx.UseState(1);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("SelectorBar（三样式）", 28, bold: true),
                        Muted("同一控件三种视觉样式：胶囊（默认）/ 连体段（Segmented）/ 下划线标签行（TabRow，内容区随选中切换）。"),
                    }},
                new Section(null, null,
            "new Column {\n    Spacing = 8,\n    Children = new Element[]\n    {\n        new Controls.SelectorBar(new[] { \"一\", \"二\", \"三\" }, selectorSel, i => setSelectorSel(i)),\n        new Controls.SelectorBar(new[] { \"段A\", \"段B\", \"段C\" }, segmentSel, i => setSegmentSel(i), Style: SelectorBarStyle.Segmented),\n        new Controls.SelectorBar(new[] { \"甲\", \"乙\", \"丙\" }, tabSel, i => setTabSel(i),\n            Style: SelectorBarStyle.TabRow, Content: Text(tabContents[tabSel])),\n}}",
            new Column {
                Spacing = 8,
                Children = new Element[]
                {
                    new Controls.SelectorBar(new[] { "一", "二", "三" }, selectorSel, i => setSelectorSel(i)),
                    new Controls.SelectorBar(new[] { "段A", "段B", "段C" }, segmentSel, i => setSegmentSel(i), Style: SelectorBarStyle.Segmented),
                    new Controls.SelectorBar(new[] { "甲", "乙", "丙" }, tabSel, i => setTabSel(i),
                        Style: SelectorBarStyle.TabRow, Content: Txt(tabContents[tabSel])),
                }}),
            }};
    }


    [Composable]
    public static Element TabViewControlPage_Render(RenderContext ctx)
    {
        var tabContents = new[] { "甲页内容", "乙页内容", "丙页内容" };

        var (tabSel, setTabSel) = ctx.UseState(0);
        var (crumbHit, setCrumbHit) = ctx.UseState(-1);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("TabView", 28, bold: true),
                        Muted("可关闭标签页 + 新增按钮，内容随选中切换。"),
                    }},
                new Section(null, null,
            "new Column {\n    Spacing = 8,\n    Children = new Element[]\n    {\n        new Controls.TabView(new[]\n            {\n                new TabData(\"文档一\", Text(\"文档一内容\")),\n                new TabData(\"文档二\", Text(\"文档二内容\")),\n                new TabData(\"固定页\", Text(\"固定页内容\"), Closable: false),\n            }, tabSel, i => setTabSel(i),\n            OnAddTab: () => setCrumbHit(-99),\n            OnCloseTab: _ => setCrumbHit(-98)),\n        Muted(crumbHit == -99 ? \"已点新增\" : crumbHit == -98 ? \"已点关闭\" : \"标签操作记录中\"),\n}}",
            new Column {
                Spacing = 8,
                Children = new Element[]
                {
                    new Controls.TabView(new[]
                    {
                        new TabData("文档一", Txt("文档一内容")),
                        new TabData("文档二", Txt("文档二内容")),
                        new TabData("固定页", Txt("固定页内容"), Closable: false),
                    }, tabSel, i => setTabSel(i),
                        OnAddTab: () => setCrumbHit(-99),
                        OnCloseTab: _ => setCrumbHit(-98)),
                    Muted(crumbHit == -99 ? "已点新增" : crumbHit == -98 ? "已点关闭" : "标签操作记录中"),
                }}),
            }};
    }


    [Composable]
    public static Element NavigationViewControlPage_Render(RenderContext ctx)
    {
        var tabContents = new[] { "甲页内容", "乙页内容", "丙页内容" };

        var (paneOpen, setPaneOpen) = ctx.UseState(true);
        var (navViewTag, setNavViewTag) = ctx.UseState<string?>("home");

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("NavigationView", 28, bold: true),
                        Muted("导航窗格（展开/紧凑/极简按宽自动）+ 内容切换，窗格脚可放版本与脚项。"),
                    }},
                new Section(null, null,
            "new Controls.NavigationView(new[]\n    {\n        new NavigationItem(\"主页\", Tag: \"home\", Icon: new Controls.Icon(IconImages.NavHome16)),\n        new NavigationItem(\"设置\", Tag: \"settings\", Icon: new Controls.Icon(IconImages.NavSettings16)),\n        new NavigationItem(\"关于\", Tag: \"about\", Icon: new Controls.Icon(IconImages.CatStatus16)),\n    },\n    navViewTag switch\n    {\n        \"settings\" => Text(\"设置内容\"),\n        \"about\" => Text(\"关于内容\"),\n        _ => Text(\"主页内容\"),\n    },\n    SelectedTag: navViewTag,\n    OnSelectionChanged: tag =>\n    {\n        if (tag is not null)\n        setNavViewTag(tag);\n    },\n    PaneFooter: Muted(\"v1.0\"),\n    PaneDisplayMode: NavigationViewPaneDisplayMode.Left,\n    IsPaneOpen: paneOpen, OnPaneOpenChanged: v => setPaneOpen(v),\n    IsBackButtonVisible: true, OnBackRequested: () => setNavViewTag(\"home\"))",
            new Controls.NavigationView(new[]
            {
                new NavigationItem("主页", Tag: "home", Icon: new Controls.Icon(IconImages.NavHome16)),
                new NavigationItem("设置", Tag: "settings", Icon: new Controls.Icon(IconImages.NavSettings16)),
                new NavigationItem("关于", Tag: "about", Icon: new Controls.Icon(IconImages.CatStatus16)),
            },
            navViewTag switch
            {
                "settings" => Txt("设置内容"),
                "about" => Txt("关于内容"),
                _ => Txt("主页内容"),
            },
            SelectedTag: navViewTag,
            OnSelectionChanged: tag =>
            {
                if (tag is not null)
                    setNavViewTag(tag);
            },
            PaneFooter: Muted("v1.0"),
            PaneDisplayMode: NavigationViewPaneDisplayMode.Left,
            IsPaneOpen: paneOpen, OnPaneOpenChanged: v => setPaneOpen(v),
            IsBackButtonVisible: true, OnBackRequested: () => setNavViewTag("home"))),
            }};
    }


    [Composable]
    public static Element ProgressControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 10; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("ProgressBar / ProgressRing", 28, bold: true),
                        Muted("确定型按值填充；不确定型（null）自动播放。"),
                    }},
                new Section(null, null,
            "new Column {\n    Spacing = 10,\n    Children = new Element[]\n    {\n        new Controls.Progress(ProgressKind.Linear, 0.6f),\n        new Controls.Progress(ProgressKind.Linear, null),\n        DemoRow(\n            new Controls.Progress(ProgressKind.Circular, 0.4f),\n            new Controls.Progress(ProgressKind.Circular, null),\n            Muted(\"确定 40% / 不确定旋转\")),\n}}",
            new Column {
                Spacing = 10,
                Children = new Element[]
                {
                    new Controls.Progress(ProgressKind.Linear, 0.6f),
                    new Controls.Progress(ProgressKind.Linear, null),
                    DemoRow(
                        new Controls.Progress(ProgressKind.Circular, 0.4f),
                        new Controls.Progress(ProgressKind.Circular, null),
                        Muted("确定 40% / 不确定旋转")),
                }}),
            }};
    }


    [Composable]
    public static Element InfoBarControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 10; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        var (infoOpen, setInfoOpen) = ctx.UseState(0);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("InfoBar", 28, bold: true),
                        Muted("四种严重程度：关闭按钮收起，可用按钮重新打开。"),
                    }},
                new Section(null, null,
            "new Column {\n    Spacing = 8,\n    Children = new Element[]\n    {\n        new Controls.InfoBar(InfoBarSeverity.Informational, \"提示\",\n            Message: \"这是一条普通信息提示。\",\n            IsOpen: (infoOpen & 1) == 0,\n            OnCloseRequest: () => setInfoOpen(infoOpen | 1)),\n        new Controls.InfoBar(InfoBarSeverity.Success, \"保存成功\",\n            Message: \"更改已同步到云端。\",\n            IsOpen: (infoOpen & 2) == 0,\n            OnCloseRequest: () => setInfoOpen(infoOpen | 2),\n            ActionText: \"查看\",\n            OnActionClick: () => setInfoOpen(0)),\n        new Controls.InfoBar(InfoBarSeverity.Warning, \"注意\",\n            Message: \"磁盘空间不足。\",\n            IsOpen: (infoOpen & 4) == 0,\n            OnCloseRequest: () => setInfoOpen(infoOpen | 4)),\n        new Controls.InfoBar(InfoBarSeverity.Error, \"同步失败\",\n            Message: \"网络不可达，请稍后重试。\",\n            IsOpen: (infoOpen & 8) == 0,\n            OnCloseRequest: () => setInfoOpen(infoOpen | 8)),\n        new Controls.Button(ButtonVariant.Outlined, () => setInfoOpen(0), true, false, new Element[] { Text(\"重新显示全部\") }),\n}}",
            new Column {
                Spacing = 8,
                Children = new Element[]
                {
                    new Controls.InfoBar(InfoBarSeverity.Informational, "提示",
                        Message: "这是一条普通信息提示。",
                        IsOpen: (infoOpen & 1) == 0,
                        OnCloseRequest: () => setInfoOpen(infoOpen | 1)),
                    new Controls.InfoBar(InfoBarSeverity.Success, "保存成功",
                        Message: "更改已同步到云端。",
                        IsOpen: (infoOpen & 2) == 0,
                        OnCloseRequest: () => setInfoOpen(infoOpen | 2),
                        ActionText: "查看",
                        OnActionClick: () => setInfoOpen(0)),
                    new Controls.InfoBar(InfoBarSeverity.Warning, "注意",
                        Message: "磁盘空间不足。",
                        IsOpen: (infoOpen & 4) == 0,
                        OnCloseRequest: () => setInfoOpen(infoOpen | 4)),
                    new Controls.InfoBar(InfoBarSeverity.Error, "同步失败",
                        Message: "网络不可达，请稍后重试。",
                        IsOpen: (infoOpen & 8) == 0,
                        OnCloseRequest: () => setInfoOpen(infoOpen | 8)),
                    new Controls.Button(ButtonVariant.Outlined, () => setInfoOpen(0), true, false, new Element[] { Txt("重新显示全部") }),
                }}),
            }};
    }


    [Composable]
    public static Element SnackbarControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 10; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        var (snackOpen, setSnackOpen) = ctx.UseState(false);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Snackbar", 28, bold: true),
                        Muted("轻提示条：4 秒自动关闭，操作钮触发后收起。"),
                    }},
                new Section(null, null,
            "new Column {\n    Spacing = 8,\n    Children = new Element[]\n    {\n        new Controls.Button(ButtonVariant.Outlined, () => setSnackOpen(true), true, false, new Element[] { Text(\"显示 Snackbar\") }),\n        new Controls.Snackbar(\"已保存到云端\", snackOpen,\n            OnDismissRequest: () => setSnackOpen(false),\n            ActionText: \"撤销\",\n            OnActionClick: () => setSnackOpen(false)),\n}}",
            new Column {
                Spacing = 8,
                Children = new Element[]
                {
                    new Controls.Button(ButtonVariant.Outlined, () => setSnackOpen(true), true, false, new Element[] { Txt("显示 Snackbar") }),
                    new Controls.Snackbar("已保存到云端", snackOpen,
                        OnDismissRequest: () => setSnackOpen(false),
                        ActionText: "撤销",
                        OnActionClick: () => setSnackOpen(false)),
                }}),
            }};
    }
}
