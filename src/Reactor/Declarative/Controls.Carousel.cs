using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>轮播（函数组件，对照 Compose Material3 Carousel）：分页器 + 指示点；itemWidth 给定走固定页宽多浏览（首项部分露出），为空页填满视口。</summary>
public static partial class Controls
{
    [Composable]
    public static Element Carousel_Render(
        RenderContext ctx, IReadOnlyList<Element> items, int selectedIndex,
        Action<int>? onSelectionChanged, double? itemWidth = null, double itemSpacing = 0,
        double? width = null, double? height = null, bool showIndicator = true, bool enabled = true)
    {
        var pagerState = ctx.UseMemo(() => new PagerState());
        var current = pagerState.SettledPage;

        ctx.UseEffect(() =>
        {
            if (current != selectedIndex)
                onSelectionChanged?.Invoke(current);
        }, current);

        ctx.UseEffect(() =>
        {
            if (pagerState.SettledPage != selectedIndex)
                pagerState.ScrollToItem(selectedIndex);
        }, selectedIndex);

        _ = pagerState.Offset;
        Element pager = new Pager
        {
            State = pagerState,
            PageCount = () => items.Count,
            PageContent = i => items[i],
            Orientation = ScrollOrientation.Horizontal,
            PageSize = itemWidth is { } w ? PageSize.Fixed((float)w) : PageSize.Fill,
            PageSpacing = itemSpacing,
        };

        var children = new List<Element> { pager };
        if (showIndicator && items.Count > 1)
        {
            children.Add(new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children = new Element[] { new Controls.PipsPager(pagerState, items.Count, 6, 5, enabled) },
            });
        }

        Element body = new Container
        {
            Layout = LayoutKind.Column,
            Spacing = 8,
            Children = children,
        };
        if (width is not null || height is not null)
        {
            body = new Container
            {
                Layout = LayoutKind.Box,
                Modifier = Modifier.Empty.Then(new SizeElement(width, height)),
                Children = new Element[] { body },
            };
        }

        _ = enabled;
        return body;
    }
}
