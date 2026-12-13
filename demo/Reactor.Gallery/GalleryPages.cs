using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Reactor.Declarative;

namespace Reactor.Gallery;

/// <summary>Gallery 页面（函数组件）：每页一类控件的交互样例 + 代码片段。</summary>
public static partial class GalleryPages
{
    static Element Txt(string value, double size = 13, Color? color = null, bool bold = false) =>
        new Text
        {
            Value = value,
            Style = TextStyle.Default with
            {
                FontSize = size,
                Weight = bold ? FontWeight.SemiBold : FontWeight.Normal,
                Color = color ?? ThemeAmbient.Peek.TextFillColorPrimary,
            },
        };

    static Element Muted(string value) =>
        new Text
        {
            Value = value,
            Style = TextStyle.Default with
            {
                FontSize = 12,
                Color = ThemeAmbient.Peek.TextFillColorSecondary,
                Wrapping = TextWrapping.Wrap,
            },
        };

    /// <summary>
    /// 样例卡（对照 microsoft-ui-reactor GalleryControls.SampleCard）：小标题 + 边框卡
    /// （卡底 CardBackground、样例区 SolidBackground 实底仅上圆角、底部 Source code 折叠头）。
    /// 描述（description）非空时渲染在标题与卡片之间（单控件页改走页头后多为空）。
    /// </summary>
    [Composable]
    public static Element Section_Render(
        RenderContext ctx, string? title, string? description, string code, Element content)
    {
        var theme = ThemeAmbient.Peek;

        var cardChildren = new List<Element>(2);
        cardChildren.Add(new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Modifier = Modifier.Empty
                .Then(new ClipElement(radius: new CornerRadius(8, 8, 0, 0)))
                .Then(new BackgroundElement(theme.SolidBackgroundFillColorBase))
                .Then(new PaddingElement(new Thickness(24, 24, 24, 24))),
            Children = new Element[] { content },
        });
        cardChildren.Add(new GalleryPages.CodeBlock(code));

        var children = new List<Element>(3);
        if (!string.IsNullOrEmpty(title))
            children.Add(Txt(title, 14, bold: true));
        if (!string.IsNullOrEmpty(description))
            children.Add(Muted(description));

        children.Add(new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Modifier = Modifier.Empty
                .Then(new ClipElement(radius: CornerRadius.All(8)))
                .Then(new BackgroundElement(theme.CardBackgroundFillColorDefault))
                .Then(new BorderElement(theme.CardStrokeColorDefault, 1)),
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Spacing = 0,
                    Children = cardChildren,
                },
            },
        });

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 12,
            Children = children,
        };
    }

    /// <summary>
    /// 源码折叠区（对照参考 Gallery 的 Expander 头 + SourceCodeView）：
    /// 顶部分隔线、整行可点折叠头（Source code + chevron）、展开时 LayerFill 代码面
    /// （行号 + 等宽文本 + 右上 Copy），高度封顶 420 内滚。
    /// </summary>
    [Composable]
    public static Element CodeBlock_Render(RenderContext ctx, string code)
    {
        var (expanded, setExpanded) = ctx.UseState(false);
        var scroll = ctx.UseMemo(() => new ScrollState());
        var theme = ThemeAmbient.Current;
        var lines = code.Split('\n');

        var rows = new List<Element>(lines.Length);
        for (var i = 0; i < lines.Length; i++)
        {
            var lineNo = i + 1;
            var line = lines[i];
            rows.Add(new Container
            {
                Layout = LayoutKind.Row,
                Spacing = 12,
                Children = new Element[]
                {
                    new Container
                    {
                        Layout = LayoutKind.Box,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Modifier = Modifier.Empty.Then(new SizeElement(28, null)),
                        Children = new Element[] { Muted(lineNo.ToString()) },
                    },
                    new Text
                    {
                        Value = line.Length == 0 ? " " : line,
                        Style = TextStyle.Default with
                        {
                            FontFamily = "Consolas",
                            FontSize = 12,
                            Color = theme.TextFillColorPrimary,
                        },
                    },
                },
            });
        }

        var children = new List<Element>
        {
            new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Modifier = Modifier.Empty
                    .Then(new BackgroundElement(theme.DividerStrokeColorDefault))
                    .Then(new SizeElement(null, 1)),
            },
            new Container
            {
                Layout = LayoutKind.Row,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new ClickableElement(() => setExpanded(!expanded)))
                    .Then(new PaddingElement(new Thickness(16, 8, 16, 8))),
                Children = new Element[]
                {
                    Txt("Source code", 14),
                    new Container { Layout = LayoutKind.Box, HorizontalAlignment = HorizontalAlignment.Stretch },
                    new Container
                    {
                        Layout = LayoutKind.Box,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Children = new Element[]
                        {
                            new Controls.Icon(expanded ? IconImages.ChevronDown12 : IconImages.ChevronRight12,
                                12, theme.TextFillColorSecondary, true),
                        },
                    },
                },
            },
        };
        if (expanded)
        {
            children.Add(new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Modifier = Modifier.Empty
                    .Then(new ClipElement(radius: CornerRadius.Zero))
                    .Then(new BackgroundElement(theme.LayerFillColorDefault))
                    .Then(new PaddingElement(new Thickness(12, 8, 12, 8))),
                Children = new Element[]
                {
                    new Container
                    {
                        Layout = LayoutKind.Column,
                        Spacing = 4,
                        Children = new Element[]
                        {
                            new Container
                            {
                                Layout = LayoutKind.Row,
                                HorizontalAlignment = HorizontalAlignment.Right,
                                Children = new Element[]
                                {
                                    ctx.Button(ButtonVariant.Text, () => ctx.TrySetClipboardText(code), true, false, Txt("Copy", 12)),
                                },
                            },
                            new Container
                            {
                                Layout = LayoutKind.Box,
                                Modifier = Modifier.Empty.Then(new MaxSizeElement(null, 420)),
                                Children = new Element[]
                                {
                                    new Scroll
                                    {
                                        State = scroll,
                                        Children = new Element[]
                                        {
                                            new Container { Layout = LayoutKind.Column, Spacing = 2, Children = rows },
                                        },
                                    },
                                },
                            },
                        },
                    },
                },
            });
        }

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 0,
            Children = children,
        };
    }

    /// <summary>样例行：子项按自然宽左对齐排布（防行剩余宽把按钮等撑满——样例区全幅后尤甚）。</summary>
    static Element DemoRow(params Element[] children) =>
        new Container
        {
            Layout = LayoutKind.Row,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Children = children.Select(child => (Element)new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Left,
                Children = new Element[] { child },
            }).ToArray(),
        };


    static Element LazyRow(string text) =>
        new Container
        {
            Layout = LayoutKind.Box,
            Children = new Element[] { Txt(text) },
        }.Padding(8);


}
