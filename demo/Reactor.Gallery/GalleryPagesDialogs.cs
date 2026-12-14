using System;
using System.Collections.Generic;
using Reactor.Core;
using Reactor.Declarative;
using Controls = Reactor.Declarative.Controls;

namespace Reactor.Gallery;

/// <summary>单控件页（对话框与浮层分类）：每控件独立页 = 其样例状态钩子 + 原 Section 全文。</summary>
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
}
