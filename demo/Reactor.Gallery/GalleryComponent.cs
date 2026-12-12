using System;
using System.Collections.Generic;
using Reactor.Core;
using Reactor.Declarative;

namespace Reactor.Gallery;

/// <summary>
/// Gallery 外壳（参照 microsoft-ui-reactor 的 ReactorGallery 分类页组织）：
/// 左侧分类导航 + 右侧内容区按页切换；主题订阅在根帧，亮/暗由窗口层同步宿主主题。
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

    public override Element? Render(RenderContext ctx)
    {
        var (page, setPage) = ctx.UseState("Basics");
        var (dark, setDark) = ctx.UseState(true);
        var theme = ThemeAmbient.Current;
        var scrollState = ctx.UseMemo(() => new ScrollState(), page);

        var navChildren = new List<Element>
        {
            new Text
            {
                Value = "Avalonia Reactor",
                Style = TextStyle.Default with { FontSize = 15, Weight = FontWeight.SemiBold, Color = theme.TextFillColorPrimary },
            },
            new Text
            {
                Value = "Gallery",
                Style = TextStyle.Default with { FontSize = 12, Color = theme.TextFillColorSecondary },
            },
        };

        string? lastCategory = null;
        foreach (var (key, category, label) in Pages)
        {
            if (category != lastCategory)
            {
                lastCategory = category;
                navChildren.Add(new Text
                {
                    Value = category.ToUpperInvariant(),
                    Style = TextStyle.Default with { FontSize = 10, Color = theme.TextFillColorTertiary },
                });
            }

            var selected = page == key;
            navChildren.Add(new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Modifier = Modifier.Empty
                    .Then(new BackgroundElement(selected ? theme.SubtleFillColorSecondary : theme.SubtleFillColorTransparent))
                    .Then(new ClickableElement(() => setPage(key)))
                    .Then(new PaddingElement(new Thickness(10, 6, 10, 7))),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = label,
                        Style = TextStyle.Default with
                        {
                            Weight = selected ? FontWeight.SemiBold : FontWeight.Normal,
                            Color = theme.TextFillColorPrimary,
                        },
                    },
                },
            });
        }

        navChildren.Add(new Container { Layout = LayoutKind.Box, HorizontalAlignment = HorizontalAlignment.Stretch });
        navChildren.Add(ctx.ToggleButton(dark, value =>
        {
            setDark(value);
            onThemeToggle(value);
        }, children: new Element[]
        {
            new Text
            {
                Value = "深色主题",
                Style = TextStyle.Default with { Color = theme.TextFillColorPrimary },
            },
        }));

        var nav = new Container
        {
            Layout = LayoutKind.Column,
            Spacing = 4,
            Modifier = Modifier.Empty
                .Then(new SizeElement(210, null))
                .Then(new BackgroundElement(theme.CardBackgroundFillColorDefault))
                .Then(new PaddingElement(new Thickness(10, 14, 10, 14))),
            Children = navChildren,
        };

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

        return new Container
        {
            Layout = LayoutKind.Row,
            VerticalAlignment = VerticalAlignment.Stretch,
            Modifier = Modifier.Empty
                .Then(new BackgroundElement(theme.SolidBackgroundFillColorBase)),
            Children = new Element[]
            {
                nav,
                new Container
                {
                    Layout = LayoutKind.Box,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch,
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
                                    HorizontalAlignment = HorizontalAlignment.Stretch,
                                    Padding = new Thickness(24, 24, 24, 32),
                                    Children = new Element[] { content },
                                },
                            },
                        },
                    },
                },
            },
        };
    }
}
