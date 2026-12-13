using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>拆分视图窗格显示模式（对应 WinUI <c>SplitViewDisplayMode</c>）。</summary>
public enum SplitViewDisplayMode
{
    /// <summary>窗格内嵌于内容左侧（开=窗格宽推挤内容，关=无窗格）。</summary>
    Inline,

    /// <summary>窗格覆盖于内容之上（开=窗格宽覆盖，关=无窗格）。</summary>
    Overlay,

    /// <summary>紧凑内嵌（开=窗格全宽内嵌，关=紧凑宽内嵌推挤）。</summary>
    CompactInline,

    /// <summary>紧凑覆盖（开=窗格全宽覆盖，关=紧凑宽内嵌推挤）。</summary>
    CompactOverlay,
}

/// <summary>拆分视图（函数组件，对应 WinUI <c>SplitView</c>）：窗格 + 内容，开关状态受控（动画由宿主过渡件承担）。</summary>
public static partial class Controls
{
    [Composable]
    public static Element SplitView_Render(
        RenderContext ctx, Element paneContent, Element content, bool isPaneOpen,
        double paneLength = 320, double compactPaneLength = 48,
        SplitViewDisplayMode displayMode = SplitViewDisplayMode.Inline, bool enabled = true)
    {
        _ = ctx;
        _ = enabled;
        var theme = ThemeAmbient.Current;

        Element Pane(double width, bool shadow)
        {
            Modifier modifier = Modifier.Empty
                .Then(new SizeElement(width, null));
            if (shadow)
            {
                modifier = modifier.Then(new DropShadowElement(
                    CornerRadius.Zero,
                    PopupShadow.ShadowsFor(theme.Variant == ThemeVariant.Dark)));
            }

            // 内层本体承担尺寸/阴影，外层单子左对齐包裹：根 Box 的 Stretch 只拉宽包裹层，
            // 本体按期望宽排列（覆盖形态下阴影矩形随窗格宽收口）。
            return new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Stretch,
                Children = new Element[]
                {
                    new Container
                    {
                        Layout = LayoutKind.Box,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Stretch,
                        Modifier = modifier,
                        Children = new Element[] { paneContent },
                    },
                },
            };
        }

        Element stretchedContent = new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Children = new Element[] { content },
        };

        return displayMode switch
        {
            SplitViewDisplayMode.Overlay => new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Children = isPaneOpen
                    ? new Element[] { stretchedContent, Pane(paneLength, shadow: true) }
                    : new Element[] { stretchedContent },
            },
            SplitViewDisplayMode.CompactInline => new Container
            {
                Layout = LayoutKind.Row,
                VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Children = new Element[]
                {
                    Pane(isPaneOpen ? paneLength : compactPaneLength, shadow: false),
                    stretchedContent,
                },
            },
            SplitViewDisplayMode.CompactOverlay => isPaneOpen
                ? new Container
                {
                    Layout = LayoutKind.Box,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch,
                    Children = new Element[] { stretchedContent, Pane(paneLength, shadow: true) },
                }
                : new Container
                {
                    Layout = LayoutKind.Row,
                    VerticalAlignment = VerticalAlignment.Stretch,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Children = new Element[] { Pane(compactPaneLength, shadow: false), stretchedContent },
                },
            _ => new Container
            {
                Layout = LayoutKind.Row,
                VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Children = isPaneOpen
                    ? new Element[] { Pane(paneLength, shadow: false), stretchedContent }
                    : new Element[] { stretchedContent },
            },
        };
    }
}
