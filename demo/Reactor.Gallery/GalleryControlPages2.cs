using System;
using System.Collections.Generic;
using Reactor.Core;
using Reactor.Declarative;

namespace Reactor.Gallery;

/// <summary>单控件页（§7.4 两级重构自分类页逐节抽取）：每控件独立页 = 其样例状态钩子 + 原 Section 全文。</summary>
public static partial class GalleryPages
{
    [Composable]
    public static Element FlyoutControlPage_Render(RenderContext ctx)
    {
        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Flyout", 28, bold: true),
                        Muted("通用浮层：面板在锚点下方展开，外点关闭。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.Flyout(anchor, content)",
            ctx.Flyout(
                ctx.Button(ButtonVariant.Outlined, () => { }, true, false, Txt("浮层锚点")),
                new Container
                {
                    Layout = LayoutKind.Box,
                    Padding = new Thickness(14, 12, 14, 12),
                    Children = new Element[] { Txt("Flyout 面板内容") },
                })),
            },
        };
    }


    [Composable]
    public static Element TooltipControlPage_Render(RenderContext ctx)
    {
        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Tooltip", 28, bold: true),
                        Muted("悬停约半秒显示提示，移出即隐。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.Tooltip(content, \"提示文本\")",
            ctx.Tooltip(
                new Container
                {
                    Layout = LayoutKind.Box,
                    Modifier = Modifier.Empty
                        .Then(new SizeElement(160, 36))
                        .Then(new BackgroundElement(ThemeAmbient.Peek.SubtleFillColorSecondary))
                        .Then(new PaddingElement(new Thickness(12, 10, 12, 10))),
                    Children = new Element[] { Txt("悬停此处") },
                },
                "这是一个工具提示")),
            },
        };
    }


    [Composable]
    public static Element PopupContainerControlPage_Render(RenderContext ctx)
    {
        var (popupOpen, setPopupOpen) = ctx.UseState(false);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("PopupContainer", 28, bold: true),
                        Muted("糖形态浮层：零尺寸占位锚在父级矩形，须置于 Box 包裹容器中与锚点内容同级。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "new PopupContainer { IsOpen = open, Content = panel }",
            new Container
            {
                Layout = LayoutKind.Box,
                Children = new Element[]
                {
                    ctx.Button(ButtonVariant.Outlined, () => setPopupOpen(!popupOpen),
                        true, false, Txt(popupOpen ? "关闭浮层" : "打开浮层")),
                    new PopupContainer
                    {
                        IsOpen = popupOpen,
                        Content = new Container
                        {
                            Layout = LayoutKind.Box,
                            Padding = new Thickness(14, 12, 14, 12),
                            Children = new Element[] { Txt("PopupContainer 面板") },
                        },
                        OnDismissRequest = () => setPopupOpen(false),
                    },
                },
            }),
            },
        };
    }


    [Composable]
    public static Element ContentDialogControlPage_Render(RenderContext ctx)
    {
        var (dialogOpen, setDialogOpen) = ctx.UseState(false);
        var (dialogResult, setDialogResult) = ctx.UseState("未操作");

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("ContentDialog", 28, bold: true),
                        Muted("模态对话框：居中、焦点陷阱、主按钮为默认按钮（Enter 触发）、Esc 关闭。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.ContentDialog(isOpen, title, content, primaryText: \"确定\", ...)",
            DemoRow(
                ctx.Button(ButtonVariant.Filled, () => setDialogOpen(true), true, false, Txt("打开对话框")),
                Muted($"结果：{dialogResult}"),
                ctx.ContentDialog(
                    isOpen: dialogOpen,
                    title: "确认操作",
                    content: Txt("内容区文本：是否继续此操作？"),
                    primaryText: "确定",
                    onPrimaryClick: () => setDialogResult("已确认"),
                    secondaryText: "取消",
                    onSecondaryClick: () => setDialogResult("已取消"),
                    closeText: "关闭",
                    onCloseRequest: () => setDialogOpen(false),
                    anchorContent: Txt("")))),
            },
        };
    }


    [Composable]
    public static Element TeachingTipControlPage_Render(RenderContext ctx)
    {
        var (tipOpen, setTipOpen) = ctx.UseState(false);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("TeachingTip", 28, bold: true),
                        Muted("锚点教学卡片：标题/副标题/内容/操作钮，关闭钮请求收起。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.TeachingTip(anchor, title, subtitle, content, isOpen, ...)",
            ctx.TeachingTip(
                ctx.Button(ButtonVariant.Outlined, () => setTipOpen(!tipOpen), true, false, Txt("锚点按钮")),
                "教学提示", "副标题说明", Txt("这里是提示内容。"),
                isOpen: tipOpen, onCloseRequest: () => setTipOpen(false),
                actionText: "知道了", onActionClick: () => setTipOpen(false))),
            },
        };
    }


    [Composable]
    public static Element CardControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 12; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Card", 28, bold: true),
                        Muted("卡面三变体：投影（Elevated）/ 填充（Filled）/ 描边（Outlined），可点击。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.Card(CardVariant.Outlined, onClick, children: ...)",
            DemoRow(
                ctx.Card(CardVariant.Elevated, null, true, 16, Txt("Elevated")),
                ctx.Card(CardVariant.Filled, null, true, 16, Txt("Filled")),
                ctx.Card(CardVariant.Outlined, null, true, 16, Txt("Outlined")))),
            },
        };
    }


    [Composable]
    public static Element ExpanderControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 12; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        var (expanded, setExpanded) = ctx.UseState(false);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Expander", 28, bold: true),
                        Muted("标题行点按展开/收起内容区。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.Expander(header, content, expanded, v => ...)",
            ctx.Expander("展开器标题", Txt("展开后的内容区"), expanded, v => setExpanded(v))),
            },
        };
    }


    [Composable]
    public static Element UniformGridControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 12; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("UniformGrid", 28, bold: true),
                        Muted("等分行列的均匀格子（列数可定，行自动均分）。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.UniformGrid(cells, columns: 3, spacing: 6)",
            ctx.UniformGrid(new Element[]
            {
                Txt("一"), Txt("二"), Txt("三"), Txt("四"), Txt("五"), Txt("六"),
            }, columns: 3, spacing: 6, width: 420, height: 120)),
            },
        };
    }


    [Composable]
    public static Element SplitViewControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 12; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        var (splitOpen, setSplitOpen) = ctx.UseState(true);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("SplitView", 28, bold: true),
                        Muted("窗格 + 内容拆分：紧凑内嵌（关时 48 推挤、开时全宽）；窗格内钮切换开合。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.SplitView(pane, content, isPaneOpen, displayMode: ...)",
            ctx.SplitView(
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 8,
                    Padding = new Thickness(16, 16, 16, 16),
                    Children = new Element[]
                    {
                        Txt("窗格内容", bold: true),
                        ctx.Button(ButtonVariant.Outlined, () => setSplitOpen(!splitOpen), true, false,
                            Txt(splitOpen ? "收起窗格" : "展开窗格")),
                    },
                },
                Txt("内容区（窗格开合时宽度变化）"),
                splitOpen,
                paneLength: 200, compactPaneLength: 64,
                displayMode: SplitViewDisplayMode.CompactInline).Size(560, 170)),
            },
        };
    }


    [Composable]
    public static Element TitleBarControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 12; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("TitleBar", 28, bold: true),
                        Muted("标题栏：窗格切换/返回钮 + 图标标题副标题 + 头内容 + 标题栏按钮（回调面）。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.TitleBar(title, subtitle, ...)",
            ctx.TitleBar("示例应用", "副标题说明",
                isBackButtonVisible: true,
                isPaneToggleButtonVisible: true,
                showCaptionButtons: true).Size(560, 48)),
            },
        };
    }


    [Composable]
    public static Element DividerControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 12; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Divider", 28, bold: true),
                        Muted("水平/垂直分割线（主题分隔色）。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.Divider()",
            new Container
            {
                Layout = LayoutKind.Column,
                Spacing = 4,
                Children = new Element[]
                {
                    Txt("上方"),
                    ctx.Divider(),
                    Txt("下方"),
                },
            }),
            },
        };
    }


    [Composable]
    public static Element ShapesControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 12; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("几何形状（Shapes）", 28, bold: true),
                        Muted("矩形/椭圆/折线/多边形/路径：填写与描边走通用路径原语，无专属节点。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "new Controls.Rectangle(w, h, fill: color)",
            DemoRow(
                new Controls.Rectangle(72, 48, Fill: Color.Hex(0x2E7D32)),
                new Controls.Ellipse(72, 48, Fill: Color.Hex(0x1565C0)),
                new Controls.Polygon(
                    new Point[] { new(20, 44), new(40, 6), new(60, 44) },
                    Stroke: Color.Hex(0xEF6C00), StrokeWidth: 2),
                new Controls.Path("M4,44 L28,8 L52,44 L76,8", 80, 48,
                    Stroke: Color.Hex(0x8E24AA), StrokeWidth: 2))),
            },
        };
    }


    [Composable]
    public static Element PersonPictureControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 12; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("PersonPicture / Badge", 28, bold: true),
                        Muted("圆形头像（单字缩写）与徽章（圆点/计数胶囊）。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.PersonPicture(\"A\") / ctx.Badge(\"3\")",
            DemoRow(
                ctx.PersonPicture("A", 44),
                ctx.PersonPicture("张", 44, Color.Hex(0x6A1B9A)),
                ctx.Badge(),
                ctx.Badge("3"),
                ctx.Badge("99"),
                ctx.Badge("!", background: Color.Hex(0xEF6C00)))),
            },
        };
    }


    [Composable]
    public static Element ScrollControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 12; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        var scrollState = ctx.UseMemo(() => new ScrollState());

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Scroll（ScrollView）", 28, bold: true),
                        Muted("可滚动视口与越界回弹，内容纵向排列。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "new Scroll { State = state, Children = ... }",
            new Container
            {
                Layout = LayoutKind.Box,
                Modifier = Modifier.Empty.Then(new SizeElement(220, 120)).Then(new ClipElement(radius: CornerRadius.All(8))),
                Children = new Element[]
                {
                    new Scroll
                    {
                        State = scrollState,
                        Children = new Element[]
                        {
                            new Container
                            {
                                Layout = LayoutKind.Column,
                                Spacing = 6,
                                Children = scrollTexts,
                            },
                        },
                    },
                },
            }),
            },
        };
    }


    [Composable]
    public static Element LayoutBasicsControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 12; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Grid / Flex（基础布局）", 28, bold: true),
                        Muted("Grid 轨道（Auto/Star/Pixel）与 Flex 增长权重、Canvas 绝对定位。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "LayoutKind.Grid + GridCellElement / LayoutKind.FlexBox + FlexItemElement",
            new Container
            {
                Layout = LayoutKind.Column,
                Spacing = 8,
                Children = new Element[]
                {
                    new Container
                    {
                        Layout = LayoutKind.Grid,
                        GridColumns = new[] { GridTrack.Auto, GridTrack.Star(1), GridTrack.Star(2) },
                        GridRows = new[] { GridTrack.Pixel(28), GridTrack.Pixel(28) },
                        Modifier = Modifier.Empty.Then(new SizeElement(360, 56)),
                        Children = new Element[]
                        {
                            GridCellBox("A", 0, 0), GridCellBox("B", 0, 1), GridCellBox("C", 0, 2),
                            GridCellBox("D", 1, 0), GridCellBox("E", 1, 1), GridCellBox("F", 1, 2),
                        },
                    },
                    new Container
                    {
                        Layout = LayoutKind.FlexBox,
                        FlexDirection = FlexDirection.Row,
                        Modifier = Modifier.Empty.Then(new SizeElement(360, 32)),
                        Children = new Element[]
                        {
                            FlexCellBox("Grow=1", 1),
                            FlexCellBox("固定", 0),
                            FlexCellBox("Grow=2", 2),
                        },
                    },
                },
            }),
            },
        };
    }


    [Composable]
    public static Element ContextMenuControlPage_Render(RenderContext ctx)
    {
        var (ctxClicks, setCtxClicks) = ctx.UseState(0);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("ContextMenu（右键菜单）", 28, bold: true),
                        Muted("框内右键（松手）在点击点展开；级联子菜单悬停展开，深层项点击回写并整链关闭。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.ContextMenu(box, items)",
            DemoRow(
                ctx.ContextMenu(
                    new Container
                    {
                        Layout = LayoutKind.Box,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Modifier = Modifier.Empty
                            .Then(new SizeElement(200, 100))
                            .Then(new BackgroundElement(ThemeAmbient.Peek.SubtleFillColorSecondary))
                            .Then(new ClipElement(radius: CornerRadius.All(6))),
                        Children = new Element[] { Txt("右键此处") },
                    },
                    new Element[]
                    {
                        ctx.DropdownMenuItem(() => setCtxClicks(ctxClicks + 1),
                            shortcutText: "Ctrl+1", content: new Element[] { Txt("计数 +1") }),
                        ctx.DropdownMenuItem(() => setCtxClicks(0),
                            shortcutText: "Ctrl+0", content: new Element[] { Txt("清零") }),
                        ctx.DropdownMenuItem(null, submenuItems: new Element[]
                        {
                            ctx.DropdownMenuItem(() => setCtxClicks(ctxClicks + 10), content: new Element[] { Txt("计数 +10") }),
                            ctx.DropdownMenuItem(() => setCtxClicks(ctxClicks + 100), content: new Element[] { Txt("计数 +100") }),
                            ctx.DropdownMenuItem(() => setCtxClicks(0), content: new Element[] { Txt("清零（深层）") }),
                        }, content: new Element[] { Txt("级联菜单") }),
                    }),
                Muted($"已点 {ctxClicks} 次"))),
            },
        };
    }


    [Composable]
    public static Element DropdownMenuControlPage_Render(RenderContext ctx)
    {
        var (menuChoice, setMenuChoice) = ctx.UseState("未选择");

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("下拉菜单（锚点浮层）", 28, bold: true),
                        Muted("按钮展开菜单面板，选一项关闭；方向键/Space 可键盘选。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "PopupAnchor 挂按钮 + DropdownMenuItem 列",
            DemoRow(
                ctx.DropDownButton(content: new Container
                {
                    Layout = LayoutKind.Column,
                    Children = new Element[]
                    {
                        ctx.DropdownMenuItem(() => setMenuChoice("选项甲"), content: new Element[] { Txt("选项甲") }),
                        ctx.DropdownMenuItem(() => setMenuChoice("选项乙"), content: new Element[] { Txt("选项乙") }),
                    },
                }, true, null, Txt("打开菜单")),
                Muted($"选择：{menuChoice}"))),
            },
        };
    }


    [Composable]
    public static Element MenuBarControlPage_Render(RenderContext ctx)
    {
        var (menuChoice, setMenuChoice) = ctx.UseState("未选择");

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("MenuBar", 28, bold: true),
                        Muted("顶栏菜单：点顶层项展开下拉，选叶子回写并关闭。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.MenuBar(new[] { new MenuBarItem(\"文件\", new[] { new MenuLeaf(\"打开\", ...) }) })",
            DemoRow(
                ctx.MenuBar(new[]
                {
                    new MenuBarItem("文件", new[]
                    {
                        new MenuLeaf("打开", () => setMenuChoice("打开")),
                        new MenuLeaf("退出", () => setMenuChoice("退出")),
                    }),
                    new MenuBarItem("编辑", new[]
                    {
                        new MenuLeaf("复制", () => setMenuChoice("复制")),
                        new MenuLeaf("粘贴", () => setMenuChoice("粘贴")),
                    }),
                }),
                Muted($"菜单选择：{menuChoice}"))),
            },
        };
    }


    [Composable]
    public static Element CommandBarControlPage_Render(RenderContext ctx)
    {
        var (menuChoice, setMenuChoice) = ctx.UseState("未选择");

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("CommandBar", 28, bold: true),
                        Muted("命令栏：主命令（图标+标签）与次命令溢出菜单。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.CommandBar(primary, secondary)",
            ctx.CommandBar(
                new[]
                {
                    new CommandItem("新建", Txt("＋", 16), () => setMenuChoice("新建")),
                    new CommandItem("打开", Txt("○", 16), () => setMenuChoice("打开")),
                    new CommandItem("保存", Txt("●", 16), () => setMenuChoice("保存")),
                },
                new[]
                {
                    new CommandItem("另存为", OnClick: () => setMenuChoice("另存为")),
                    new CommandItem("打印", OnClick: () => setMenuChoice("打印")),
                })),
            },
        };
    }


    [Composable]
    public static Element NavigationBarControlPage_Render(RenderContext ctx)
    {
        var tabContents = new[] { "甲页内容", "乙页内容", "丙页内容" };

        var (navSel, setNavSel) = ctx.UseState(0);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("NavigationBar", 28, bold: true),
                        Muted("底部导航：目标项图标胶囊 + 标签，选中态点亮。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.NavigationBar(labels, icons, selected, i => ...)",
            ctx.NavigationBar(new[] { "第一", "第二", "第三" }, icons: null, navSel,
                i => setNavSel(i))),
            },
        };
    }


    [Composable]
    public static Element BreadcrumbBarControlPage_Render(RenderContext ctx)
    {
        var tabContents = new[] { "甲页内容", "乙页内容", "丙页内容" };

        var (crumbHit, setCrumbHit) = ctx.UseState(-1);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("BreadcrumbBar", 28, bold: true),
                        Muted("路径项点击回写索引，项间分隔箭头。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.BreadcrumbBar(items, i => ...)",
            DemoRow(
                ctx.BreadcrumbBar(new[] { "首页", "设置", "显示" }, i => setCrumbHit(i)),
                Muted(crumbHit >= 0 ? $"点中第 {crumbHit + 1} 项" : "未点击"))),
            },
        };
    }


    [Composable]
    public static Element SelectorBarControlPage_Render(RenderContext ctx)
    {
        var tabContents = new[] { "甲页内容", "乙页内容", "丙页内容" };

        var (tabSel, setTabSel) = ctx.UseState(0);
        var (selectorSel, setSelectorSel) = ctx.UseState(0);
        var (segmentSel, setSegmentSel) = ctx.UseState(1);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("SelectorBar（三样式）", 28, bold: true),
                        Muted("同一控件三种视觉样式：胶囊（默认）/ 连体段（Segmented）/ 下划线标签行（TabRow，内容区随选中切换）。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.SelectorBar(items, sel, cb, style: SelectorBarStyle.TabRow, content: ...)",
            new Container
            {
                Layout = LayoutKind.Column,
                Spacing = 8,
                Children = new Element[]
                {
                    ctx.SelectorBar(new[] { "一", "二", "三" }, selectorSel, i => setSelectorSel(i)),
                    ctx.SelectorBar(new[] { "段A", "段B", "段C" }, segmentSel, i => setSegmentSel(i), style: SelectorBarStyle.Segmented),
                    ctx.SelectorBar(new[] { "甲", "乙", "丙" }, tabSel, i => setTabSel(i),
                        style: SelectorBarStyle.TabRow, content: Txt(tabContents[tabSel])),
                },
            }),
            },
        };
    }


    [Composable]
    public static Element TabViewControlPage_Render(RenderContext ctx)
    {
        var tabContents = new[] { "甲页内容", "乙页内容", "丙页内容" };

        var (tabSel, setTabSel) = ctx.UseState(0);
        var (crumbHit, setCrumbHit) = ctx.UseState(-1);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("TabView", 28, bold: true),
                        Muted("可关闭标签页 + 新增按钮，内容随选中切换。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.TabView(tabs, sel, cb, onAddTab: ..., onCloseTab: ...)",
            new Container
            {
                Layout = LayoutKind.Column,
                Spacing = 8,
                Children = new Element[]
                {
                    ctx.TabView(new[]
                    {
                        new TabData("文档一", Txt("文档一内容")),
                        new TabData("文档二", Txt("文档二内容")),
                        new TabData("固定页", Txt("固定页内容"), Closable: false),
                    }, tabSel, i => setTabSel(i),
                        onAddTab: () => setCrumbHit(-99),
                        onCloseTab: _ => setCrumbHit(-98)),
                    Muted(crumbHit == -99 ? "已点新增" : crumbHit == -98 ? "已点关闭" : "标签操作记录中"),
                },
            }),
            },
        };
    }


    [Composable]
    public static Element NavigationViewControlPage_Render(RenderContext ctx)
    {
        var tabContents = new[] { "甲页内容", "乙页内容", "丙页内容" };

        var (paneOpen, setPaneOpen) = ctx.UseState(true);
        var (navViewTag, setNavViewTag) = ctx.UseState<string?>("home");

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("NavigationView", 28, bold: true),
                        Muted("导航窗格（展开/紧凑/极简按宽自动）+ 内容切换，窗格脚可放版本与脚项。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.NavigationView(items, content, selectedTag: tag, ...)",
            ctx.NavigationView(new[]
            {
                new NavigationItem("主页", Tag: "home", Icon: ctx.Icon(IconImages.NavHome16)),
                new NavigationItem("设置", Tag: "settings", Icon: ctx.Icon(IconImages.NavSettings16)),
                new NavigationItem("关于", Tag: "about", Icon: ctx.Icon(IconImages.CatStatus16)),
            },
            navViewTag switch
            {
                "settings" => Txt("设置内容"),
                "about" => Txt("关于内容"),
                _ => Txt("主页内容"),
            },
            selectedTag: navViewTag,
            onSelectionChanged: tag =>
            {
                if (tag is not null)
                    setNavViewTag(tag);
            },
            paneFooter: Muted("v1.0"),
            paneDisplayMode: NavigationViewPaneDisplayMode.Left,
            isPaneOpen: paneOpen, onPaneOpenChanged: v => setPaneOpen(v),
            isBackButtonVisible: true, onBackRequested: () => setNavViewTag("home"))),
            },
        };
    }


    [Composable]
    public static Element ProgressControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 10; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("ProgressBar / ProgressRing", 28, bold: true),
                        Muted("确定型按值填充；不确定型（null）自动播放。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.LinearProgress(0.6f) / ctx.CircularProgress(null)",
            new Container
            {
                Layout = LayoutKind.Column,
                Spacing = 10,
                Children = new Element[]
                {
                    ctx.LinearProgress(0.6f),
                    ctx.LinearProgress(null),
                    DemoRow(
                        ctx.CircularProgress(0.4f),
                        ctx.CircularProgress(null),
                        Muted("确定 40% / 不确定旋转")),
                },
            }),
            },
        };
    }


    [Composable]
    public static Element InfoBarControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 10; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        var (infoOpen, setInfoOpen) = ctx.UseState(0);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("InfoBar", 28, bold: true),
                        Muted("四种严重程度：关闭按钮收起，可用按钮重新打开。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.InfoBar(InfoBarSeverity.Success, \"已保存\", ...)",
            new Container
            {
                Layout = LayoutKind.Column,
                Spacing = 8,
                Children = new Element[]
                {
                    ctx.InfoBar(InfoBarSeverity.Informational, "提示",
                        message: "这是一条普通信息提示。",
                        isOpen: (infoOpen & 1) == 0,
                        onCloseRequest: () => setInfoOpen(infoOpen | 1)),
                    ctx.InfoBar(InfoBarSeverity.Success, "保存成功",
                        message: "更改已同步到云端。",
                        isOpen: (infoOpen & 2) == 0,
                        onCloseRequest: () => setInfoOpen(infoOpen | 2),
                        actionText: "查看",
                        onActionClick: () => setInfoOpen(0)),
                    ctx.InfoBar(InfoBarSeverity.Warning, "注意",
                        message: "磁盘空间不足。",
                        isOpen: (infoOpen & 4) == 0,
                        onCloseRequest: () => setInfoOpen(infoOpen | 4)),
                    ctx.InfoBar(InfoBarSeverity.Error, "同步失败",
                        message: "网络不可达，请稍后重试。",
                        isOpen: (infoOpen & 8) == 0,
                        onCloseRequest: () => setInfoOpen(infoOpen | 8)),
                    ctx.Button(ButtonVariant.Outlined, () => setInfoOpen(0), true, false, Txt("重新显示全部")),
                },
            }),
            },
        };
    }


    [Composable]
    public static Element SnackbarControlPage_Render(RenderContext ctx)
    {
        var scrollTexts = new List<Element>();
        for (var i = 1; i <= 10; i++)
            scrollTexts.Add(Txt($"滚动行 {i}"));

        var (snackOpen, setSnackOpen) = ctx.UseState(false);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Snackbar", 28, bold: true),
                        Muted("轻提示条：4 秒自动关闭，操作钮触发后收起。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.Snackbar(\"已保存\", isOpen, onDismissRequest: ...)",
            new Container
            {
                Layout = LayoutKind.Column,
                Spacing = 8,
                Children = new Element[]
                {
                    ctx.Button(ButtonVariant.Outlined, () => setSnackOpen(true), true, false, Txt("显示 Snackbar")),
                    ctx.Snackbar("已保存到云端", snackOpen,
                        onDismissRequest: () => setSnackOpen(false),
                        actionText: "撤销",
                        onActionClick: () => setSnackOpen(false)),
                },
            }),
            },
        };
    }
}
