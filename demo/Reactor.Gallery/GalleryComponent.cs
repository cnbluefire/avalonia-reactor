using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Reactor.Declarative;

namespace Reactor.Gallery;

/// <summary>
/// Gallery 外壳（镜像 microsoft-ui-reactor 的 ReactorGallery 外壳结构）：
/// 顶部 TitleBar（窗格切换/返回/标题/主题钮）+ 下方 NavigationView（两级树：主页 + 可展开分类 → 控件，
/// Auto 响应窗宽）。路由三态：home（分类卡片）/ cat:&lt;分类键&gt;（控件卡片）/ ctrl:&lt;控件键&gt;（单控件页），
/// 返回按层级回退。主题订阅在根帧，亮/暗由窗口层同步宿主主题。
/// </summary>
public sealed record GalleryComponent(Action<bool> onThemeToggle, Action<bool>? onFrameStatsToggle = null) : Element, IComposableElement, IHasDelegatesElement
{
    const string ThemeTag = "__theme";
    const string HomeTag = "home";
    const string SettingsRoute = "settings";
    const string CategoryPrefix = "cat:";
    const string ControlPrefix = "ctrl:";

    public override Element? Render(RenderContext ctx)
    {
        var (route, setRoute) = ctx.UseState(HomeTag);
        var (dark, setDark) = ctx.UseState(false);
        var (frameStats, setFrameStats) = ctx.UseState(false);
        var (paneOpen, setPaneOpen) = ctx.UseState(true);
        var (searchQuery, setSearchQuery) = ctx.UseState("");
        var theme = ThemeAmbient.Current;
        var scrollState = ctx.UseMemo(() => new ScrollState(), route);

        void Navigate(string newRoute)
        {
            if (newRoute != route)
                setRoute(newRoute);
        }

        void GoBack()
        {
            if (route.StartsWith(ControlPrefix, StringComparison.Ordinal))
            {
                var key = route[ControlPrefix.Length..];
                var control = GalleryPages.Controls.FirstOrDefault(c => c.Key == key);
                setRoute(control is not null ? CategoryPrefix + control.CategoryKey : HomeTag);
            }
            else if (route != HomeTag)
            {
                setRoute(HomeTag);
            }
        }

        Element content;
        string selectedTag;
        if (route == HomeTag)
        {
            content = new GalleryPages.HomePage(
                key => Navigate(CategoryPrefix + key),
                key => Navigate(ControlPrefix + key));
            selectedTag = HomeTag;
        }
        else if (route == SettingsRoute)
        {
            content = new GalleryPages.SettingsPage(
                dark,
                value =>
                {
                    setDark(value);
                    onThemeToggle(value);
                },
                frameStats,
                value =>
                {
                    setFrameStats(value);
                    onFrameStatsToggle?.Invoke(value);
                });
            selectedTag = Controls.NavigationViewSettingsTag;
        }
        else if (route.StartsWith(CategoryPrefix, StringComparison.Ordinal))
        {
            var categoryKey = route[CategoryPrefix.Length..];
            content = new GalleryPages.CategoryPage(categoryKey, key => Navigate(ControlPrefix + key));
            selectedTag = categoryKey;
        }
        else
        {
            var controlKey = route[ControlPrefix.Length..];
            content = GalleryPages.ControlPageFor(controlKey);
            selectedTag = controlKey;
        }

        var menuItems = new List<NavigationItem>
        {
            new("主页", Tag: HomeTag, Icon: ctx.Icon(IconImages.NavHome16)),
        };
        foreach (var category in GalleryPages.Categories)
        {
            var children = GalleryPages.ControlsOf(category.Key)
                .Select(control => new NavigationItem(control.Label, Tag: control.Key))
                .ToList();
            menuItems.Add(new NavigationItem(category.Label, Tag: category.Key,
                Icon: GalleryPages.CategoryIcon(ctx, category.Key), Children: children));
        }

        var searchSuggestions = GalleryPages.Controls.Select(c => c.Label)
            .Concat(GalleryPages.Categories.Select(c => c.Label))
            .ToArray();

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
                        searchSuggestions,
                        chosen =>
                        {
                            var control = GalleryPages.Controls.FirstOrDefault(c => c.Label == chosen);
                            if (control is not null)
                            {
                                Navigate(ControlPrefix + control.Key);
                                return;
                            }

                            var category = GalleryPages.Categories.FirstOrDefault(c => c.Label == chosen);
                            if (category is not null)
                                Navigate(CategoryPrefix + category.Key);
                        },
                        placeholder: "搜索控件…",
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
            isBackEnabled: route != HomeTag,
            onBackRequested: GoBack,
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
                    Padding = new Thickness(36, 24, 36, 36),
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
            selectedTag: selectedTag,
            onItemInvoked: tag =>
            {
                if (tag == ThemeTag)
                {
                    var next = !dark;
                    setDark(next);
                    onThemeToggle(next);
                }
                else if (tag == HomeTag)
                {
                    Navigate(HomeTag);
                }
                else if (tag == Controls.NavigationViewSettingsTag)
                {
                    Navigate(SettingsRoute);
                }
                else if (tag is not null && GalleryPages.Categories.Any(c => c.Key == tag))
                {
                    Navigate(CategoryPrefix + tag);
                }
                else if (tag is not null)
                {
                    Navigate(ControlPrefix + tag);
                }
            },
            footerMenuItems: new[]
            {
                new NavigationItem(dark ? "浅色主题" : "深色主题", Tag: ThemeTag,
                    Icon: ctx.Icon(dark ? IconImages.ThemeSun16 : IconImages.ThemeMoon16)),
            },
            isBackButtonVisible: false,
            isPaneToggleButtonVisible: false,
            isSettingsVisible: true,
            settingsItemLabel: "设置",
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
