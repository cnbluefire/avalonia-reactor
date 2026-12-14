using System;
using System.Collections.Generic;
using Reactor.Core;
using Reactor.Declarative;
using Controls = Reactor.Declarative.Controls;

namespace Reactor.Gallery;

/// <summary>单控件页（集合分类）：每控件独立页 = 其样例状态钩子 + 原 Section 全文。</summary>
public static partial class GalleryPages
{
    [Composable]
    public static Element LazyListControlPage_Render(RenderContext ctx)
    {
        var lazyState = ctx.UseMemo(() => new LazyListState());

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("LazyList（虚拟列表）", 28, bold: true),
                        Muted("只物化视口窗口行；任意层级嵌套自动借祖先可视区切片（内嵌模式）。"),
                    }},
                new Section(null, null,
            "new Row {\n    Modifier = Modifier.Empty.Then(new SizeElement(332, 180)),\n    Children = new Element[]\n    {\n        new Box {\n            Modifier = Modifier.Empty.Then(new SizeElement(320, 180)).Then(new ClipElement(radius: CornerRadius.All(8))),\n            Children = new Element[]\n            {\n                new LazyList\n                {\n                    State = lazyState,\n                    ItemCount = () => 1000,\n                    ItemFactory = i => LazyRow($\"虚拟行 {i + 1}\"),\n                    KeySelector = i => i,\n                },\n        }},\n        new Controls.Scrollbar(lazyState, Visibility: ScrollbarVisibility.Auto),\n}}",
            new Row {
                Modifier = Modifier.Empty.Then(new SizeElement(332, 180)),
                Children = new Element[]
                {
                    new Box {
                        Modifier = Modifier.Empty.Then(new SizeElement(320, 180)).Then(new ClipElement(radius: CornerRadius.All(8))),
                        Children = new Element[]
                        {
                            new LazyList
                            {
                                State = lazyState,
                                ItemCount = () => 1000,
                                ItemFactory = i => LazyRow($"虚拟行 {i + 1}"),
                                KeySelector = i => i,
                            },
                        }},
                    new Controls.Scrollbar(lazyState, Visibility: ScrollbarVisibility.Auto),
                }}),
            }};
    }

    [Composable]
    public static Element LazyGridControlPage_Render(RenderContext ctx)
    {
        var gridState = ctx.UseMemo(() => new LazyGridState());

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("LazyGrid（虚拟网格）", 28, bold: true),
                        Muted("固定泳道虚拟网格，窗口外不建节点。"),
                    }},
                new Section(null, null,
            "new Row {\n    Modifier = Modifier.Empty.Then(new SizeElement(332, 180)),\n    Children = new Element[]\n    {\n        new Box {\n            Modifier = Modifier.Empty.Then(new SizeElement(320, 180)).Then(new ClipElement(radius: CornerRadius.All(8))),\n            Children = new Element[]\n            {\n                new LazyGrid\n                {\n                    State = gridState,\n                    Cells = GridCells.Fixed(3),\n                    ItemCount = () => 1000,\n                    ItemFactory = i => LazyRow($\"格 {i + 1}\"),\n                    KeySelector = i => i,\n                },\n        }},\n        new Controls.Scrollbar(gridState, Visibility: ScrollbarVisibility.Auto),\n}}",
            new Row {
                Modifier = Modifier.Empty.Then(new SizeElement(332, 180)),
                Children = new Element[]
                {
                    new Box {
                        Modifier = Modifier.Empty.Then(new SizeElement(320, 180)).Then(new ClipElement(radius: CornerRadius.All(8))),
                        Children = new Element[]
                        {
                            new LazyGrid
                            {
                                State = gridState,
                                Cells = GridCells.Fixed(3),
                                ItemCount = () => 1000,
                                ItemFactory = i => LazyRow($"格 {i + 1}"),
                                KeySelector = i => i,
                            },
                        }},
                    new Controls.Scrollbar(gridState, Visibility: ScrollbarVisibility.Auto),
                }}),
            }};
    }

    [Composable]
    public static Element PagerControlPage_Render(RenderContext ctx)
    {
        var pagerState = ctx.UseMemo(() => new PagerState());
        var fixedPagerState = ctx.UseMemo(() => new PagerState());

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Pager + PipsPager", 28, bold: true),
                        Muted("分页吸附滚动（Fill 页填满 / Fixed 固定页宽多浏览），指示点点击跳页；翻页与轮播统一走 Pager。"),
                    }},
                new Section(null, null,
            "new Column {\n    Spacing = 8,\n    Children = new Element[]\n    {\n        new Box {\n            Modifier = Modifier.Empty.Then(new SizeElement(320, 120)).Then(new ClipElement(radius: CornerRadius.All(8))),\n            Children = new Element[]\n            {\n                new Pager\n                {\n                    State = pagerState,\n                    PageCount = () => 3,\n                    PageContent = i => new Box {\n                        HorizontalContentAlignment = HorizontalAlignment.Center,\n                        VerticalContentAlignment = VerticalAlignment.Center,\n                        Children = new Element[] { Text($\"第 {i + 1} 页\", 18, bold: true) }},\n                },\n        }},\n        new Controls.PipsPager(pagerState, PageCount: 3),\n        new Box {\n            Modifier = Modifier.Empty.Then(new SizeElement(420, 130)).Then(new ClipElement(radius: CornerRadius.All(8))),\n            Children = new Element[]\n            {\n                new Pager\n                {\n                    State = fixedPagerState,\n                    PageCount = () => 4,\n                    PageContent = i => new Box {\n                        HorizontalContentAlignment = HorizontalAlignment.Center,\n                        VerticalContentAlignment = VerticalAlignment.Center,\n                        Children = new Element[] { Text($\"页 {i + 1}\", 18, bold: true) }},\n                    PageSize = PageSize.Fixed(180),\n                },\n        }},\n        new Controls.PipsPager(fixedPagerState, PageCount: 4),\n}}",
            new Column {
                Spacing = 8,
                Children = new Element[]
                {
                    new Box {
                        Modifier = Modifier.Empty.Then(new SizeElement(320, 120)).Then(new ClipElement(radius: CornerRadius.All(8))),
                        Children = new Element[]
                        {
                            new Pager
                            {
                                State = pagerState,
                                PageCount = () => 3,
                                PageContent = i => new Box {
                                    HorizontalContentAlignment = HorizontalAlignment.Center,
                                    VerticalContentAlignment = VerticalAlignment.Center,
                                    Children = new Element[] { Txt($"第 {i + 1} 页", 18, bold: true) }},
                            },
                        }},
                    new Controls.PipsPager(pagerState, PageCount: 3),
                    new Box {
                        Modifier = Modifier.Empty.Then(new SizeElement(420, 130)).Then(new ClipElement(radius: CornerRadius.All(8))),
                        Children = new Element[]
                        {
                            new Pager
                            {
                                State = fixedPagerState,
                                PageCount = () => 4,
                                PageContent = i => new Box {
                                    HorizontalContentAlignment = HorizontalAlignment.Center,
                                    VerticalContentAlignment = VerticalAlignment.Center,
                                    Children = new Element[] { Txt($"页 {i + 1}", 18, bold: true) }},
                                PageSize = PageSize.Fixed(180),
                            },
                        }},
                    new Controls.PipsPager(fixedPagerState, PageCount: 4),
                }}),
            }};
    }

    [Composable]
    public static Element GridViewControlPage_Render(RenderContext ctx)
    {
        var (gridSel, setGridSel) = ctx.UseState(0);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("GridView", 28, bold: true),
                        Muted("虚拟网格 + 选中同步与方向键导航（行列按 columns 走）。"),
                    }},
                new Section(null, null,
            "new Controls.GridView(new Element[]\n    {\n        Text(\"格一\"), Text(\"格二\"), Text(\"格三\"),\n        Text(\"格四\"), Text(\"格五\"), Text(\"格六\"),\n        Text(\"格七\"), Text(\"格八\"), Text(\"格九\"),\n    }, gridSel, i => setGridSel(i), Columns: 3).Size(320, 240),\nMuted($\"选中：{gridSel}\")",
            DemoRow(
                new Controls.GridView(new Element[]
                {
                    Txt("格一"), Txt("格二"), Txt("格三"),
                    Txt("格四"), Txt("格五"), Txt("格六"),
                    Txt("格七"), Txt("格八"), Txt("格九"),
                }, gridSel, i => setGridSel(i), Columns: 3).Size(320, 240),
                Muted($"选中：{gridSel}"))),
            }};
    }

    [Composable]
    public static Element ListViewControlPage_Render(RenderContext ctx)
    {
        var (listSel, setListSel) = ctx.UseState(0);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("ListView / ListBox", 28, bold: true),
                        Muted("虚拟化列表 + 选中行同步与方向键选择（ListView 带行强调条，ListBox 为纯底选中）。"),
                    }},
                new Section(null, null,
            "new Controls.ListView(new Element[]\n    {\n        Text(\"行甲\"),\n        Text(\"行乙\"),\n        Text(\"行丙\"),\n        Text(\"行丁\"),\n    }, listSel, i => setListSel(i)).Size(220, 160),\nMuted($\"选中：{listSel}\")",
            DemoRow(
                new Controls.ListView(new Element[]
                {
                    Txt("行甲"),
                    Txt("行乙"),
                    Txt("行丙"),
                    Txt("行丁"),
                }, listSel, i => setListSel(i)).Size(220, 160),
                Muted($"选中：{listSel}"))),
                new Section(null, null,
            "new Controls.ListBox(new Element[]\n    {\n        Text(\"盒甲\"),\n        Text(\"盒乙\"),\n        Text(\"盒丙\"),\n    }, listSel, i => setListSel(i)).Size(220, 160),\nMuted($\"选中：{listSel}\")",
            DemoRow(
                new Controls.ListBox(new Element[]
                {
                    Txt("盒甲"),
                    Txt("盒乙"),
                    Txt("盒丙"),
                }, listSel, i => setListSel(i)).Size(220, 160),
                Muted($"选中：{listSel}"))),
            }};
    }

    [Composable]
    public static Element TreeViewControlPage_Render(RenderContext ctx)
    {
        var (treeHit, setTreeHit) = ctx.UseState("未选择");

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("TreeView", 28, bold: true),
                        Muted("展开/收起子节点与节点选择。"),
                    }},
                new Section(null, null,
            "new Controls.TreeView(new[]\n    {\n        new TreeItem(\"根节点\", new[]\n            {\n                new TreeItem(\"子项一\"),\n                new TreeItem(\"子项二\"),\n        }),\n        new TreeItem(\"另一根\"),\n    }, item => setTreeHit(item.Header)),\nMuted($\"选中节点：{treeHit}\")",
            DemoRow(
                new Controls.TreeView(new[]
                {
                    new TreeItem("根节点", new[]
                    {
                        new TreeItem("子项一"),
                        new TreeItem("子项二"),
                    }),
                    new TreeItem("另一根"),
                }, item => setTreeHit(item.Header)),
                Muted($"选中节点：{treeHit}"))),
            }};
    }
}
