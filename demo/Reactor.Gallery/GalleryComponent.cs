using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Reactor.Core;
using Reactor.Declarative;
using Reactor.Declarative.Controls;

namespace Reactor.Gallery;

/// <summary>
/// Gallery 外壳（镜像 microsoft-ui-reactor 的 ReactorGallery 外壳结构）：
/// 顶部 TitleBar（窗格切换/返回/标题/主题钮）+ 下方 NavigationView（两级树：主页 + 可展开分类 → 控件，
/// Auto 响应窗宽）。路由三态：home（分类卡片）/ cat:&lt;分类键&gt;（控件卡片）/ ctrl:&lt;控件键&gt;（单控件页），
/// 返回按层级回退。主题订阅在根帧，亮/暗由窗口层同步宿主主题。
/// （函数组件：生成器产出 GalleryComponent 元素类型，渲染参数即构造参数。）
/// </summary>
public static partial class GalleryShell
{
    /// <summary>当前二进制的构建提交号（程序集 AssemblyInformationalVersion 的 "+&lt;sha&gt;" 后缀，
    /// 由 SDK 在构建时按 git HEAD 自动写入）：显示在窗口右下角，用于当场确认运行的是否为最新构建。</summary>
    static readonly string BuildLabelText = ComputeBuildLabel();

    static string ComputeBuildLabel()
    {
        var version = typeof(GalleryShell).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var plus = version?.IndexOf('+') ?? -1;
        var sha = plus >= 0 && plus + 1 < version!.Length ? version[(plus + 1)..] : null;
        return string.IsNullOrEmpty(sha) ? "build unknown" : $"build {(sha.Length > 8 ? sha[..8] : sha)}";
    }

    const string ThemeTag = "__theme";
    const string HomeTag = "home";
    const string SettingsRoute = "settings";
    const string CategoryPrefix = "cat:";
    const string ControlPrefix = "ctrl:";

    [Composable]
    public static Element GalleryComponent_Render(RenderContext ctx, Action<bool> onThemeToggle, Action<bool>? onFrameStatsToggle = null)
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
                var control = GalleryPages.ControlItems.FirstOrDefault(c => c.Key == key);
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
            content = new HomePage(
                key => Navigate(CategoryPrefix + key),
                key => Navigate(ControlPrefix + key));
            selectedTag = HomeTag;
        }
        else if (route == SettingsRoute)
        {
            content = new SettingsPage(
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
            selectedTag = NavigationViewTags.Settings;
        }
        else if (route.StartsWith(CategoryPrefix, StringComparison.Ordinal))
        {
            var categoryKey = route[CategoryPrefix.Length..];
            content = new CategoryPage(categoryKey, key => Navigate(ControlPrefix + key));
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
            new("主页", Tag: HomeTag, Icon: new Icon(IconImages.NavHome16)),
        };
        foreach (var category in GalleryPages.Categories)
        {
            var children = GalleryPages.ControlsOf(category.Key)
                .Select(control => new NavigationItem(control.Label, Tag: control.Key))
                .ToList();
            menuItems.Add(new NavigationItem(category.Label, Tag: category.Key,
                Icon: GalleryPages.CategoryIcon(ctx, category.Key), Children: children));
        }

        var searchSuggestions = GalleryPages.ControlItems.Select(c => c.Label)
            .Concat(GalleryPages.Categories.Select(c => c.Label))
            .ToArray();

        var titleBar = new TitleBar(
            "Avalonia Reactor Gallery",
            HeaderContent: new Row {
                Spacing = 8,
                VerticalContentAlignment = VerticalAlignment.Center,
                Children = new Element[]
                {
                    new AutoSuggestBox(
                        searchQuery,
                        value => setSearchQuery(value),
                        searchSuggestions,
                        chosen =>
                        {
                            var control = GalleryPages.ControlItems.FirstOrDefault(c => c.Label == chosen);
                            if (control is not null)
                            {
                                Navigate(ControlPrefix + control.Key);
                                return;
                            }

                            var category = GalleryPages.Categories.FirstOrDefault(c => c.Label == chosen);
                            if (category is not null)
                                Navigate(CategoryPrefix + category.Key);
                        },
                        Placeholder: "搜索控件…",
                        Width: 320),
                    new IconButton(() =>
                    {
                        var next = !dark;
                        setDark(next);
                        onThemeToggle(next);
                    }, Children: new Element[]
                    {
                        new Icon(dark ? IconImages.ThemeSun16 : IconImages.ThemeMoon16),
                    }),
                }},
            IsBackButtonVisible: true,
            IsBackEnabled: route != HomeTag,
            OnBackRequested: GoBack,
            IsPaneToggleButtonVisible: true,
            OnPaneToggleRequested: () => setPaneOpen(!paneOpen));

        var pageScroll = new Scroll
        {
            State = scrollState,
            Children = new Element[]
            {
                new Column {
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Children = new Element[] { content }}.Padding(new Thickness(36, 24, 36, 36)),
            },
        }
        // 滚动视口铺满内容区（不是缩到内容底边）：短页也占满整页，滚轮/滚动条覆盖整个右侧区域。
        .FillMax();

        // 页面滚动条：覆盖层贴内容区右缘（Auto 空闲仅细线，悬停/滚动展开带箭头），与 Demo 页面同款。
        var pageContent = new Box {
            Children = new Element[]
            {
                pageScroll,
                new Box {
                    HorizontalContentAlignment = HorizontalAlignment.Right,
                    Children = new Element[]
                    {
                        new Scrollbar(scrollState, Visibility: ScrollbarVisibility.Auto),
                    }}.FillMax(),
                // 构建提交号：窗口右下角覆盖显示（无交互件，不挡内容输入），确认当前二进制版本。
                new Box {
                    HorizontalContentAlignment = HorizontalAlignment.Right,
                    VerticalContentAlignment = VerticalAlignment.Bottom,
                    Children = new Element[]
                    {
                        new Text {
                            Value = BuildLabelText,
                            Style = TextStyle.Default with
                            {
                                FontSize = 11,
                                Color = theme.TextFillColorSecondary,
                            },
                        }.Padding(new Thickness(0, 0, 10, 6)),
                    }}.FillMax(),
            }};

        var navigationView = new NavigationView(
            menuItems,
            pageContent,
            SelectedTag: selectedTag,
            OnItemInvoked: tag =>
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
                else if (tag == NavigationViewTags.Settings)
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
            // 页脚不再放主题切换项（参考：左下角最底为设置项；主题切换走 TitleBar 钮与设置页开关）。
            IsBackButtonVisible: false,
            IsPaneToggleButtonVisible: false,
            IsSettingsVisible: true,
            SettingsItemLabel: "设置",
            IsPaneOpen: paneOpen,
            OnPaneOpenChanged: value => setPaneOpen(value),
            PaneDisplayMode: NavigationViewPaneDisplayMode.Auto);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Modifier = Modifier.Empty
                .Then(new BackgroundElement(theme.SolidBackgroundFillColorBase)),
            Children = new Element[] { titleBar, navigationView }};
    }
}
