using System;
using System.Collections.Generic;
using Reactor.Core;
using Reactor.Declarative;
using Controls = Reactor.Declarative.Controls;

namespace Reactor.Gallery;

/// <summary>单控件页（布局与媒体分类）：每控件独立页 = 其样例状态钩子 + 原 Section 全文。</summary>
public static partial class GalleryPages
{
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

    static Element GridCellBox(string label, int row, int column)
    {
        var theme = ThemeAmbient.Peek;
        return new Box {
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .Then(new GridCellElement(row, column))
                .Then(new BackgroundElement(theme.SubtleFillColorSecondary))
                .Then(new BorderElement(theme.CardStrokeColorDefault, 1)),
            Children = new Element[] { Txt(label) }};
    }

    static Element FlexCellBox(string label, double grow)
    {
        var theme = ThemeAmbient.Peek;
        return new Box {
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .Then(new FlexItemElement(grow: grow))
                .Then(new BackgroundElement(theme.SubtleFillColorSecondary))
                .Then(new BorderElement(theme.CardStrokeColorDefault, 1)),
            Children = new Element[] { Txt(label) }};
    }
}
