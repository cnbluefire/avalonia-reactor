using System;
using System.Collections.Generic;
using Reactor.Core;
using Reactor.Declarative;
using Controls = Reactor.Declarative.Controls;

namespace Reactor.Gallery;

/// <summary>单控件页（状态与信息分类）：每控件独立页 = 其样例状态钩子 + 原 Section 全文。</summary>
public static partial class GalleryPages
{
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
