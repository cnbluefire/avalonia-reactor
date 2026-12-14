using System;
using System.Collections.Generic;
using Reactor.Core;
using Reactor.Declarative;
using Controls = Reactor.Declarative.Controls;

namespace Reactor.Gallery;

/// <summary>单控件页（导航分类）：每控件独立页 = 其样例状态钩子 + 原 Section 全文。</summary>
public static partial class GalleryPages
{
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
}
