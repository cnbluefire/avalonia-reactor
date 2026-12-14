using System;
using System.Collections.Generic;
using Reactor.Core;
using Reactor.Declarative;
using Controls = Reactor.Declarative.Controls;

namespace Reactor.Gallery;

/// <summary>单控件页（菜单分类）：每控件独立页 = 其样例状态钩子 + 原 Section 全文。</summary>
public static partial class GalleryPages
{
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
}
