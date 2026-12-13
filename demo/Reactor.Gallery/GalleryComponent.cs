using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Reactor.Declarative;

namespace Reactor.Gallery;

/// <summary>
/// Gallery 外壳（镜像 microsoft-ui-reactor 的 ReactorGallery 外壳结构）：
/// 顶部 TitleBar（窗格切换/返回/标题/主题钮）+ 下方 NavigationView（分类项受控选择，Auto 响应窗宽），
/// 内容页各自持有滚动。主题订阅在根帧，亮/暗由窗口层同步宿主主题。
/// </summary>
public sealed record GalleryComponent(Action<bool> onThemeToggle) : Element, IComposableElement, IHasDelegatesElement
{
    static readonly (string Key, string Category, string Label)[] Pages =
    {
        ("Basics", "Basic Input", "基础输入"),
        ("Collections", "Collections", "集合"),
        ("DateTime", "Date and Time", "日期时间"),
        ("Dialogs", "Dialogs and Flyouts", "对话框与浮层"),
        ("Layout", "Layout and Media", "布局与媒体"),
        ("Menus", "Menus", "菜单"),
        ("Navigation", "Navigation", "导航"),
        ("Status", "Status and Info", "状态与信息"),
    };

    const string ThemeTag = "__theme";

    public override Element? Render(RenderContext ctx)
    {
        var (page, setPage) = ctx.UseState("Basics");
        var (prevPage, setPrevPage) = ctx.UseState<string?>(null);
        var (dark, setDark) = ctx.UseState(true);
        var (paneOpen, setPaneOpen) = ctx.UseState(true);
        var (searchQuery, setSearchQuery) = ctx.UseState("");
        var theme = ThemeAmbient.Current;
        var scrollState = ctx.UseMemo(() => new ScrollState(), page);

        void Navigate(string tag)
        {
            if (tag != page)
            {
                setPrevPage(page);
                setPage(tag);
            }
        }

        Element content = page switch
        {
            "Collections" => new GalleryPages.CollectionsPage(),
            "DateTime" => new GalleryPages.DateTimePage(),
            "Dialogs" => new GalleryPages.DialogsPage(),
            "Layout" => new GalleryPages.LayoutPage(),
            "Menus" => new GalleryPages.MenusPage(),
            "Navigation" => new GalleryPages.NavigationPage(),
            "Status" => new GalleryPages.StatusPage(),
            _ => new GalleryPages.BasicsPage(),
        };

        var menuItems = new List<NavigationItem>();
        string? lastCategory = null;
        foreach (var (key, category, label) in Pages)
        {
            if (category != lastCategory)
            {
                lastCategory = category;
                menuItems.Add(new NavigationItem(category) { IsHeader = true });
            }

            menuItems.Add(new NavigationItem(label, Tag: key, Icon: ctx.Icon(key switch
            {
                "Collections" => IconImages.CatCollections16,
                "DateTime" => IconImages.CatDateTime16,
                "Dialogs" => IconImages.CatDialogs16,
                "Layout" => IconImages.CatLayout16,
                "Menus" => IconImages.CatMenus16,
                "Navigation" => IconImages.NavHamburger16,
                "Status" => IconImages.CatStatus16,
                _ => IconImages.CatBasicInput16,
            })));
        }

        var titleBar = ctx.TitleBar(
            "Avalonia Reactor Gallery",
            headerContent: new Container
            {
                Layout = LayoutKind.Row,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
                Children = new Element[]
                {
                    ctx.AutoSuggestBox(
                        searchQuery,
                        value => setSearchQuery(value),
                        Pages.Select(p => p.Label).ToArray(),
                        chosen =>
                        {
                            var hit = Pages.FirstOrDefault(p => p.Label == chosen);
                            if (hit.Key is not null)
                                Navigate(hit.Key);
                        },
                        placeholder: "搜索页面…",
                        width: 320),
                    ctx.IconButton(() =>
                    {
                        var next = !dark;
                        setDark(next);
                        onThemeToggle(next);
                    }, children: new Element[]
                    {
                        ctx.Icon(dark ? IconImages.ThemeSun16 : IconImages.ThemeMoon16),
                    }),
                },
            },
            isBackButtonVisible: true,
            isBackEnabled: prevPage is not null,
            onBackRequested: () =>
            {
                if (prevPage is { } back)
                {
                    setPrevPage(null);
                    setPage(back);
                }
            },
            isPaneToggleButtonVisible: true,
            onPaneToggleRequested: () => setPaneOpen(!paneOpen));

        var pageScroll = new Scroll
        {
            State = scrollState,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(24, 24, 24, 32),
                    Children = new Element[] { content },
                },
            },
        };

        // 页面滚动条：覆盖层贴内容区右缘（Auto 空闲仅细线，悬停/滚动展开带箭头），与 Demo 页面同款。
        var pageContent = new Container
        {
            Layout = LayoutKind.Box,
            Children = new Element[]
            {
                pageScroll,
                new Container
                {
                    Layout = LayoutKind.Box,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = new Element[]
                    {
                        ctx.Scrollbar(scrollState, visibility: ScrollbarVisibility.Auto),
                    },
                }.FillMax(),
            },
        };

        var navigationView = ctx.NavigationView(
            menuItems,
            pageContent,
            selectedTag: page,
            onItemInvoked: tag =>
            {
                if (tag == ThemeTag)
                {
                    var next = !dark;
                    setDark(next);
                    onThemeToggle(next);
                }
                else if (tag is not null)
                {
                    Navigate(tag);
                }
            },
            footerMenuItems: new[]
            {
                new NavigationItem(dark ? "浅色主题" : "深色主题", Tag: ThemeTag,
                    Icon: ctx.Icon(dark ? IconImages.ThemeSun16 : IconImages.ThemeMoon16)),
            },
            isBackButtonVisible: false,
            isPaneToggleButtonVisible: false,
            isPaneOpen: paneOpen,
            onPaneOpenChanged: value => setPaneOpen(value),
            paneDisplayMode: NavigationViewPaneDisplayMode.Auto);

        return new Container
        {
            Layout = LayoutKind.Column,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Modifier = Modifier.Empty
                .Then(new BackgroundElement(theme.SolidBackgroundFillColorBase)),
            Children = new Element[] { titleBar, navigationView },
        };
    }
}
